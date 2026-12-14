#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Organization,
    [Parameter(Mandatory)][string]$Project,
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
$library = Join-Path $PSScriptRoot 'lib\AzDoCli.ps1'
. $library
Assert-AzDoTarget -Organization $Organization -Project $Project
if ($ManagedScenario -ne 'Both' -and $ManagedScenario -cne $Scenario) {
    throw 'ManagedScenario must match Scenario or be Both.'
}

$file = if ($Scenario -eq 'NorthwindOrderOps') { 'ado-backlog-northwind.json' } else { 'ado-backlog-eshop.json' }
$items = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot "data\$file") -Raw -Encoding utf8 | ConvertFrom-Json)
if ($items.Count -ne 300) { throw "Expected 300 $Scenario work items, got $($items.Count)." }
$waves = @(Get-AzDoSeedWaves -Items $items)
if (@($waves | ForEach-Object { $_.Items }).Count -ne 300) { throw 'Backlog contains unsupported work item types.' }
$seedIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($item in $items) {
    if (-not $seedIds.Add([string]$item.id)) { throw "Duplicate seed ID: $($item.id)" }
    if (@($item.labels) -cnotcontains "az400-seed:${Scenario}:$($item.id)" -or
        @($item.labels) -cnotcontains 'az400-demo') {
        throw "Missing seed tags: $($item.id)"
    }
}
if ($DryRun) {
    Write-Host "Plan: seed $($items.Count) $Scenario work items into $Project in parallel parent-first waves (throttle $ThrottleLimit)."
    return
}

