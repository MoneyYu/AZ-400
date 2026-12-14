#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Organization,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Project,
    [Parameter(Mandatory)][ValidateSet('NorthwindOrderOps','ContosoEShop')][string]$Scenario,
    [ValidateSet('NorthwindOrderOps','ContosoEShop','Both')][string]$ManagedScenario = $Scenario,
    [string]$ProjectId,
    [string]$RunId,
    [switch]$AllowExistingProject,
    [ValidateRange(1,64)][int]$ThrottleLimit = 6,
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output'),
    [switch]$PassThruOnly,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget -Organization $Organization -Project $Project
if ($ManagedScenario -ne 'Both' -and $ManagedScenario -cne $Scenario) {
    throw 'ManagedScenario must match Scenario or be Both.'
}
$file = if ($Scenario -eq 'NorthwindOrderOps') { 'ado-backlog-northwind.json' } else { 'ado-backlog-eshop.json' }
$items = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot "data\$file") -Raw -Encoding utf8 | ConvertFrom-Json)
if ($items.Count -ne 300) { throw "Expected 300 $Scenario work items, got $($items.Count)." }
$waves = @(Get-AzDoSeedWaves -Items $items)
if ((@($waves | ForEach-Object { $_.Items }).Count) -ne 300) { throw 'Backlog contains unsupported work item types.' }
$seedIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($item in $items) {
    if (-not $seedIds.Add([string]$item.id)) { throw "Duplicate seed ID: $($item.id)" }
    if (@($item.labels) -cnotcontains "az400-seed:${Scenario}:$($item.id)" -or @($item.labels) -cnotcontains 'az400-demo') { throw "Missing seed tags: $($item.id)" }
}
if ($DryRun) {
    Write-Host "Plan: seed $($items.Count) $Scenario work items into $Project in Epic, Feature, Story, Task/Bug waves (serial; throttle maximum $ThrottleLimit)."
    return
}
$projectInfo = Get-AzDoProject -Organization $Organization -Project $Project
if (-not $projectInfo) { throw "Project '$Project' was not found." }
$authorizedRunId = Assert-AzDoProjectAuthorization -ProjectInfo $projectInfo -Scenario $ManagedScenario -AllowExistingProject:$AllowExistingProject
if ($ProjectId -and $ProjectId -cne [string]$projectInfo.id) { throw 'Project ID does not match the explicitly selected project.' }
$ProjectId = [string]$projectInfo.id
if (-not $ProjectId) { throw 'Selected project has no ID.' }
if (-not $RunId) { $RunId = $authorizedRunId }
elseif (-not $AllowExistingProject -and $RunId -cne $authorizedRunId) { throw 'Run ID does not match the project marker.' }
$common = @{ Organization=$Organization; Project=$Project; ProjectId=$ProjectId; OutputDir=$OutputDir }

function Read-DemoWorkItems {
    $result = Invoke-AzDoRest @common -Area wit -Resource wiql -Method POST -Body @{ query=(New-AzDoSeedWiql -Project $Project) }
    foreach ($ref in @($result.workItems)) {
        if ($null -eq $ref) { continue }
        Invoke-AzDoRest @common -Area wit -Resource workitems -Route @("id=$($ref.id)") -Query @('$expand=Relations')
    }
}

