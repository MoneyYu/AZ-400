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
if ($Scenario -eq 'Both' -and $Project.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) {
    throw 'Project must be a valid output folder name when Scenario is Both.'
}
Write-Host "Validating approved $Scenario datasets without modifying them."
& (Join-Path $PSScriptRoot '00-Generate-DemoDatasets.ps1') -Scenario $Scenario -ValidateOnly
$selected = if ($Scenario -eq 'Both') { @('NorthwindOrderOps','ContosoEShop') } else { @($Scenario) }
foreach ($scenarioName in $selected) {
    $targetProject = if ($Scenario -eq 'Both') {
        if ($scenarioName -eq 'NorthwindOrderOps') { "$Project-OrderOps" } else { "$Project-eShop" }
    } else { $Project }
    $targetOutput = if ($Scenario -eq 'Both') { Join-Path $OutputDir $targetProject } else { $OutputDir }
    Write-Host "Scenario $scenarioName targets project '$targetProject'."
    $setup = & (Join-Path $PSScriptRoot '01-Setup-ProjectAndBoards.ps1') -Organization $Organization `
        -Project $targetProject -Scenario $scenarioName -CreateProject:$CreateProject `
        -AllowExistingProject:$AllowExistingProject -OutputDir $targetOutput -DryRun:$DryRun
    $seedArgs = @{
        Organization=$Organization; Project=$targetProject; Scenario=$scenarioName; ManagedScenario=$scenarioName
        OutputDir=$targetOutput; ThrottleLimit=$ThrottleLimit; DryRun=$DryRun; AllowExistingProject=$AllowExistingProject; PassThruOnly=$true
    }
    if (-not $DryRun) { $seedArgs.ProjectId = $setup.id; $seedArgs.RunId = $setup.runId }
    $result = & (Join-Path $PSScriptRoot '02-Seed-WorkItems.ps1') @seedArgs
    if (-not $DryRun) {
        $map = [pscustomobject]@{
            organization=$Organization; project=$targetProject; projectId=$setup.id; scenario=$scenarioName
            runId=$setup.runId; items=$result.items
        }
        $path = Join-Path $targetOutput 'work-item-map.json'
        Save-WorkItemMap -Path $path -Map $map
        Write-Host "Saved $path"
    } else {
        Write-Host "Plan: save work-item-map.json under $targetOutput (no files written in dry-run)."
    }
}
if (-not $SkipGitPush) { Write-Host 'Git push provisioning is not implemented at this stage.' }
if (-not $SkipPipelines) { Write-Host 'Pipeline provisioning is not implemented at this stage.' }
