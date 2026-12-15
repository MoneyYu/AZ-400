#Requires -Version 7.0
<#
.SYNOPSIS
  Verify the selected CI artifact's manifest, package hash and source commit.
.DESCRIPTION
  Use -VerifySuccessfulRun in Azure Pipelines to reject manually selected failed or
  incomplete runs. SYSTEM_ACCESSTOKEN, SYSTEM_COLLECTIONURI and SYSTEM_TEAMPROJECT
  must be available to the job; the token is never passed on the command line.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ArtifactPath,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string]$ExpectedSha,

    [switch]$VerifySuccessfulRun,

    [string]$RunId
)

$ErrorActionPreference = 'Stop'
$manifestPath = Join-Path $ArtifactPath 'manifest.json'
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "CI artifact manifest not found: $manifestPath"
}
$manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json
$null = & (Join-Path $PSScriptRoot 'Resolve-DemoVersion.ps1') -Version ([string]$manifest.version)
if ([string]$manifest.sourceSha -notmatch '^[0-9a-fA-F]{40}$' -or
    $manifest.sourceSha -ine $ExpectedSha) {
    throw "CI artifact source SHA does not match the selected pipeline run: $ExpectedSha"
}
$expectedName = "northwind-orderops-$($manifest.version).zip"
if ([string]$manifest.package -cne $expectedName -or
    [IO.Path]::GetFileName([string]$manifest.package) -cne [string]$manifest.package) {
    throw 'CI artifact package name does not match its version.'
}
$packages = @(Get-ChildItem -LiteralPath $ArtifactPath -Filter 'northwind-orderops-*.zip' -File)
if ($packages.Count -ne 1 -or $packages[0].Name -cne $expectedName) {
    throw 'CI artifact must contain exactly one versioned Northwind ZIP.'
}
if ([string]$manifest.sha256 -notmatch '^[0-9a-fA-F]{64}$' -or
    (Get-FileHash -LiteralPath $packages[0].FullName -Algorithm SHA256).Hash -ine $manifest.sha256) {
    throw 'CI artifact ZIP checksum does not match its manifest.'
}

if ($VerifySuccessfulRun) {
    if ($RunId -notmatch '^\d+$' -or [string]::IsNullOrWhiteSpace($env:SYSTEM_ACCESSTOKEN) -or
        [string]::IsNullOrWhiteSpace($env:SYSTEM_COLLECTIONURI) -or
        [string]::IsNullOrWhiteSpace($env:SYSTEM_TEAMPROJECT)) {
        throw 'A selected CI run ID and the Azure Pipelines job authorization token are required.'
    }
    $collection = $env:SYSTEM_COLLECTIONURI.TrimEnd('/')
    $project = [Uri]::EscapeDataString($env:SYSTEM_TEAMPROJECT)
    $uri = "$collection/$project/_apis/build/builds/${RunId}?api-version=7.1"
    $run = Invoke-RestMethod -Uri $uri -Headers @{ Authorization = "Bearer $env:SYSTEM_ACCESSTOKEN" }
    if ($run.status -ne 'completed' -or $run.result -ne 'succeeded' -or $run.sourceVersion -ine $ExpectedSha) {
        throw "Selected CI run $RunId is not a successful completed run for $ExpectedSha."
    }
    Write-Host "Verified successful CI run $RunId."
}

[pscustomobject]@{
    Version = [string]$manifest.version
    SourceSha = [string]$manifest.sourceSha
    PackagePath = $packages[0].FullName
    Sha256 = [string]$manifest.sha256
}
