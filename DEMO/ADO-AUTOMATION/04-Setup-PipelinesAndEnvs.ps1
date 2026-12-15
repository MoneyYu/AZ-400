#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Organization,
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][ValidateSet('NorthwindOrderOps','ContosoEShop')][string]$Scenario,
    [Parameter(Mandatory)][AllowNull()][object]$WorkItemMap,
    [ValidateNotNullOrEmpty()][string]$AgentPoolName = 'AZ400-SelfHosted-Sandbox',
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output'),
    [guid]$ProductionApproverId = [guid]::Empty,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget $Organization $Project
if ($AgentPoolName -match '[\r\n]') { throw 'AgentPoolName cannot contain line breaks.' }
$spec = Get-AzDoDeliverySpec -Scenario $Scenario -AgentPoolName $AgentPoolName
if ($DryRun) {
    Write-Host "Plan: $Project/$($spec.Repo): require five completed historical PRs, then configure pool $AgentPoolName, queue, pipelines, environments, feed, checks, policies, and two live PRs."
    return
}

function Select-Exact {
    param([AllowEmptyCollection()][object[]]$Items,[string]$Label)
    $matches = @($Items)
    if ($matches.Count -gt 1) { throw "Ambiguous Azure DevOps identity: $Label." }
    $matches | Select-Object -First 1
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
function Get-MainPolicies {
    param([string]$RepoId)
    $page = Invoke-AzDoRest @target -Area policy -Resource configurations -Query @('$top=100')
    @($page.value | Where-Object {
        @($_.settings.scope | Where-Object {
            $_.repositoryId -eq $RepoId -and
            ($_.refName -ceq 'refs/heads/main' -or
                ($_.matchKind -eq 'Prefix' -and 'refs/heads/main'.StartsWith([string]$_.refName)))
        }).Count
    })
}
function New-PullRequest {
    param([string]$RepoId,[string]$Branch,[string]$Title,[bool]$Draft)
    Invoke-AzDoRest @target -Area git -Resource pullrequests -Method POST -NoRetry `
        -Route @("repositoryId=$RepoId") -Body @{ sourceRefName="refs/heads/$Branch"
            targetRefName='refs/heads/main'; title=$Title; isDraft=$Draft }
}
function Add-PullRequestLink {
    param([string]$RepoId,[int]$PrId,[int]$WorkItemId,[string]$Seed)
    $item = Invoke-AzDoRest @target -Area wit -Resource workitems -Route @("id=$WorkItemId") `
        -Query @('$expand=Relations')
    $tags = @($item.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() })
    if ($tags -cnotcontains "az400-seed:${Scenario}:$Seed") { throw "Mapped item #$WorkItemId has no seed $Seed." }
    $url = "vstfs:///Git/PullRequestId/$($target.ProjectId)%2F$RepoId%2F$PrId"
    if (@($item.relations | Where-Object { $_.rel -eq 'ArtifactLink' -and $_.url -ieq $url }).Count) { return }
    [void](Invoke-AzDoRest @target -Area wit -Resource workitems -Method PATCH -NoRetry `
        -Route @("id=$WorkItemId") -MediaType 'application/json-patch+json' -Body @(@{
            op='add'; path='/relations/-'; value=@{ rel='ArtifactLink'; url=$url; attributes=@{ name='Pull Request' } } }))
}
function Get-Evaluations {
    param([int]$PrId)
    $artifact = "vstfs:///CodeReview/CodeReviewId/$($target.ProjectId)/$PrId"
    (Invoke-AzDoRest @target -Area policy -Resource evaluations `
        -ApiVersion '7.1-preview' -Query @("artifactId=$artifact",'includeNotApplicable=true')).value |
        Where-Object { [uri]::UnescapeDataString([string]$_.artifactId) -ieq $artifact }
}

