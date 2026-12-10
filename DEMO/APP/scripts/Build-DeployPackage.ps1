#Requires -Version 7.0
<#
.SYNOPSIS
  Restore, test, publish, and zip Northwind OrderOps for App Service Run-From-Package.

.DESCRIPTION
  Classroom entry point shared by local demo prep and both CI systems.
  The zip contents are the publish folder (not a nested directory) so Linux App Service
  can unpack it to /home/site/wwwroot.

  Package mode (-UseNuGetPricingPackage) passes the MSBuild switch the web project expects:
    -p:UseNuGetPricingPackage=true -p:PricingPackageVersion=<version>
  A local .nupkg directory is packed on demand. An HTTP(S) -PricingFeed is used as-is.
  Feed credentials are read from NUGET_AUTH_TOKEN and are never accepted as a parameter.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [string]$CommitSha,

    [switch]$UseNuGetPricingPackage,

    [string]$PricingPackageVersion,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    # Optional classroom/enterprise restore source. Cloud pipelines leave this unset and use the
    # repository's normal public NuGet source; the local command line can provide an approved proxy.
    [string]$RestoreSource,

    # Directory of .nupkg files, or an HTTP(S) feed URL. Defaults to dist\nupkg.
    [string]$PricingFeed,

    # CI can supply its cleaned artifact-staging directory to avoid publishing old results.
    [string]$TestResultsDirectory,

    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'

$versionInfo = & (Join-Path $PSScriptRoot 'Resolve-DemoVersion.ps1') -Version $Version
$Version = $versionInfo.Version
if ($UseNuGetPricingPackage) {
    if ([string]::IsNullOrWhiteSpace($PricingPackageVersion)) {
        throw "-PricingPackageVersion is required with -UseNuGetPricingPackage."
    }
    $pricingVersionInfo = & (Join-Path $PSScriptRoot 'Resolve-DemoVersion.ps1') -Version $PricingPackageVersion
    $PricingPackageVersion = $pricingVersionInfo.Version
}

$appRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $appRoot 'Northwind.OrderOps.sln'
$webProject = Join-Path $appRoot 'src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj'
$pricingProject = Join-Path $appRoot 'src\Northwind.Pricing\Northwind.Pricing.csproj'
$dist = Join-Path $appRoot 'dist'
$publishDir = Join-Path $dist 'publish'
$testDir = if ([string]::IsNullOrWhiteSpace($TestResultsDirectory)) {
    Join-Path $dist 'test-results'
} else {
    [IO.Path]::GetFullPath($TestResultsDirectory)
}
$zipPath = Join-Path $dist ("northwind-orderops-{0}.zip" -f $Version)

if (-not (Test-Path -LiteralPath $solution)) {
    throw "Solution not found: $solution"
}
if (-not (Test-Path -LiteralPath $webProject)) {
    throw "Web project not found: $webProject"
}
if ([string]::IsNullOrWhiteSpace($CommitSha)) {
    $CommitSha = 'local'
    Push-Location $appRoot
    try {
        $sha = (& git rev-parse HEAD 2>$null)
        if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($sha)) {
            $CommitSha = $sha.Trim()
        }
    }
    finally {
        Pop-Location
    }
}

function Invoke-DotNet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$ArgumentList,
        [Parameter(Mandatory = $true)]
        [string]$Failure
    )
    Write-Host ("dotnet {0}" -f ($ArgumentList -join ' '))
    & dotnet @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "$Failure (dotnet exit $LASTEXITCODE)."
    }
}

