#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Organization,
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][ValidateSet('NorthwindOrderOps','ContosoEShop')][string]$Scenario,
    [ValidateNotNullOrEmpty()][string]$AgentPoolName = 'AZ400-SelfHosted-Sandbox',
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output'),
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget $Organization $Project
if ($DryRun) {
    Write-Host "Plan: read-only verification of $Project/$Scenario on pool $AgentPoolName."
    return
}
$spec = Get-AzDoDeliverySpec -Scenario $Scenario -AgentPoolName $AgentPoolName
$info = Get-AzDoProject -Organization $Organization -Project $Project
if (-not $info.id) { throw "Project '$Project' does not exist." }
$target = @{ Organization=$Organization; Project=$Project; ProjectId=[string]$info.id; OutputDir=$OutputDir }

function Select-Exact {
    param([AllowEmptyCollection()][object[]]$Items,[string]$Label)
    $matches = @($Items)
    if ($matches.Count -gt 1) { throw "Ambiguous Azure DevOps identity: $Label." }
    $matches | Select-Object -First 1
}
function Get-ScenarioWorkItems {
    $wiql = Invoke-AzDoRest @target -Area wit -Resource wiql -Method POST `
        -Body @{ query=(New-AzDoSeedWiql -Project $Project) }
    $ids = @($wiql.workItems | ForEach-Object { [int]$_.id } | Where-Object { $_ -gt 0 } | Sort-Object -Unique)
    $items = @()
    for ($index = 0; $index -lt $ids.Count; $index += 200) {
        $batch = @($ids[$index..([Math]::Min($index + 199,$ids.Count - 1))])
        $page = Invoke-AzDoRest @target -Area wit -Resource workitems `
            -Query @("ids=$($batch -join ',')",'$expand=Relations')
        $items += @($page.value | Where-Object { $_.fields.'System.TeamProject' -ceq $Project })
    }
    @($items | Where-Object {
        $tags = @($_.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() })
        $tags -ccontains 'az400-demo' -and @($tags | Where-Object {
            $_ -cmatch "^az400-seed:${Scenario}:" }).Count -eq 1
    })
}
function Get-Repo {
    $repos = Invoke-AzDoRest @target -Area git -Resource repositories
    Select-Exact @($repos.value | Where-Object { $_.name -ceq $spec.Repo }) $spec.Repo
}
function Get-PullRequests {
    param([string]$RepoId)
    (Invoke-AzDoRest @target -Area git -Resource pullrequests -Route @("repositoryId=$RepoId") `
        -Query @('searchCriteria.status=all','$top=100')).value
}
function Find-PullRequest {
    param([object[]]$PullRequests,[string]$Branch)
    Select-Exact @($PullRequests | Where-Object {
        $_.sourceRefName -ceq "refs/heads/$Branch" -and $_.targetRefName -ceq 'refs/heads/main'
    }) "PR for $Branch"
}
function Get-Evaluations {
    param([int]$PrId)
    $artifact = "vstfs:///CodeReview/CodeReviewId/$($target.ProjectId)/$PrId"
    (Invoke-AzDoRest @target -Area policy -Resource evaluations `
        -ApiVersion '7.1-preview' -Query @("artifactId=$artifact",'includeNotApplicable=true')).value |
        Where-Object { [uri]::UnescapeDataString([string]$_.artifactId) -ieq $artifact }
}

Write-Host "Project: $Project ($($info.id)), scenario $Scenario, state $($info.state)"
$teams = @(ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project `
    -Arguments @('devops','team','list','--output','json')))
Write-Host "Teams ($($teams.Count)): $($teams.name -join ', ')"
foreach ($node in @('areas','iterations')) {
    $tree = Invoke-AzDoRest @target -Area wit -Resource classificationnodes `
        -Route @("structureGroup=$node") -Query @('$depth=1')
    Write-Host "$node ($(@($tree.children).Count)): $(@($tree.children).name -join ', ')"
}