if (-not $WorkItemMap -or $WorkItemMap.organization -cne $Organization -or $WorkItemMap.project -cne $Project -or
    $WorkItemMap.scenario -cne $Scenario -or -not $WorkItemMap.items -or -not $WorkItemMap.projectId) {
    throw 'Work-item map must identify the exact organization, project, project ID, and scenario.'
}
$target = @{ Organization=$Organization; Project=$Project; ProjectId=[string]$WorkItemMap.projectId; OutputDir=$OutputDir }
$projectInfo = Get-AzDoProject -Organization $Organization -Project $Project
if (-not $projectInfo -or $projectInfo.id -ne $target.ProjectId) {
    throw 'Work-item map project ID does not match the live project.'
}
$repo = Get-Repo
if (-not $repo) { throw 'Classroom repository and five historical PRs are required before delivery setup.' }
$prs = @(Get-PullRequests $repo.id)
foreach ($history in $spec.History) {
    $pr = Find-PullRequest $prs $history.Branch
    if (-not $pr -or $pr.status -ne 'completed' -or $pr.title -cne $history.Title) {
        throw "The historical PR for $($history.Branch) must be completed before main policies."
    }
}
$liveItems = @{ $spec.Green='HERO-FEATURE'; $spec.Red='HERO-QUALITY' }
foreach ($key in $liveItems.Values) {
    $id = 0
    if (-not [int]::TryParse([string]$WorkItemMap.items.$key,[ref]$id) -or $id -le 0) {
        throw "Invalid map ID for $key."
    }
}
$refs = (Invoke-AzDoRest @target -Area git -Resource refs -Route @("repositoryId=$($repo.id)") `
    -Query @('filter=heads/')).value
foreach ($branch in @('main',$spec.Green,$spec.Red)) {
    if ("refs/heads/$branch" -cnotin @($refs.name)) { throw "Missing classroom branch: $branch. Run repository setup first." }
}

$pools = Invoke-AzDoRest @target -OrgLevel -Area distributedtask -Resource pools `
    -Query @("poolName=$AgentPoolName")
$pool = Select-Exact @($pools.value | Where-Object { $_.name -ceq $AgentPoolName }) $AgentPoolName
if (-not $pool) {
    $pool = Invoke-AzDoRest @target -OrgLevel -Area distributedtask -Resource pools -Method POST -NoRetry `
        -Body @{ name=$AgentPoolName; poolType='automation'; autoProvision=$false }
}
if ([int]$pool.id -le 0 -or $pool.isHosted -eq $true -or $pool.autoProvision -ne $false) {
    throw "Pool '$AgentPoolName' must be self-hosted with autoProvision=false."
}
$queues = Invoke-AzDoRest @target -Area distributedtask -Resource queues -Query @("queueName=$AgentPoolName")
$queue = Select-Exact @($queues.value | Where-Object { $_.name -ceq $AgentPoolName }) $AgentPoolName
if (-not $queue) {
    $queue = Invoke-AzDoRest @target -Area distributedtask -Resource queues -Method POST -NoRetry `
        -Query @('authorizePipelines=true') -Body @{ name=$AgentPoolName; pool=@{ id=$pool.id } }
}
if ([int]$queue.id -le 0 -or $queue.pool.id -ne $pool.id) {
    throw 'The classroom project queue is not bound to the exact organization pool.'
}
$permissionRoute = @('resourceType=queue',"resourceId=$($queue.id)")
$permission = Invoke-AzDoRest @target -Area pipelinePermissions -Resource pipelinePermissions `
    -Route $permissionRoute -ApiVersion '7.1-preview'
if ($permission.allPipelines.authorized -ne $true) {
    [void](Invoke-AzDoRest @target -Area pipelinePermissions -Resource pipelinePermissions `
        -Route $permissionRoute -ApiVersion '7.1-preview' -Method PATCH -NoRetry `
        -Body @{ allPipelines=@{ authorized=$true } })
}

$folders = (Invoke-AzDoRest @target -Area build -Resource folders -ApiVersion '7.1-preview').value
foreach ($folder in @('\CI','\CD-Strategies','\IaC-Security-Packages')) {
    if ($folder -cnotin @($folders.path)) {
        [void](Invoke-AzDoRest @target -Area build -Resource folders -ApiVersion '7.1-preview' `
            -Method PUT -NoRetry -Query @("path=$folder") -Body @{ path=$folder })
    }
}
$groups = (Invoke-AzDoRest @target -Area distributedtask -Resource variablegroups -ApiVersion '7.1-preview').value
$groupSpecs = @{
    'AZ400-Deployment'=@{ azureServiceConnection='<azure-service-connection>'; resourceGroup='<resource-group>'; containerRegistry='<acr-name>' }
    'AZ400-Packages'=@{ feedName=$spec.Feed; organizationUrl=$Organization; project=$Project }
}
foreach ($groupName in $groupSpecs.Keys) {
    if (@($groups | Where-Object { $_.name -ceq $groupName }).Count) { continue }
    $variables = @{}
    foreach ($pair in $groupSpecs[$groupName].GetEnumerator()) {
        $variables[$pair.Key] = @{ value=$pair.Value; isSecret=$false }
    }
    [void](Invoke-AzDoRest @target -Area distributedtask -Resource variablegroups -ApiVersion '7.1-preview' `
        -Method POST -NoRetry -Body @{ name=$groupName; type='Vsts'; variables=$variables
            variableGroupProjectReferences=@(@{ name=$groupName; projectReference=@{ id=$target.ProjectId; name=$Project } }) })
}

$environments = (Invoke-AzDoRest @target -Area distributedtask -Resource environments).value
$production = $null
foreach ($name in @('dev','staging','blue-green','slot-rollback','canary','canary-rollback','production','aks')) {
    $environment = Select-Exact @($environments | Where-Object { $_.name -ceq $name }) $name
    if (-not $environment) {
        $environment = Invoke-AzDoRest @target -Area distributedtask -Resource environments -Method POST -NoRetry `
            -Body @{ name=$name; description="AZ-400 classroom $name" }
    }
    if ($name -eq 'production') { $production = $environment }
}