$existing = @(Read-DemoWorkItems)
$map = @{}
$waveNumber = 0
foreach ($wave in $waves) {
    $waveNumber++
    foreach ($item in $wave.Items) {
        $parentId = 0
        if ($item.parentId) {
            if (-not $map.ContainsKey([string]$item.parentId)) { throw "Parent '$($item.parentId)' was not created before '$($item.id)'." }
            $parentId = [int]$map[[string]$item.parentId]
        }
        $type = if ($item.type -eq 'Story') { 'User Story' } else { [string]$item.type }
        $current = Find-AzDoSeedItem -Items $existing -Scenario $Scenario -SeedId $item.id
        $created = $false
        if (-not $current) {
            $fields = @(New-AzDoWorkItemPatch -Item $item -Organization $Organization -Project $Project |
                Where-Object { $_.path -ne '/fields/System.Title' } |
                ForEach-Object { '{0}={1}' -f $_.path.Substring('/fields/'.Length), $_.value })
            $createArgs = @('boards','work-item','create','--type',$type,'--title',[string]$item.title,'--fields') + $fields + @('--output','json')
            try {
                $current = ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -Arguments $createArgs -NoRetry)
                $created = $true
            } catch {
                $failure = $_
                # A lost response may have committed the create. Never blindly replay it.
                $existing = @(Read-DemoWorkItems)
                $current = Find-AzDoSeedItem -Items $existing -Scenario $Scenario -SeedId $item.id
                if (-not $current) { throw $failure }
            }
        }
        if (-not $current -or [int]$current.id -le 0) { throw "No work item ID returned for '$($item.id)'." }
        if ($created -and $parentId) {
            $link = @(New-AzDoWorkItemPatch -Item $item -Organization $Organization -Project $Project -ParentId $parentId |
                Where-Object { $_.path -eq '/relations/-' })
            $current = Invoke-AzDoRest @common -Area wit -Resource workitems -Method PATCH -NoRetry -Route @("id=$($current.id)") -MediaType 'application/json-patch+json' -Body $link
        }
        if (-not $created) {
            if ($current.fields.'System.Title' -cne $item.title -or $current.fields.'System.WorkItemType' -cne $type) {
                throw "Existing seed tag for '$($item.id)' belongs to a different title or type (ID $($current.id))."
            }
            $parentLinks = @($current.relations | Where-Object { $_.rel -eq 'System.LinkTypes.Hierarchy-Reverse' })
            if ($parentId -and $parentLinks.Count -and $parentLinks[0].url -notmatch "/$parentId$") {
                throw "Existing work item $($current.id) has the wrong parent."
            }
            $desired = @(New-AzDoWorkItemPatch -Item $item -Organization $Organization -Project $Project -ParentId $parentId)
            $changes = @($desired | Where-Object {
                if ($_.path -eq '/relations/-') { return $parentLinks.Count -eq 0 }
                $field = $_.path.Substring('/fields/'.Length)
                [string]$current.fields.$field -cne [string]$_.value
            })
            if ($changes.Count) {
                $hasRelation = @($changes | Where-Object { $_.path -eq '/relations/-' }).Count -gt 0
                $current = Invoke-AzDoRest @common -Area wit -Resource workitems -Method PATCH -NoRetry:$hasRelation -Route @("id=$($current.id)") -MediaType 'application/json-patch+json' -Body $changes
            }
        }
        $id = [int]$current.id
        $state = if ($created) { 'New' } else { [string]$current.fields.'System.State' }
        $transitions = @('New') + @(Get-AzDoStateTransitions -Type $item.type -State $item.state)
        $index = [array]::IndexOf($transitions, $state)
        if ($index -lt 0) { throw "Work item $id has incompatible state '$state' for target '$($item.state)'." }
        foreach ($next in @($transitions | Select-Object -Skip ($index + 1))) {
            $body = @(@{ op='add'; path='/fields/System.State'; value=$next })
            [void](Invoke-AzDoRest @common -Area wit -Resource workitems -Method PATCH -Route @("id=$id") -MediaType 'application/json-patch+json' -Body $body)
        }
        $map[[string]$item.id] = $id
    }
    Write-Host "Seeded $Scenario wave $waveNumber ($($map.Count) items mapped)."
}
$binding = [pscustomobject]@{ organization=$Organization; project=$Project; projectId=$ProjectId; scenario=$Scenario; runId=$RunId; items=$map }
if (-not $PassThruOnly) {
    $mapPath = Join-Path $OutputDir 'work-item-map.json'
    Save-WorkItemMap -Path $mapPath -Map $binding
    Write-Host "Saved $mapPath"
}
$binding
