#Requires -Version 7.0
[CmdletBinding(SupportsShouldProcess,ConfirmImpact='High')]
param(
    [Parameter(Mandatory)][string]$Organization,
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][ValidateSet('NorthwindOrderOps','ContosoEShop')][string]$Scenario,
    [string]$OutputDir = (Join-Path $env:TEMP 'az400-ado-output'),
    [switch]$CleanWorkItems,
    [switch]$DeleteProject,
    [switch]$AllowExistingProject,
    [ValidateSet('WSLC','Docker','ACI','WindowsSandbox')][string]$StopSandboxAgent,
    [string]$AgentResourceGroup,
    [string]$ContainerId,
    [string]$ContainerName
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\AzDoCli.ps1')
Assert-AzDoTarget $Organization $Project
if ($DeleteProject -and $CleanWorkItems) { throw 'Choose project deletion or scoped work-item cleanup, not both.' }
if (-not ($DeleteProject -or $CleanWorkItems -or $StopSandboxAgent)) {
    throw 'Select -CleanWorkItems, -StopSandboxAgent, or -DeleteProject.'
}
if ($StopSandboxAgent -eq 'ACI' -and -not $AgentResourceGroup) {
    throw 'Stopping an ACI sandbox requires -AgentResourceGroup.'
}

$display = "$Organization / $Project ($Scenario)"
if ($StopSandboxAgent -and $PSCmdlet.ShouldProcess($display,"Stop/remove the $StopSandboxAgent sandbox")) {
    $stopScript = Join-Path $PSScriptRoot 'agent\Stop-SelfHostedAgent.ps1'
    if (-not (Test-Path -LiteralPath $stopScript -PathType Leaf)) {
        throw 'Sandbox stop hook is not installed; no project was changed.'
    }
    $stopArgs = @{ Carrier=$StopSandboxAgent }
    if ($AgentResourceGroup) { $stopArgs.ResourceGroup = $AgentResourceGroup }
    if ($ContainerId) { $stopArgs.ContainerId = $ContainerId }
    if ($ContainerName) { $stopArgs.ContainerName = $ContainerName }
    & $stopScript @stopArgs
}
$clean = $CleanWorkItems -and $PSCmdlet.ShouldProcess($display,'Recycle exact AZ-400 scenario work items')
$delete = $DeleteProject -and $PSCmdlet.ShouldProcess($display,'Delete the entire managed Azure DevOps project')
if (-not ($clean -or $delete)) { return }

$info = Get-AzDoProject -Organization $Organization -Project $Project
if (-not $info) { Write-Host "Project '$Project' is already absent."; return }
[void](Assert-AzDoProjectAuthorization -ProjectInfo $info -Scenario $Scenario `
    -AllowExistingProject:($AllowExistingProject -and -not $DeleteProject))
$target = @{ Organization=$Organization; Project=$Project; ProjectId=[string]$info.id; OutputDir=$OutputDir }
if ($delete) {
    [void](Invoke-AzDoRest @target -Area core -Resource projects -Route @("projectId=$($info.id)") `
        -Method DELETE -NoRetry)
    Write-Host "Requested deletion of managed project $Project ($($info.id))."
    return
}

$wiql = Invoke-AzDoRest @target -Area wit -Resource wiql -Method POST `
    -Body @{ query=(New-AzDoSeedWiql -Project $Project) }
$ids = @($wiql.workItems | ForEach-Object { [int]$_.id } | Where-Object { $_ -gt 0 } | Sort-Object -Unique)
$items = @()
for ($index = 0; $index -lt $ids.Count; $index += 200) {
    $batch = @($ids[$index..([Math]::Min($index + 199,$ids.Count - 1))])
    $page = Invoke-AzDoRest @target -Area wit -Resource workitems -Query @("ids=$($batch -join ',')")
    $items += @($page.value | Where-Object {
        $tags = @($_.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() })
        $tags -ccontains 'az400-demo' -and @($tags | Where-Object {
            $_.StartsWith("az400-seed:${Scenario}:",[StringComparison]::Ordinal)
        }).Count -gt 0
    })
}
foreach ($item in $items) {
    [void](Invoke-AzDoRest @target -Area wit -Resource workitems -Route @("id=$($item.id)") `
        -Query @('destroy=false') -Method DELETE -NoRetry)
}
Write-Host "Recycled $($items.Count) exact $Scenario seed work items in '$Project'."