$checks = (Invoke-AzDoRest @target -Area PipelinesChecks -Resource configurations -ApiVersion '7.1-preview' `
    -Query @('resourceType=environment',"resourceId=$($production.id)",'$expand=settings')).value
$resource = @{ id=[string]$production.id; name=$production.name; type='environment' }
$approvalType = '8c6f20a7-a545-4486-9777-f762fafe0d4d'
$approval = Select-Exact @($checks | Where-Object { $_.type.id -eq $approvalType }) 'production approval'
$approver = $ProductionApproverId
if ($approver -eq [guid]::Empty -and $approval.settings.approvers.Count) {
    $approver = [guid]$approval.settings.approvers[0].id
}
if ($approver -eq [guid]::Empty) {
    $groupName = "[$Project]\Project Administrators"
    $identities = Invoke-AzDoRest @target -Area IMS -Resource Identities -ApiVersion '7.1-preview' `
        -Query @('searchFilter=General',"filterValue=$groupName",'queryMembership=None')
    $group = Select-Exact @($identities.value | Where-Object { $_.isContainer -and $_.providerDisplayName -ceq $groupName }) $groupName
    if (-not $group.id) { throw 'Could not identify Project Administrators; supply -ProductionApproverId.' }
    $approver = [guid]$group.id
}
$approvalSettings = @{ approvers=@(@{ id=$approver.ToString() }); minRequiredApprovers=1
    requesterCannotBeApprover=$false; executionOrder='anyOrder'; instructions='Confirm the AZ-400 production deployment.' }
if (-not $approval -or [bool]$approval.settings.requesterCannotBeApprover -ne $false -or
    $approval.settings.minRequiredApprovers -ne 1 -or @($approval.settings.approvers).Count -ne 1 -or
    $approval.settings.approvers[0].id -ne $approver.ToString()) {
    $body = @{ type=@{ id=$approvalType; name='Approval' }; resource=$resource; timeout=1440; settings=$approvalSettings }
    [void](Invoke-AzDoRest @target -Area PipelinesChecks -Resource configurations -ApiVersion '7.1-preview' `
        -Method $(if($approval){'PATCH'}else{'POST'}) -NoRetry `
        -Route $(if($approval){@("id=$($approval.id)")}else{@()}) -Body $body)
}

$taskType = 'fe1de3ee-a436-41b4-bb20-f6eb4cb879a7'
$definitionRef = @{ id='86b05a0c-73e6-4f7d-b3cf-e38f3b39a75b'
    name='evaluatebranchprotection'; version='0.0.1' }