function New-DeployZip {
    param(
        [Parameter(Mandatory = $true)][string]$SourceDir,
        [Parameter(Mandatory = $true)][string]$Destination
    )
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $Destination) {
        Remove-Item -LiteralPath $Destination -Force
    }
    $zip = [System.IO.Compression.ZipFile]::Open($Destination, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $base = (Resolve-Path -LiteralPath $SourceDir).Path.TrimEnd('\', '/')
        Get-ChildItem -LiteralPath $SourceDir -Recurse -File | ForEach-Object {
            $relative = $_.FullName.Substring($base.Length).TrimStart('\', '/') -replace '\\', '/'
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $_.FullName, $relative, [System.IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally {
        $zip.Dispose()
    }
}

$nugetConfig = $null
$originalNuGetPackages = $env:NUGET_PACKAGES
$usingIsolatedPackageCache = $false
try {
    New-Item -ItemType Directory -Force -Path $dist, $testDir | Out-Null
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    # -c is valid for pack/test/publish, not restore. --configfile is restore-only.
    $msbuild = @("-p:Version=$Version", "-p:SourceRevisionId=$CommitSha")
    if ($versionInfo.RequiresAssemblyVersionOverride) {
        $msbuild += @('-p:AssemblyVersion=0.0.0.0', '-p:FileVersion=0.0.0.0')
    }
    if ($env:CI -or $env:TF_BUILD -or $env:GITHUB_ACTIONS) {
        $msbuild += '-p:ContinuousIntegrationBuild=true'
    }
    $config = @('-c', $Configuration)
    $restoreExtra = @()
    $packageProps = @()

    if (-not [string]::IsNullOrWhiteSpace($RestoreSource) -and -not $PSBoundParameters.ContainsKey('PricingFeed')) {
        $restoreExtra += @('--source', $RestoreSource)
    }

    if ($UseNuGetPricingPackage) {
        $feed = $PricingFeed
        if ([string]::IsNullOrWhiteSpace($feed)) {
            $feed = Join-Path $dist 'nupkg'
        }
        $isRemote = $feed -match '^https?://'
        if ($isRemote) {
            $safeVersion = $PricingPackageVersion -replace '[^0-9A-Za-z\.-]', '-'
            $env:NUGET_PACKAGES = Join-Path $dist ("nuget-packages-$safeVersion")
            if (Test-Path -LiteralPath $env:NUGET_PACKAGES) {
                Remove-Item -LiteralPath $env:NUGET_PACKAGES -Recurse -Force
            }
            New-Item -ItemType Directory -Force -Path $env:NUGET_PACKAGES | Out-Null
            $usingIsolatedPackageCache = $true
        }
        if ($isRemote -and [string]::IsNullOrWhiteSpace($env:NUGET_AUTH_TOKEN)) {
            throw "A remote pricing feed needs NUGET_AUTH_TOKEN. In a local shell use a GitHub Packages classic PAT with read:packages or an Azure Artifacts PAT with Packaging (Read). In CI, export the GitHub/Azure credential provisioned by the pipeline task into NUGET_AUTH_TOKEN."
        }
        if (-not $isRemote) {
            New-Item -ItemType Directory -Force -Path $feed | Out-Null
            $feed = (Resolve-Path -LiteralPath $feed).Path
            $existing = @(Get-ChildItem -LiteralPath $feed -Filter "Northwind.Pricing.$PricingPackageVersion.nupkg" -ErrorAction SilentlyContinue)
            if (-not $existing) {
                if (-not (Test-Path -LiteralPath $pricingProject)) {
                    throw "Pricing project not found: $pricingProject"
                }
                $pricingMsbuild = @("-p:PackageId=Northwind.Pricing", "-p:Version=$PricingPackageVersion")
                if ($pricingVersionInfo.RequiresAssemblyVersionOverride -and -not $versionInfo.RequiresAssemblyVersionOverride) {
                    $pricingMsbuild += @('-p:AssemblyVersion=0.0.0.0', '-p:FileVersion=0.0.0.0')
                }
                Invoke-DotNet -ArgumentList (@('pack', $pricingProject, '-o', $feed, '--nologo') + $config + $msbuild + $pricingMsbuild) -Failure 'Failed to pack Northwind.Pricing'
            }
        }

        $sourceKey = 'pricing-feed'
        $credential = ''
        $token = $env:NUGET_AUTH_TOKEN
        if ($isRemote -and -not [string]::IsNullOrWhiteSpace($token)) {
            if ($feed -match 'nuget\.pkg\.github\.com') { $sourceKey = 'github' }
            $escaped = [System.Security.SecurityElement]::Escape($token)
            $credential = @"
  <packageSourceCredentials>
    <$sourceKey>
      <add key="Username" value="az400-demo" />
      <add key="ClearTextPassword" value="$escaped" />
    </$sourceKey>
  </packageSourceCredentials>
"@
        }
        $nugetConfig = Join-Path $dist 'nuget.ci.config'
        $feedXml = [System.Security.SecurityElement]::Escape($feed)
        $dependencyFeed = if ([string]::IsNullOrWhiteSpace($RestoreSource)) {
            'https://api.nuget.org/v3/index.json'
        }
        else {
            $RestoreSource
        }
        $dependencyFeedXml = [System.Security.SecurityElement]::Escape($dependencyFeed)
        @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="$sourceKey" value="$feedXml" />
    <add key="dependency-feed" value="$dependencyFeedXml" />
  </packageSources>
$credential
</configuration>
"@ | Set-Content -LiteralPath $nugetConfig -Encoding utf8
        $restoreExtra = @('--configfile', $nugetConfig)
        $packageProps = @("-p:UseNuGetPricingPackage=true", "-p:PricingPackageVersion=$PricingPackageVersion")
        Write-Host "Pricing package mode: $PricingPackageVersion from $sourceKey"
    }

    Invoke-DotNet -ArgumentList (@('restore', $solution, '--nologo') + $msbuild + $restoreExtra + $packageProps) -Failure 'Restore failed'
    if (-not $SkipTests) {
        Invoke-DotNet -ArgumentList (@(
                'test', $solution, '--nologo', '--no-restore',
                '--results-directory', $testDir,
                '--logger', 'trx',
                '--collect:XPlat Code Coverage'
            ) + $config + $msbuild + $packageProps) -Failure 'Tests failed'
    }

    Invoke-DotNet -ArgumentList (@(
            'publish', $webProject, '--nologo', '--no-restore',
            '-o', $publishDir, '-p:UseAppHost=false'
        ) + $config + $msbuild + $packageProps) -Failure 'Publish failed'

    if (-not (Get-ChildItem -LiteralPath $publishDir -File -ErrorAction SilentlyContinue)) {
        throw "Publish output is empty: $publishDir"
    }
    New-DeployZip -SourceDir $publishDir -Destination $zipPath
    if (-not (Test-Path -LiteralPath $zipPath)) {
        throw "Package was not created: $zipPath"
    }
    if ($UseNuGetPricingPackage -and $isRemote) {
        $installedPackageRoot = Join-Path $env:NUGET_PACKAGES "northwind.pricing\$($PricingPackageVersion.ToLowerInvariant())"
        if (-not (Test-Path -LiteralPath $installedPackageRoot -PathType Container)) {
            throw "Package mode completed, but '$installedPackageRoot' was not populated from the selected feed."
        }
        $evidence = @{
            packageId       = 'Northwind.Pricing'
            version         = $PricingPackageVersion
            feed            = $feed
            nugetPackages   = $env:NUGET_PACKAGES
            installedFolder = (Resolve-Path -LiteralPath $installedPackageRoot).Path
            appVersion      = $Version
            commitSha       = $CommitSha
            createdUtc      = [DateTimeOffset]::UtcNow.ToString('o')
        }
        $evidence | ConvertTo-Json -Depth 4 | Set-Content `
          -LiteralPath (Join-Path $dist 'pricing-package-evidence.json') -Encoding utf8
    }
    Write-Host "Package: $zipPath"
    Write-Host "Version: $Version"
    Write-Host "Commit:  $CommitSha"
}
finally {
    if ($nugetConfig -and (Test-Path -LiteralPath $nugetConfig) -and -not [string]::IsNullOrWhiteSpace($env:NUGET_AUTH_TOKEN)) {
        Remove-Item -LiteralPath $nugetConfig -Force -ErrorAction SilentlyContinue
    }
    if ($usingIsolatedPackageCache) {
        if ([string]::IsNullOrWhiteSpace($originalNuGetPackages)) {
            Remove-Item Env:NUGET_PACKAGES -ErrorAction SilentlyContinue
        }
        else {
            $env:NUGET_PACKAGES = $originalNuGetPackages
        }
    }
}