$projectInfo = Get-AzDoProject -Organization $Organization -Project $Project
if (-not $projectInfo) { throw "Project '$Project' was not found." }
$authorizedRunId = Assert-AzDoProjectAuthorization -ProjectInfo $projectInfo -Scenario $ManagedScenario `
    -AllowExistingProject:$AllowExistingProject
if ($ProjectId -and $ProjectId -cne [string]$projectInfo.id) {
    throw 'Project ID does not match the explicitly selected project.'
}
$ProjectId = [string]$projectInfo.id
if (-not $RunId) { $RunId = $authorizedRunId }
elseif (-not $AllowExistingProject -and $RunId -cne $authorizedRunId) {
    throw 'Run ID does not match the project marker.'
}
$restAuthHeader = Get-AzDoRestAuthHeader
$common = @{ Organization=$Organization; Project=$Project; ProjectId=$ProjectId; OutputDir=$OutputDir
    AuthHeader=$restAuthHeader }

function Read-DemoWorkItems {
    $result = Invoke-AzDoRest @common -Area wit -Resource wiql -Method POST `
        -Body @{ query=(New-AzDoSeedWiql -Project $Project) }
    $ids = @($result.workItems | ForEach-Object { [int]$_.id } | Where-Object { $_ -gt 0 } | Sort-Object -Unique)
    $found = @()
    for ($index = 0; $index -lt $ids.Count; $index += 200) {
        $batch = @($ids[$index..([Math]::Min($index + 199, $ids.Count - 1))])
        $page = Invoke-AzDoRest @common -Area wit -Resource workitems `
            -Query @("ids=$($batch -join ',')",'$expand=Relations')
        $found += @($page.value | Where-Object { $_.fields.'System.TeamProject' -ceq $Project })
    }
    $found
}

$existingBySeed = @{}
foreach ($existing in @(Read-DemoWorkItems)) {
    $tags = @($existing.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() })
    $seed = @($tags | Where-Object { $_ -cmatch "^az400-seed:${Scenario}:[A-Z0-9]+(?:-[A-Z0-9]+)+$" })
    if ($tags -cnotcontains 'az400-demo' -or $seed.Count -ne 1) { continue }
    $logical = $seed[0].Substring("az400-seed:${Scenario}:".Length)
    if ($existingBySeed.ContainsKey($logical)) { throw "Duplicate seed tag: $($seed[0])" }
    $existingBySeed[$logical] = $existing
}

$map = @{}
$waveNumber = 0
foreach ($wave in $waves) {
    $waveNumber++
    $results = @($wave.Items | ForEach-Object -Parallel {
        . $using:library
        $item = $_
        $scenario = $using:Scenario
        $common = $using:common
        $parents = $using:map
        $existing = $using:existingBySeed

        function New-SeedPatch {
            param([object]$Value,[int]$ParentId=0)
            $fields = [ordered]@{
                'System.Title'=$Value.title
                'System.Description'=[Net.WebUtility]::HtmlEncode([string]$Value.description)
                'System.Tags'=($Value.labels -join '; ')
                'System.AreaPath'="$($common.Project)\$($Value.areaPath)"
                'System.IterationPath'="$($common.Project)\$($Value.iterationPath)"
                'Microsoft.VSTS.Common.Priority'=[int]$Value.priority
            }
            if ($Value.type -eq 'Story') {
                $fields['Microsoft.VSTS.Scheduling.StoryPoints']=$Value.storyPoints
                $fields['Microsoft.VSTS.Common.AcceptanceCriteria']=(
                    $Value.acceptanceCriteria | ForEach-Object { [Net.WebUtility]::HtmlEncode($_) }) -join '<br/>'
            }
            if ($Value.type -eq 'Task' -and $Value.state -eq 'Active') {
                $fields['Microsoft.VSTS.Scheduling.RemainingWork']=8
            }
            foreach ($name in $fields.Keys) {
                [pscustomobject]@{ op='add'; path="/fields/$name"; value=$fields[$name] }
            }
            if ($ParentId) {
                [pscustomobject]@{ op='add'; path='/relations/-'; value=@{
                    rel='System.LinkTypes.Hierarchy-Reverse'
                    url="$($common.Organization.TrimEnd('/'))/_apis/wit/workItems/$ParentId"
                } }
            }
        }

        $parentId = 0
        if ($item.parentId) {
            if (-not $parents.ContainsKey([string]$item.parentId)) {
                throw "Parent '$($item.parentId)' was not created before '$($item.id)'."
            }
            $parentId = [int]$parents[[string]$item.parentId]
        }
        $type = if ($item.type -eq 'Story') { 'User Story' } else { [string]$item.type }
        $current = $existing[[string]$item.id]
        $created = $false
        $desired = @(New-SeedPatch -Value $item -ParentId $parentId)
        if (-not $current) {
            $fields = @($desired | Where-Object { $_.path -ne '/fields/System.Title' -and $_.path -ne '/relations/-' } |
                ForEach-Object { "$($_.path.Substring('/fields/'.Length))=$($_.value)" })
            try {
                $current = ConvertFrom-AzJson (Invoke-AzDo -Organization $common.Organization -Project $common.Project `
                    -NoRetry -Arguments (@('boards','work-item','create','--type',$type,'--title',[string]$item.title,
                        '--fields') + $fields + @('--output','json')))
                $created = $true
            } catch {
                $failure = $_
                $query = "$(New-AzDoSeedWiql -Project $common.Project) AND [System.Tags] CONTAINS 'az400-seed:${scenario}:$($item.id)'"
                $refs = Invoke-AzDoRest @common -Area wit -Resource wiql -Method POST -Body @{ query=$query }
                $ids = @($refs.workItems | ForEach-Object { [int]$_.id })
                $current = $null
                if ($ids.Count) {
                    $batch = Invoke-AzDoRest @common -Area wit -Resource workitems `
                        -Query @("ids=$($ids -join ',')",'$expand=Relations')
                    $current = Find-AzDoSeedItem -Items @($batch.value) -Scenario $scenario -SeedId $item.id
                }
                if (-not $current) { throw $failure }
            }
        }
        if (-not $current -or [int]$current.id -le 0) {
            throw "No work item ID returned for '$($item.id)'."
        }
        $parentLinks = @($current.relations | Where-Object { $_.rel -eq 'System.LinkTypes.Hierarchy-Reverse' })
        if ($created -and $parentId) {
            $link = @($desired | Where-Object { $_.path -eq '/relations/-' })
            [void](Invoke-AzDoRest @common -Area wit -Resource workitems -Method PATCH -NoRetry `
                -Route @("id=$($current.id)") -MediaType 'application/json-patch+json' -Body $link)
        } elseif (-not $created) {
            if ($current.fields.'System.Title' -cne $item.title -or $current.fields.'System.WorkItemType' -cne $type) {
                throw "Existing seed tag for '$($item.id)' belongs to a different title or type (ID $($current.id))."
            }
            if ($parentId -and $parentLinks.Count -and $parentLinks[0].url -notmatch "/$parentId$") {
                throw "Existing work item $($current.id) has the wrong parent."
            }
            $changes = @($desired | Where-Object {
                if ($_.path -eq '/relations/-') { return $parentLinks.Count -eq 0 }
                $field = $_.path.Substring('/fields/'.Length)
                [string]$current.fields.$field -cne [string]$_.value
            })
            if ($changes.Count) {
                [void](Invoke-AzDoRest @common -Area wit -Resource workitems -Method PATCH -NoRetry `
                    -Route @("id=$($current.id)") -MediaType 'application/json-patch+json' -Body $changes)
            }
        }

        $state = if ($created) { 'New' } else { [string]$current.fields.'System.State' }
        $path = @('New') + @(Get-AzDoStateTransitions -Type $item.type -State $item.state)
        $stateIndex = [array]::IndexOf($path, $state)
        if ($stateIndex -lt 0) {
            throw "Work item $($current.id) has incompatible state '$state' for target '$($item.state)'."
        }
        foreach ($next in @($path | Select-Object -Skip ($stateIndex + 1))) {
            [void](Invoke-AzDoRest @common -Area wit -Resource workitems -Method PATCH -NoRetry `
                -Route @("id=$($current.id)") -MediaType 'application/json-patch+json' `
                -Body @(@{ op='add'; path='/fields/System.State'; value=$next }))
        }
        [pscustomobject]@{ Seed=[string]$item.id; Id=[int]$current.id }
    } -ThrottleLimit $ThrottleLimit)

    if ($results.Count -ne $wave.Items.Count) { throw "Wave $waveNumber returned $($results.Count) of $($wave.Items.Count) items." }
    foreach ($result in $results) {
        if ($map.ContainsKey($result.Seed)) { throw "Wave returned duplicate seed '$($result.Seed)'." }
        $map[$result.Seed] = $result.Id
    }
    Write-Host "Seeded $Scenario wave $waveNumber in parallel ($($map.Count) items mapped)."
}

$binding = [pscustomobject]@{ organization=$Organization; project=$Project; projectId=$ProjectId;
    scenario=$Scenario; runId=$RunId; items=$map }
if (-not $PassThruOnly) {
    $mapPath = Join-Path $OutputDir 'work-item-map.json'
    Save-WorkItemMap -Path $mapPath -Map $binding
    Write-Host "Saved $mapPath"
}
$binding
