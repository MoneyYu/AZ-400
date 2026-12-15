#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Organization,
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][ValidateSet('NorthwindOrderOps','ContosoEShop')][string]$Scenario,
    [Parameter(Mandatory)][AllowNull()][object]$WorkItemMap,
    [ValidateNotNullOrEmpty()][string]$AgentPoolName = 'AZ400-SelfHosted-Sandbox',
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output'),
    [switch]$DryRun,
    [switch]$SkipGitPush
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget $Organization $Project
if ($AgentPoolName -match '[\r\n]') { throw 'AgentPoolName cannot contain line breaks.' }
$spec = Get-AzDoDeliverySpec -Scenario $Scenario -AgentPoolName $AgentPoolName
if ($DryRun) {
    Write-Host "Plan: $Project/$($spec.Repo): export $Scenario with pool $AgentPoolName; $(if ($SkipGitPush) {'stop at the local export'} else {'publish baseline and five historical PRs before policy setup'})."
    return
}

function Select-Exact {
    param([AllowEmptyCollection()][object[]]$Items,[string]$Label)
    $matches = @($Items)
    if ($matches.Count -gt 1) { throw "Ambiguous Azure DevOps identity: $Label." }
    $matches | Select-Object -First 1
}

function Get-Repo {
    param([hashtable]$Target)
    $repos = Invoke-AzDoRest @Target -Area git -Resource repositories
    $repo = Select-Exact @($repos.value | Where-Object { $_.name -ceq $spec.Repo }) $spec.Repo
    if ($repo -and $repo.project.id -ne $Target.ProjectId) { throw 'Repository belongs to another project.' }
    $repo
}

function Get-PullRequests {
    param([hashtable]$Target,[string]$RepoId)
    (Invoke-AzDoRest @Target -Area git -Resource pullrequests -Route @("repositoryId=$RepoId") `
        -Query @('searchCriteria.status=all','$top=100')).value
}

function Find-PullRequest {
    param([object[]]$PullRequests,[string]$Branch)
    Select-Exact @($PullRequests | Where-Object {
        $_.sourceRefName -ceq "refs/heads/$Branch" -and $_.targetRefName -ceq 'refs/heads/main'
    }) "PR for $Branch"
}

function New-PullRequest {
    param([hashtable]$Target,[string]$RepoId,[string]$Branch,[string]$Title)
    Invoke-AzDoRest @Target -Area git -Resource pullrequests -Method POST -NoRetry `
        -Route @("repositoryId=$RepoId") -Body @{ sourceRefName="refs/heads/$Branch"
            targetRefName='refs/heads/main'; title=$Title; isDraft=$false }
}

function Add-PullRequestLink {
    param([hashtable]$Target,[string]$RepoId,[int]$PrId,[int]$WorkItemId,[string]$Seed)
    $item = Invoke-AzDoRest @Target -Area wit -Resource workitems -Route @("id=$WorkItemId") `
        -Query @('$expand=Relations')
    $tags = @($item.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() })
    if ($item.id -ne $WorkItemId -or $item.fields.'System.TeamProject' -cne $Project -or
        $tags -cnotcontains "az400-seed:${Scenario}:$Seed") {
        throw "Mapped work item #$WorkItemId does not identify seed $Seed."
    }
    $url = "vstfs:///Git/PullRequestId/$($Target.ProjectId)%2F$RepoId%2F$PrId"
    if (@($item.relations | Where-Object { $_.rel -eq 'ArtifactLink' -and $_.url -ieq $url }).Count) { return }
    [void](Invoke-AzDoRest @Target -Area wit -Resource workitems -Method PATCH -NoRetry `
        -Route @("id=$WorkItemId") -MediaType 'application/json-patch+json' -Body @(@{
            op='add'; path='/relations/-'; value=@{ rel='ArtifactLink'; url=$url; attributes=@{ name='Pull Request' } }
        }))
}