$branch = Select-Exact @($checks | Where-Object {
    $_.type.id -eq $taskType -and $_.settings.definitionRef.id -eq $definitionRef.id
}) 'production Branch Control Task Check'
$branchSettings = @{
    definitionRef = $definitionRef
    displayName = 'Branch control'
    retryInterval = 0
    inputs = @{ allowedBranches='refs/heads/main'; ensureProtectionOfBranch='true'; allowUnknownStatusBranch='false' }
}
$branchCurrent = $branch -and $branch.settings.inputs.allowedBranches -ceq 'refs/heads/main' -and
    $branch.settings.inputs.ensureProtectionOfBranch -ceq 'true' -and
    $branch.settings.inputs.allowUnknownStatusBranch -ceq 'false'
if (-not $branchCurrent) {
    $body = @{ type=@{ id=$taskType; name='Task Check' }; resource=$resource; timeout=1440; settings=$branchSettings }
    [void](Invoke-AzDoRest @target -Area PipelinesChecks -Resource configurations -ApiVersion '7.1-preview' `
        -Method $(if($branch){'PATCH'}else{'POST'}) -NoRetry `
        -Route $(if($branch){@("id=$($branch.id)")}else{@()}) -Body $body)
}

$feeds = (Invoke-AzDoRest @target -Area Packaging -Resource Feeds -ApiVersion '7.1-preview').value
$feed = Select-Exact @($feeds | Where-Object { $_.name -ceq $spec.Feed -and $_.project.id -eq $target.ProjectId }) $spec.Feed
if (-not $feed) {
    $feed = Invoke-AzDoRest @target -Area Packaging -Resource Feeds -ApiVersion '7.1-preview' -Method POST -NoRetry `
        -Body @{ name=$spec.Feed; description='AZ-400 project-scoped NuGet feed'; hideDeletedPackageVersions=$true
            upstreamEnabled=$true; upstreamSources=@(@{ name='NuGet Gallery'; protocol='nuget'
                location='https://api.nuget.org/v3/index.json'; upstreamSourceType='public' }) }
}

$definitions = (Invoke-AzDoRest @target -Area build -Resource definitions -Query @('includeAllProperties=true')).value
$pipelineRoot = Join-Path (Split-Path -Parent $PSScriptRoot) "$($spec.Track)\azure-pipelines"
$pipelines = @{}
foreach ($yaml in @(Get-ChildItem -LiteralPath $pipelineRoot -Filter '*.yml' -File | Sort-Object Name)) {
    $name = $yaml.BaseName
    $folder = if ($name -match '^(01|02|09)') {'\CI'} elseif ($name -match '^(03|04|05)') {'\CD-Strategies'} else {'\IaC-Security-Packages'}
    $path = "azure-pipelines/$($yaml.Name)"
    $definition = Select-Exact @($definitions | Where-Object { $_.name -ceq $name -and $_.path -ceq $folder }) "$folder\$name"
    if (-not $definition) {
        $definition = ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -NoRetry -Arguments @(
            'pipelines','create','--name',$name,'--repository',$spec.Repo,'--repository-type','tfsgit',
            '--branch','main','--yml-path',$path,'--folder-path',$folder,'--skip-first-run','true','--output','json'))
    }
    $pipelines[$name] = [int]$definition.id
}

$reviewType = 'fa4e907d-c16b-4a4c-9dfa-4906e5d171dd'
$buildType = '0609b952-1397-4640-95ec-e00a01b2c241'
$scope = @(@{ repositoryId=$repo.id; refName='refs/heads/main'; matchKind='Exact' })
$wanted = @(
    @{ Type=$reviewType; Settings=@{ minimumApproverCount=1; creatorVoteCounts=$true; blockLastPusherVote=$false
        allowDownvotes=$false; resetOnSourcePush=$false } }
    @{ Type='40e92b44-2fe1-4dd6-b3d8-74a9c21d0c6e'; Settings=@{} }
    @{ Type='c6a1889d-b943-4856-b76f-9e46bb6b0df2'; Settings=@{} }
    @{ Type='fa4e907d-c16b-4a4c-9dfa-4916e5d171ab'; Settings=@{ allowSquash=$true; allowNoFastForward=$true
        allowRebase=$false; allowRebaseMerge=$false } }
)
$ciId = $pipelines['01-ci-build-test']; $scanId = $pipelines['07-sec-devsecops']
if (-not $ciId -or -not $scanId) { throw 'CI 01 and Scan 07 pipeline IDs are required.' }
$wanted += @(
    @{ Type=$buildType; Settings=@{ buildDefinitionId=$ciId; displayName='CI 01'; manualQueueOnly=$false
        queueOnSourceUpdateOnly=$true; validDuration=0 } },
    @{ Type=$buildType; Settings=@{ buildDefinitionId=$scanId; displayName='Scan 07'; manualQueueOnly=$false
        queueOnSourceUpdateOnly=$true; validDuration=0 } })
$policies = @(Get-MainPolicies $repo.id)
$scanPolicyId = $null
foreach ($desired in $wanted) {
    $policy = Select-Exact @($policies | Where-Object {
        $_.type.id -eq $desired.Type -and ($desired.Type -ne $buildType -or
            $_.settings.buildDefinitionId -eq $desired.Settings.buildDefinitionId) -and
        @($_.settings.scope | Where-Object { $_.repositoryId -eq $repo.id -and
            $_.refName -ceq 'refs/heads/main' -and $_.matchKind -eq 'Exact' }).Count
    }) "main policy $($desired.Type)"
    $diff = if ($policy) { @($desired.Settings.Keys | Where-Object { $policy.settings.$_ -cne $desired.Settings[$_] }) } else { @() }
    if (-not $policy -or -not $policy.isEnabled -or -not $policy.isBlocking -or $diff.Count) {
        $body = @{ isEnabled=$true; isBlocking=$true; type=@{ id=$desired.Type }
            settings=($desired.Settings + @{ scope=$scope }) }
        $policy = Invoke-AzDoRest @target -Area policy -Resource configurations -NoRetry `
            -Method $(if($policy){'PUT'}else{'POST'}) -Route $(if($policy){@("configurationId=$($policy.id)")}else{@()}) -Body $body
    }
    if ($desired.Settings.buildDefinitionId -eq $scanId) { $scanPolicyId = $policy.id }
}

