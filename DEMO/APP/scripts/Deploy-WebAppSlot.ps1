#Requires -Version 7.0
<#
.SYNOPSIS
  Zip-deploy Northwind OrderOps to an App Service slot and verify health plus /api/info.

.DESCRIPTION
  Uses `az webapp deploy`. Omit -Slot (or pass production) for the production site.
  Staging and canary are real deployment slots. Verification retries /health/ready and
  compares /api/info version and gitSha when those expectations are provided.
  Short and full SHAs match when one is a prefix of the other.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ResourceGroup,

    [Parameter(Mandatory = $true)]
    [string]$WebAppName,

    [string]$Slot,

    [string]$PackagePath,

    [string]$ExpectedVersion,

    [string]$ExpectedSha,

    [switch]$VerifyOnly,

    [ValidateRange(1, 40)]
    [int]$RetryCount = 12,

    [ValidateRange(1, 60)]
    [int]$RetrySeconds = 10
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ResourceGroup) -or $ResourceGroup -like '<*') {
    throw "Set -ResourceGroup to the class resource group. Do not hardcode a real subscription id in the repo."
}
if ([string]::IsNullOrWhiteSpace($WebAppName) -or $WebAppName -like '<*') {
    throw "Set -WebAppName to the class App Service name."
}
if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw "Azure CLI (az) is required. Run 'az login' before deploying."
}

$slotName = $Slot
if ($slotName -eq 'production') { $slotName = '' }

if (-not $VerifyOnly) {
    if ([string]::IsNullOrWhiteSpace($PackagePath)) {
        throw "-PackagePath is required unless -VerifyOnly is set."
    }
    if (-not (Test-Path -LiteralPath $PackagePath)) {
        throw "Package not found: $PackagePath"
    }
    $deployArgs = @(
        'webapp', 'deploy',
        '--resource-group', $ResourceGroup,
        '--name', $WebAppName,
        '--src-path', (Resolve-Path -LiteralPath $PackagePath).Path,
        '--type', 'zip'
    )
    if (-not [string]::IsNullOrWhiteSpace($slotName)) {
        $deployArgs += @('--slot', $slotName)
    }
    Write-Host ("az {0}" -f ($deployArgs -join ' '))
    & az @deployArgs
    if ($LASTEXITCODE -ne 0) {
        $where = if ($slotName) { $slotName } else { 'production' }
        throw "az webapp deploy failed for $WebAppName/$where (exit $LASTEXITCODE)."
    }
}

function Get-SiteHost {
    $show = @('webapp', 'show', '-g', $ResourceGroup, '-n', $WebAppName, '--query', 'defaultHostName', '-o', 'tsv')
    if (-not [string]::IsNullOrWhiteSpace($slotName)) {
        $show += @('--slot', $slotName)
    }
    $hostName = (& az @show)
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($hostName)) {
        throw "Could not resolve the hostname for '$WebAppName'. Confirm the app exists in resource group '$ResourceGroup'."
    }
    return $hostName.Trim()
}

function Get-InfoValue {
    param($Object, [string[]]$Names)
    if ($null -eq $Object) { return $null }
    foreach ($name in $Names) {
        $prop = $Object.PSObject.Properties | Where-Object { $_.Name -eq $name } | Select-Object -First 1
        if ($prop -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            return [string]$prop.Value
        }
    }
    return $null
}

function Test-ShaMatch {
    param([string]$Expected, [string]$Actual)
    if ([string]::IsNullOrWhiteSpace($Expected)) { return $true }
    if ([string]::IsNullOrWhiteSpace($Actual)) { return $false }
    $left = $Expected.Trim().ToLowerInvariant()
    $right = $Actual.Trim().ToLowerInvariant()
    return ($left -eq $right -or $right.StartsWith($left) -or $left.StartsWith($right))
}

$hostName = Get-SiteHost
$base = "https://$hostName"
Write-Host "Verify: $base"
$lastError = $null
for ($attempt = 1; $attempt -le $RetryCount; $attempt++) {
    try {
        $ready = Invoke-WebRequest -Uri "$base/health/ready" -Method Get -UseBasicParsing -TimeoutSec 20
        if ($ready.StatusCode -ne 200) {
            throw "GET /health/ready returned HTTP $($ready.StatusCode), expected 200."
        }
        $info = Invoke-RestMethod -Uri "$base/api/info" -Method Get -TimeoutSec 20
        $version = Get-InfoValue -Object $info -Names @('version', 'appVersion', 'informationalVersion')
        $sha = Get-InfoValue -Object $info -Names @('gitSha', 'gitSHA', 'commitSha', 'sha', 'sourceRevisionId')
        if ([string]::IsNullOrWhiteSpace($version) -or [string]::IsNullOrWhiteSpace($sha)) {
            throw "/api/info is missing version or gitSha. Body: $($info | ConvertTo-Json -Compress)"
        }
        if (-not [string]::IsNullOrWhiteSpace($ExpectedVersion) -and $version -ne $ExpectedVersion -and $version -notlike "$ExpectedVersion*") {
            throw "Version mismatch. Expected '$ExpectedVersion' but /api/info returned '$version'."
        }
        if (-not (Test-ShaMatch -Expected $ExpectedSha -Actual $sha)) {
            throw "gitSha mismatch. Expected '$ExpectedSha' but /api/info returned '$sha'."
        }
        Write-Host "Ready:   HTTP $($ready.StatusCode)"
        Write-Host "Version: $version"
        Write-Host "gitSha:  $sha"
        return
    }
    catch {
        $lastError = $_.Exception.Message
        Write-Warning "Attempt $attempt/$RetryCount failed: $lastError"
        if ($attempt -lt $RetryCount) {
            Start-Sleep -Seconds $RetrySeconds
        }
    }
}

$slotLabel = if ($slotName) { $slotName } else { 'production' }
throw @"
Verification failed for $WebAppName ($slotLabel) at $base after $RetryCount attempts.
Last error: $lastError
Check the slot hostname, WEBSITE_RUN_FROM_PACKAGE, and that /health/ready returns 200 before comparing /api/info.
"@