$work = @(Get-ScenarioWorkItems)
Write-Host "Scenario work items: $($work.Count)"
foreach ($field in @('System.WorkItemType','System.State','System.IterationPath')) {
    $bins = $work | Group-Object -Property { $_.fields.$field } | Sort-Object Name
    Write-Host "$($field): $(($bins | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join '; ')"
}
$remaining = @($work | Where-Object {
    $_.fields.'System.WorkItemType' -eq 'Task' -and $_.fields.'System.IterationPath' -match '\\Sprint 5$' -and
    $null -ne $_.fields.'Microsoft.VSTS.Scheduling.RemainingWork'
})
$hours = ($remaining | Measure-Object -Sum -Property { $_.fields.'Microsoft.VSTS.Scheduling.RemainingWork' }).Sum
Write-Host "Sprint 5 Remaining Work: $([decimal]$hours) hours across $($remaining.Count) tasks"
$heroes = foreach ($key in @('HERO-FEATURE','HERO-HOTFIX','HERO-TECHDEBT','HERO-QUALITY')) {
    $item = Find-AzDoSeedItem $work $Scenario $key
    if ($item) { "$key #$($item.id)" } else { "$key missing" }
}

$repo = Get-Repo
$completed = 0
$liveSummary = @()
if ($repo) {
    $refs = (Invoke-AzDoRest @target -Area git -Resource refs -Route @("repositoryId=$($repo.id)")).value
    Write-Host "Repo: $($repo.name) ($($repo.id)); refs: $($refs.name -join ', ')"
    $policies = (Invoke-AzDoRest @target -Area policy -Resource configurations -Query @('$top=100')).value
    $policies = @($policies | Where-Object {
        @($_.settings.scope | Where-Object { $_.repositoryId -eq $repo.id -and $_.refName -ceq 'refs/heads/main' }).Count
    })
    Write-Host "Main policies: $($policies.Count)"
    $prs = @(Get-PullRequests $repo.id)
    foreach ($history in $spec.History) {
        $pr = Find-PullRequest $prs $history.Branch
        if ($pr.status -eq 'completed') { $completed++ }
        Write-Host "Historical $($history.Branch): $(if($pr){"#$($pr.pullRequestId) $($pr.status)"}else{'missing'})"
    }
    foreach ($entry in @(@{Branch=$spec.Green;Label='PR #1'},@{Branch=$spec.Red;Label='PR #2'})) {
        $pr = Find-PullRequest $prs $entry.Branch
        if ($pr) {
            $gates = @(Get-Evaluations $pr.pullRequestId | Where-Object { $_.configuration.settings.buildDefinitionId } |
                ForEach-Object { "$($_.configuration.settings.displayName)=$($_.status)" })
            $line = "$($entry.Label) (actual #$($pr.pullRequestId)): $($pr.status), draft=$($pr.isDraft); build validations: $($gates -join ', ')"
        } else { $line = "$($entry.Label): missing" }
        Write-Host $line; $liveSummary += $line
    }
} else { Write-Host "Repo $($spec.Repo): missing" }

