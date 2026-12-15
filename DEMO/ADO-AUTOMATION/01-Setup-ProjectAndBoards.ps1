#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Organization,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Project,
    [ValidateSet('NorthwindOrderOps','ContosoEShop','Both')][string]$Scenario = 'Both',
    [switch]$CreateProject,
    [switch]$AllowExistingProject,
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output'),
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget -Organization $Organization -Project $Project

$runId = [guid]::NewGuid().ToString()
$projectInfo = if (-not $DryRun) { Get-AzDoProject -Organization $Organization -Project $Project }
if ($DryRun) {
    Write-Host "Plan: inspect project '$Project'; $(if ($CreateProject) {'create a fresh Agile project'} else {'require a managed project or explicit permission'})."
    $projectId = '<project-id>'
} elseif ($CreateProject) {
    if ($projectInfo) { throw "Project '$Project' already exists; -CreateProject requires a fresh project." }
    $created = New-AzDoProject -Organization $Organization -Project $Project -Scenario $Scenario -RunId $runId
    $projectId = [string]$created.id
    if (-not $projectId) { throw 'Azure CLI did not return a project ID.' }
    $ready = $null
    for ($i = 0; $i -lt 30; $i++) {
        $ready = Get-AzDoProject -Organization $Organization -Project $Project
        if ($ready -and $ready.state -eq 'wellFormed') { break }
        Start-Sleep -Seconds 2
    }
    if (-not $ready -or $ready.state -ne 'wellFormed') { throw "Project '$Project' did not become ready." }
} else {
    if (-not $projectInfo) { throw "Project '$Project' was not found; specify -CreateProject to create it." }
    $runId = Assert-AzDoProjectAuthorization -ProjectInfo $projectInfo -Scenario $Scenario -AllowExistingProject:$AllowExistingProject
    $projectId = [string]$projectInfo.id
    if (-not $projectId) { throw 'Existing project has no ID.' }
}

$common = @{ Organization=$Organization; Project=$Project; ProjectId=$projectId; OutputDir=$OutputDir; DryRun=$DryRun }
$teams = @{}
$areas = @{}
$iterations = @{}
foreach ($teamName in @('Platform Team','Commerce Team','Release Engineering')) {
    if ($DryRun) { Write-Host "Plan: ensure team $teamName"; continue }
    $teams[$teamName] = Get-OrCreateTeam -Organization $Organization -Project $Project -Name $teamName
}
foreach ($areaName in @('Platform','Storefront','OrderOps','ReleaseEng','Security')) {
    if ($DryRun) { Write-Host "Plan: ensure area $areaName"; continue }
    $areas[$areaName] = Get-OrCreateArea @common -Name $areaName
}
$sprint1 = [datetime]::Today.AddDays(-56)
for ($n = 1; $n -le 6; $n++) {
    $name = "Sprint $n"
    $start = $sprint1.AddDays(14 * ($n - 1))
    $finish = $start.AddDays(13)
    if ($DryRun) { Write-Host "Plan: ensure $name ($($start.ToString('yyyy-MM-dd')) to $($finish.ToString('yyyy-MM-dd')))"; continue }
    $iterations[$name] = Get-OrCreateIteration @common -Name $name -Start $start -Finish $finish
}

$rootIterationId = $null
if (-not $DryRun) {
    $iterRoot = Invoke-AzDoRest @common -Area wit -Resource classificationnodes -Route @('structureGroup=iterations') -Query @('$depth=1')
    $rootIterationId = [string]$iterRoot.identifier
}
$teamAreas = @{
    'Platform Team' = @('Platform','Security')
    'Commerce Team' = @('Storefront','OrderOps')
    'Release Engineering' = @('ReleaseEng')
}
foreach ($teamName in @('Platform Team','Commerce Team','Release Engineering')) {
    if ($DryRun) { Write-Host "Plan: map all sprints and assigned areas to $teamName"; continue }
    $teamId = [string]$teams[$teamName].id
    if (-not $teamId) { throw "Team $teamName has no ID." }
    if ($rootIterationId) {
        [void](Invoke-AzDo -Organization $Organization -Project $Project -Arguments @('boards','iteration','team','set-backlog-iteration','--team',$teamId,'--id',$rootIterationId,'--output','json'))
    }
    $existing = @(ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -Arguments @('boards','iteration','team','list','--team',$teamId,'--output','json')))
    foreach ($n in 1..6) {
        $id = [string]$iterations["Sprint $n"].identifier
        if (-not $id) { throw "Sprint $n has no identifier." }
        if (-not @($existing | Where-Object { $_.id -eq $id }).Count) {
            [void](Invoke-AzDo -Organization $Organization -Project $Project -NoRetry -Arguments @('boards','iteration','team','add','--team',$teamId,'--id',$id,'--output','json'))
        }
    }
    $currentAreas = ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -Arguments @('boards','area','team','list','--team',$teamId,'--output','json'))
    $hasDefaultArea = -not [string]::IsNullOrWhiteSpace([string]$currentAreas.defaultValue) -and @($currentAreas.values).Count -gt 0
    foreach ($areaName in $teamAreas[$teamName]) {
        $path = "$Project\$areaName"
        if (-not @($currentAreas.values | Where-Object { $_.value -eq $path }).Count) {
            $areaArgs = @('boards','area','team','add','--team',$teamId,'--path',$path,'--include-sub-areas','true','--output','json')
            if (-not $hasDefaultArea) { $areaArgs += '--set-as-default'; $hasDefaultArea = $true }
            [void](Invoke-AzDo -Organization $Organization -Project $Project -NoRetry -Arguments $areaArgs)
        }
    }
}

$safeProject = Escape-WiqlLiteral $Project
$queries = [ordered]@{
    'Active Sprint Work' = "[System.IterationPath] UNDER '$safeProject\Sprint 5' AND [System.State] = 'Active'"
    'High-Priority Bugs' = "[System.WorkItemType] = 'Bug' AND [Microsoft.VSTS.Common.Priority] <= 2 AND [System.State] <> 'Closed'"
    'Technical Debt Backlog' = "([System.Tags] CONTAINS 'technical-debt' OR [System.Tags] CONTAINS 'dependency') AND [System.State] <> 'Closed'"
    'CD Strategy Readiness' = "[System.Tags] CONTAINS 'release' AND [System.State] <> 'Closed'"
    'Security and Quality Items' = "([System.Tags] CONTAINS 'security' OR [System.Tags] CONTAINS 'quality')"
}
if (-not $DryRun) {
    $folder = Invoke-AzDoRest @common -Area wit -Resource queries -Route @('query=Shared Queries') -Query @('$depth=1')
}
foreach ($queryName in $queries.Keys) {
    if ($DryRun) { Write-Host "Plan: ensure shared query $queryName"; continue }
    if (@($folder.children | Where-Object { $_.name -ceq $queryName }).Count) { continue }
    $wiql = "SELECT [System.Id], [System.Title], [System.State] FROM WorkItems WHERE [System.TeamProject] = '$safeProject' AND [System.Tags] CONTAINS 'az400-demo' AND $($queries[$queryName]) ORDER BY [System.Id]"
    [void](Invoke-AzDoRest @common -Area wit -Resource queries -Method POST -NoRetry -Route @('query=Shared Queries') -Body @{ name=$queryName; wiql=$wiql })
}
if (-not $DryRun) { [pscustomobject]@{ id=$projectId; runId=$runId } }