function Invoke-StageGit {
    param([Parameter(ValueFromRemainingArguments)][string[]]$GitArgs)
    $network = $GitArgs.Count -and $GitArgs[0] -in @('fetch','push','ls-remote')
    $oldPrompt = $env:GIT_TERMINAL_PROMPT
    $env:GIT_TERMINAL_PROMPT = '0'
    try {
        for ($pass = 1; $pass -le 2; $pass++) {
            $args = @('-C',$stage)
            if ($network -and $env:AZ400_GIT_AUTH_HEADER) {
                $args = @('--config-env=http.extraheader=AZ400_GIT_AUTH_HEADER') + $args
            }
            $result = & git @args @GitArgs 2>&1
            if ($LASTEXITCODE -eq 0) { return $result }
            if ($pass -eq 2 -or -not $network -or $env:AZ400_GIT_AUTH_HEADER) {
                throw "Git $($GitArgs[0]) failed in the classroom export (exit $LASTEXITCODE): $result"
            }
            $token = & az account get-access-token `
                --resource '499b84ac-1321-427f-aa17-267ca6975798' --query accessToken --output tsv 2>$null
            if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace([string]$token)) {
                throw "Git $($GitArgs[0]) failed and no existing credential helper or Entra token is available."
            }
            $env:AZ400_GIT_AUTH_HEADER = "AUTHORIZATION: bearer $token"
        }
    } finally { $env:GIT_TERMINAL_PROMPT = $oldPrompt }
}

function Publish-StageRef {
    param([string]$Ref)
    Invoke-StageGit push origin "${Ref}:$Ref" | Out-Null
}

function Get-StageRemoteHeads { @(Invoke-StageGit for-each-ref '--format=%(refname:strip=3)' refs/remotes/origin) }
function Get-StageTags { @(Invoke-StageGit tag --list) }

function New-StageBranch {
    param([string]$Branch,[string]$From,[string]$Path,[string]$Content,[string]$Title,[int]$WorkId)
    Invoke-StageGit switch --quiet -c $Branch $From | Out-Null
    $file = Join-Path $stage $Path
    [void](New-Item -ItemType Directory -Force -Path (Split-Path -Parent $file))
    [IO.File]::WriteAllText($file,$Content,[Text.UTF8Encoding]::new($false))
    Invoke-StageGit add -- $Path.Replace('\','/') | Out-Null
    Invoke-StageGit commit --quiet -m "$Title #$WorkId" | Out-Null
    Publish-StageRef "refs/heads/$Branch"
}

if (-not $SkipGitPush) {
    if (-not $WorkItemMap) { throw 'WorkItemMap is required unless SkipGitPush is selected.' }
    if (-not $WorkItemMap.items -or $WorkItemMap.project -cne $Project -or $WorkItemMap.scenario -cne $Scenario) {
        throw 'Work-item map must identify the exact project and scenario.'
    }
}
$workIds = @{}
if (-not $SkipGitPush) {
    foreach ($key in @($spec.History.Key) + @('HERO-FEATURE','HERO-HOTFIX','HERO-TECHDEBT','HERO-QUALITY')) {
        $id = 0
        if (-not [int]::TryParse([string]$WorkItemMap.items.$key,[ref]$id) -or $id -le 0 -or $id -in $workIds.Values) {
            throw "Work-item map has an invalid or repeated ID for $key."
        }
        $workIds[$key] = $id
    }
}

$exporter = if ($spec.Track -eq 'APP') { 'APP\scripts\Export-ClassDemoRepo.ps1' } else {
    'ESHOP\scripts\Export-EShopDemoRepo.ps1'
}
$stage = Join-Path ([IO.Path]::GetTempPath()) "az400-delivery-$([guid]::NewGuid().ToString('N'))"
[void](New-Item -ItemType Directory -Path $stage)
$keep = $false
$oldHeader = $env:AZ400_GIT_AUTH_HEADER
try {
    & (Join-Path (Split-Path -Parent $PSScriptRoot) $exporter) -Destination $stage | Out-Null
    if ($AgentPoolName -cne 'AZ400-SelfHosted-Sandbox') {
        $replaced = 0
        foreach ($yaml in Get-ChildItem -LiteralPath (Join-Path $stage 'azure-pipelines') -Filter '*.yml' -File) {
            $content = [IO.File]::ReadAllText($yaml.FullName)
            $updated = $content.Replace('default: AZ400-SelfHosted-Sandbox',"default: $AgentPoolName")
            if ($updated -cne $content) { $replaced++; [IO.File]::WriteAllText($yaml.FullName,$updated,[Text.UTF8Encoding]::new($false)) }
        }
        if ($replaced -eq 0) { throw 'No exported pipeline used the expected default agent pool.' }
    }
    $excluded = @(Get-ChildItem -LiteralPath $stage -Recurse -Force | Where-Object {
        $_.Name -in @('bin','obj','dist','App_Data','.terraform','.test-state','TestResults','.git') -or
        $_.Name -match '\.tfstate(\.|$)|\.tfvars(\.json)?$'
    })
    if ($excluded.Count) { throw "Export contains local output or provider state: $($excluded[0].Name)." }
    $solution = if ($spec.Track -eq 'APP') { 'Northwind.OrderOps.sln' } else { 'Contoso.eShop.sln' }
    if (-not (Test-Path -LiteralPath (Join-Path $stage $solution) -PathType Leaf)) { throw "Missing $solution in export." }
    if ($SkipGitPush) {
        $keep = $true
        return [pscustomobject]@{ project=$Project; scenario=$Scenario; exportPath=$stage; pushed=$false }
    }

    $target = @{ Organization=$Organization; Project=$Project; ProjectId=[string]$WorkItemMap.projectId; OutputDir=$OutputDir }
    $projectInfo = Get-AzDoProject -Organization $Organization -Project $Project
    if (-not $projectInfo -or $projectInfo.id -ne $target.ProjectId) { throw 'Work-item map project ID does not match the live project.' }
    $repo = Get-Repo $target
    if (-not $repo) {
        $repo = Invoke-AzDoRest @target -Area git -Resource repositories -Method POST -NoRetry `
            -Body @{ name=$spec.Repo; project=@{ id=$target.ProjectId } }
    }
    $prs = @(Get-PullRequests $target $repo.id)
    Invoke-StageGit init --quiet --initial-branch=main | Out-Null
    Invoke-StageGit config user.name 'AZ-400 Classroom' | Out-Null
    Invoke-StageGit config user.email 'az400-classroom@example.invalid' | Out-Null
    $url = "$($Organization.TrimEnd('/'))/$([uri]::EscapeDataString($Project))/_git/$([uri]::EscapeDataString($spec.Repo))"
    Invoke-StageGit remote add origin $url | Out-Null
    if ($env:AZURE_DEVOPS_EXT_PAT) {
        $basic = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(":$($env:AZURE_DEVOPS_EXT_PAT)"))
        $env:AZ400_GIT_AUTH_HEADER = "AUTHORIZATION: basic $basic"
    }
    Invoke-StageGit fetch --quiet origin '+refs/heads/*:refs/remotes/origin/*' '+refs/tags/*:refs/tags/*' | Out-Null
    $heads = Get-StageRemoteHeads
    $tags = Get-StageTags
    if ('main' -cin $heads) {
        if ('v1.0.0' -cnotin $tags) { throw 'Managed repository has main but no v1.0.0 baseline tag.' }
        Invoke-StageGit reset --quiet --hard origin/main | Out-Null
    } else {
        if ($heads.Count -or $tags.Count -or $prs.Count) { throw 'Classroom repository must be empty or already have managed main.' }
        Invoke-StageGit add --all | Out-Null
        Invoke-StageGit commit --quiet -m 'Establish AZ-400 classroom baseline' | Out-Null
        Publish-StageRef refs/heads/main
        Invoke-StageGit tag v1.0.0 | Out-Null
        Publish-StageRef refs/tags/v1.0.0
        Invoke-StageGit fetch --quiet origin '+refs/heads/*:refs/remotes/origin/*' | Out-Null
    }

    foreach ($item in $spec.History) {
        $pr = Find-PullRequest $prs $item.Branch
        if ($pr -and $pr.status -eq 'completed') { continue }
        if ($pr -and ($pr.status -ne 'active' -or $pr.isDraft)) { throw "Historical PR $($pr.pullRequestId) is not completable." }
        if ($item.Branch -cnotin (Get-StageRemoteHeads)) {
            $leaf = $item.Branch.Split('/')[-1]
            New-StageBranch $item.Branch origin/main "docs\history\$leaf.md" `
                "# $($item.Title)`n`nClassroom work item #$($workIds[$item.Key]).`n" `
                $item.Title $workIds[$item.Key]
        }
        if (-not $pr) { $pr = New-PullRequest $target $repo.id $item.Branch $item.Title }
        Add-PullRequestLink $target $repo.id $pr.pullRequestId $workIds[$item.Key] $item.Key
        if (-not $pr.lastMergeSourceCommit.commitId) { throw "PR $($pr.pullRequestId) lacks a source commit; rerun once visible." }
        [void](Invoke-AzDoRest @target -Area git -Resource pullrequests -Method PATCH -NoRetry `
            -Route @("repositoryId=$($repo.id)","pullRequestId=$($pr.pullRequestId)") -Body @{
                status='completed'; lastMergeSourceCommit=@{ commitId=$pr.lastMergeSourceCommit.commitId }
                completionOptions=@{ mergeStrategy=$item.Strategy; deleteSourceBranch=$false; transitionWorkItems=$false
                    mergeCommitMessage="$($item.Title) #$($workIds[$item.Key])" } })
        for ($attempt = 0; $attempt -lt 15; $attempt++) {
            $pr = Invoke-AzDoRest @target -Area git -Resource pullrequests `
                -Route @("repositoryId=$($repo.id)","pullRequestId=$($pr.pullRequestId)")
            if ($pr.status -eq 'completed') { break }
            Start-Sleep -Seconds 2
        }
        if ($pr.status -ne 'completed') { throw "Historical PR $($pr.pullRequestId) did not complete." }
        Invoke-StageGit fetch --quiet origin '+refs/heads/*:refs/remotes/origin/*' | Out-Null
        $prs += $pr
    }

    if ('v1.1.0-rc.1' -cnotin (Get-StageTags)) {
        Invoke-StageGit tag v1.1.0-rc.1 origin/main | Out-Null
        Publish-StageRef refs/tags/v1.1.0-rc.1
    }
    $heads = Get-StageRemoteHeads
    if ('release/1.0' -cnotin $heads) {
        Invoke-StageGit branch release/1.0 v1.1.0-rc.1 | Out-Null
        Publish-StageRef refs/heads/release/1.0
        $release = 'release/1.0'
    } else { $release = 'origin/release/1.0' }
    if ('hotfix/tax-rounding' -cnotin $heads) {
        New-StageBranch 'hotfix/tax-rounding' $release 'docs\classroom-tax-rounding.md' `
            "# Tax rounding regression`n`nCheck grand totals and midpoint cents against the canonical fixtures.`n" `
            'Record tax rounding regression' $workIds['HERO-HOTFIX']
    }
    if ($spec.Green -cnotin (Get-StageRemoteHeads)) {
        $app = if ($spec.Track -eq 'APP') { 'Northwind.OrderOps.Web' } else { 'Contoso.eShop.Web' }
        $layoutPath = "src\$app\Views\Shared\_Layout.cshtml"
        $layout = [IO.File]::ReadAllText((Join-Path $stage $layoutPath))
        if ($layout -notmatch '<body[^>]*>') { throw 'Could not locate the staged checkout layout body.' }
        $banner = [regex]::new('<body[^>]*>').Replace($layout,
            '$0' + "`n    <aside role=`"status`">Q4 checkout: review your order before submitting.</aside>",1)
        New-StageBranch $spec.Green origin/main $layoutPath $banner 'Show Q4 checkout banner' $workIds['HERO-FEATURE']
    }
    foreach ($variant in @(
        @{ Branch='feature/checkout-ab-experiment'; Path='docs\classroom-checkout-ab.md'
            Text='Compare Checkout A and B on the experiment dashboard.'; Key='HERO-FEATURE' },
        @{ Branch='feature/bulk-discount-tier'; Path='docs\classroom-bulk-discount.md'
            Text='Compare bulk tiers and versioned package outputs.'; Key='HERO-TECHDEBT' })) {
        if ($variant.Branch -cin (Get-StageRemoteHeads)) { continue }
        New-StageBranch $variant.Branch origin/main $variant.Path "$($variant.Text)`n" `
            'Prepare classroom comparison' $workIds[$variant.Key]
    }
    if ($spec.Red -cnotin (Get-StageRemoteHeads)) {
        $scanPath = 'azure-pipelines\07-sec-devsecops.yml'
        $scan = [IO.File]::ReadAllText((Join-Path $stage $scanPath))
        if ($scan -notmatch '(?m)^\s*\$report = dotnet list') {
            throw 'Could not locate the dependency scanner in the export.'
        }
        $scan = [regex]::Replace($scan,'(?m)^\s*\$report = dotnet list[^\r\n]*',
            '                $report = @("Classroom fixture has the following vulnerable packages", "AZ400 synthetic scan fixture: Fictional.Dependency 1.0.0")')
        New-StageBranch $spec.Red origin/main $scanPath $scan `
            'Demonstrate staging-only vulnerable dependency finding' $workIds['HERO-QUALITY']
    }
    [pscustomobject]@{ project=$Project; scenario=$Scenario; repositoryId=$repo.id; pushed=$true }
} finally {
    $env:AZ400_GIT_AUTH_HEADER = $oldHeader
    if (-not $keep) { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
