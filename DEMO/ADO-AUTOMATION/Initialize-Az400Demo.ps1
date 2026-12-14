#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Organization,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Project,
    [ValidateSet('NorthwindOrderOps','ContosoEShop','Both')][string]$Scenario = 'Both',
    [switch]$CreateProject,
    [switch]$AllowExistingProject,
    [ValidateRange(1,64)][int]$ThrottleLimit = 6,
    [switch]$DryRun,
    [switch]$SkipGitPush,
    [switch]$SkipPipelines,
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output')
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget -Organization $Organization -Project $Project
Write-Host "Validating approved $Scenario datasets without modifying them."
& (Join-Path $PSScriptRoot '00-Generate-DemoDatasets.ps1') -Scenario $Scenario -ValidateOnly
$setup = & (Join-Path $PSScriptRoot '01-Setup-ProjectAndBoards.ps1') -Organization $Organization -Project $Project -Scenario $Scenario -CreateProject:$CreateProject -AllowExistingProject:$AllowExistingProject -OutputDir $OutputDir -DryRun:$DryRun
$selected = if ($Scenario -eq 'Both') { @('NorthwindOrderOps','ContosoEShop') } else { @($Scenario) }
$scenarioMaps = [ordered]@{}
foreach ($scenarioName in $selected) {
    $seedArgs = @{
        Organization=$Organization; Project=$Project; Scenario=$scenarioName; ManagedScenario=$Scenario
        OutputDir=$OutputDir; ThrottleLimit=$ThrottleLimit; DryRun=$DryRun; AllowExistingProject=$AllowExistingProject; PassThruOnly=$true
    }
    if (-not $DryRun) { $seedArgs.ProjectId = $setup.id; $seedArgs.RunId = $setup.runId }
    $result = & (Join-Path $PSScriptRoot '02-Seed-WorkItems.ps1') @seedArgs
    if (-not $DryRun) { $scenarioMaps[$scenarioName] = $result.items }
}
if (-not $DryRun) {
    $combined = [pscustomobject]@{
        organization=$Organization; project=$Project; projectId=$setup.id; scenario=$Scenario
        runId=$setup.runId; items=if ($Scenario -eq 'Both') { $scenarioMaps } else { $scenarioMaps[$Scenario] }
    }
    $path = Join-Path $OutputDir 'work-item-map.json'
    Save-WorkItemMap -Path $path -Map $combined
    Write-Host "Saved $path"
} else { Write-Host "Plan: save work-item-map.json under $OutputDir (no files written in dry-run)." }
if (-not $SkipGitPush) { Write-Host 'Git push provisioning is not implemented at this stage.' }
if (-not $SkipPipelines) { Write-Host 'Pipeline provisioning is not implemented at this stage.' }