$definitions = (Invoke-AzDoRest @target -Area build -Resource definitions -Query @('includeAllProperties=true')).value
$definitions = @($definitions | Where-Object { $repo -and $_.repository.id -eq $repo.id })
Write-Host "Pipelines ($($definitions.Count)): $(($definitions | ForEach-Object { "$($_.name) (#$($_.id))" }) -join ', ')"
$groups = @((Invoke-AzDoRest @target -Area distributedtask -Resource variablegroups -ApiVersion '7.1-preview').value)
$environments = @((Invoke-AzDoRest @target -Area distributedtask -Resource environments).value)
$production = Select-Exact @($environments | Where-Object { $_.name -ceq 'production' }) 'production'
if (-not $production) { throw 'Production environment is missing.' }
$checks = @((Invoke-AzDoRest @target -Area PipelinesChecks -Resource configurations -ApiVersion '7.1-preview' `
    -Query @('resourceType=environment',"resourceId=$($production.id)",'$expand=settings')).value)
$approval = Select-Exact @($checks | Where-Object {
    $_.type.id -eq '8c6f20a7-a545-4486-9777-f762fafe0d4d'
}) 'production approval'
if (-not $approval -or [bool]$approval.settings.requesterCannotBeApprover -ne $false) {
    throw 'Production approval requesterCannotBeApprover must be false.'
}
$branch = Select-Exact @($checks | Where-Object {
    $_.type.id -eq 'fe1de3ee-a436-41b4-bb20-f6eb4cb879a7' -and
    $_.settings.definitionRef.id -eq '86b05a0c-73e6-4f7d-b3cf-e38f3b39a75b'
}) 'production Branch Control Task Check'
if (-not $branch -or $branch.settings.inputs.allowedBranches -cne 'refs/heads/main') {
    throw "Production Branch Control allowedBranches must equal 'refs/heads/main'."
}
Write-Host "Production check: Approval requesterCannotBeApprover=$([bool]$approval.settings.requesterCannotBeApprover)"
Write-Host "Production check: Branch Control allowedBranches=$($branch.settings.inputs.allowedBranches)"
Write-Host "Variable groups ($($groups.Count)): $($groups.name -join ', ')"
Write-Host "Environments ($($environments.Count)): $($environments.name -join ', ')"

$feeds = (Invoke-AzDoRest @target -Area Packaging -Resource Feeds -ApiVersion '7.1-preview').value
$feed = Select-Exact @($feeds | Where-Object { $_.name -ceq $spec.Feed -and $_.project.id -eq $target.ProjectId }) $spec.Feed
Write-Host "Feed: $(if($feed){"$($feed.name) ($($feed.id), project-scoped)"}else{'missing'})"
$pool = Select-Exact @((Invoke-AzDoRest @target -OrgLevel -Area distributedtask -Resource pools `
    -Query @("poolName=$AgentPoolName")).value | Where-Object { $_.name -ceq $AgentPoolName }) $AgentPoolName
$queue = Select-Exact @((Invoke-AzDoRest @target -Area distributedtask -Resource queues `
    -Query @("queueName=$AgentPoolName")).value | Where-Object { $_.name -ceq $AgentPoolName }) $AgentPoolName
$authorized = $false
if ($pool -and $queue -and $queue.pool.id -eq $pool.id) {
    $permission = Invoke-AzDoRest @target -Area pipelinePermissions -Resource pipelinePermissions `
        -ApiVersion '7.1-preview' -Route @('resourceType=queue',"resourceId=$($queue.id)")
    $authorized = $permission.allPipelines.authorized -eq $true
}
Write-Host "Pool: $(if($pool){"$($pool.name) #$($pool.id) autoProvision=$($pool.autoProvision)"}else{'missing'})"
Write-Host "Queue: $(if($queue){"#$($queue.id), pool #$($queue.pool.id), authorized=$authorized"}else{'missing'})"
$linuxReady = $false
if ($pool) {
    $agents = (Invoke-AzDoRest @target -OrgLevel -Area distributedtask -Resource agents `
        -Route @("poolId=$($pool.id)") -Query @('includeCapabilities=true')).value
    foreach ($agent in $agents) {
        $os = $agent.systemCapabilities.'Agent.OS'
        $sandbox = ($agent.userCapabilities.AZ400_SANDBOX -ieq 'true') -or ($agent.systemCapabilities.AZ400_SANDBOX -ieq 'true')
        $carrier = if ($agent.userCapabilities.OS_CARRIER) { $agent.userCapabilities.OS_CARRIER } else { $agent.systemCapabilities.OS_CARRIER }
        Write-Host "Agent $($agent.name) enabled=$($agent.enabled) status=$($agent.status) OS=$os sandbox=$sandbox carrier=$carrier"
        if ($agent.enabled -eq $true -and $agent.status -eq 'online' -and $os -ceq 'Linux' -and $sandbox) {
            $linuxReady = $true
        }
    }
}
Write-Host "Linux sandbox ready: $linuxReady"

Write-Host @"

Pre-Class Live Smoke Checklist (manual; this script does not queue or deploy)
[ ] Run CI 01 and Scan 07 on $AgentPoolName without hosted capacity.
[ ] Verify the Azure service connection and ACR Tasks authorization if using acrBuild.
[ ] Verify the project Build Service can publish and restore in $($spec.Feed).
[ ] Confirm PR #1 CI/Scan are green and Draft PR #2 Scan 07 is red; do not merge PR #2.

Trainer State Card
Project: $Organization / $Project ($Scenario)
Boards: $($work.Count) seed items; Sprint 5 remaining work $([decimal]$hours) hours; $($heroes -join ', ')
Repo: $($spec.Repo); historical PRs: $completed/5
$($liveSummary -join "`n")
Delivery: $($definitions.Count) YAML definitions; $($environments.Count) environments; feed $($spec.Feed)
Pool: $AgentPoolName; queue authorized=$authorized; Linux sandbox ready=$linuxReady
"@