foreach ($branch in @($spec.Green,$spec.Red)) {
    $draft = $branch -ceq $spec.Red
    $title = if ($draft) { 'PR #2: Demonstrate vulnerable dependency scan' } else { 'PR #1: Show Q4 checkout banner' }
    $pr = Find-PullRequest $prs $branch
    if (-not $pr) {
        $pr = New-PullRequest $repo.id $branch $title $draft
        $prs += $pr
    } elseif ($pr.title -cne $title -or [bool]$pr.isDraft -ne $draft) {
        throw "Live PR for $branch no longer has the expected title or draft state."
    }
    if ($pr.status -ne 'active') { Write-Host "$title is $($pr.status); preserving trainer changes."; continue }
    Add-PullRequestLink $repo.id $pr.pullRequestId ([int]$WorkItemMap.items.($liveItems[$branch])) `
        $liveItems[$branch]
    if (-not $draft) { continue }
    $evaluation = $null
    for ($attempt = 0; $attempt -lt 15 -and -not $evaluation; $attempt++) {
        $evaluation = Select-Exact @(Get-Evaluations $pr.pullRequestId | Where-Object {
            $_.configuration.id -eq $scanPolicyId -and $_.configuration.settings.buildDefinitionId -eq $scanId
        }) 'Draft PR #2 Scan 07 evaluation'
        if (-not $evaluation) { Start-Sleep -Seconds 2 }
    }
    if (-not $evaluation.evaluationId) { throw 'Scan 07 evaluation is not visible for draft PR #2.' }
    if (-not $evaluation.context.buildId -or [int]$evaluation.context.buildId -le 0) {
        [void](Invoke-AzDo -Organization $Organization -Project $Project -NoProject -NoRetry -Arguments @(
            'repos','pr','policy','queue','--id',"$($pr.pullRequestId)",
            '--evaluation-id',"$($evaluation.evaluationId)"))
    }
}
Write-Host "Delivery configured for $Project/$($spec.Repo) on pool $AgentPoolName."
