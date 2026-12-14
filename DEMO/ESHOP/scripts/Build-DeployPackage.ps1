#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Version,
    [string] $CommitSha,
    [ValidateSet('Debug', 'Release')]
    [string] $Configuration = 'Release',
    [string] $RestoreSource,
    [switch] $UseNuGetCorePackage,
    [string] $CorePackageVersion,
    [string] $CorePackageFeed,
    [string] $TestResultsDirectory,
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
$versionInfo = & (Join-Path $PSScriptRoot 'Resolve-DemoVersion.ps1') -Version $Version
$Version = $versionInfo.Version
if ($UseNuGetCorePackage) {
    if ([string]::IsNullOrWhiteSpace($CorePackageVersion)) {
        throw '-CorePackageVersion is required with -UseNuGetCorePackage.'
    }
    $coreVersionInfo = & (Join-Path $PSScriptRoot 'Resolve-DemoVersion.ps1') -Version $CorePackageVersion
    $CorePackageVersion = $coreVersionInfo.Version
}
elseif ($CorePackageVersion -or $CorePackageFeed) {
    throw 'CorePackageVersion and CorePackageFeed require -UseNuGetCorePackage.'
}

function Resolve-PackageSource([string] $Source) {
    if ($Source -match '^https?://') {
        $uri = $null
        if (-not [Uri]::TryCreate($Source, [UriKind]::Absolute, [ref]$uri) -or
            $uri.Scheme -notin @('http', 'https') -or $uri.UserInfo -or $uri.Query -or $uri.Fragment) {
            throw 'Package feed URLs must not contain credentials, query strings, or fragments.'
        }
        return $uri.AbsoluteUri.TrimEnd('/')
    }
    if ($Source -match '://') { throw 'Package feeds must be local directories or HTTP(S) URLs without credentials.' }
    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw "Package feed directory does not exist: $Source"
    }
    return (Resolve-Path -LiteralPath $Source).Path.TrimEnd('\', '/')
}

if ($CorePackageFeed) { $CorePackageFeed = Resolve-PackageSource $CorePackageFeed }
if ($RestoreSource -match '^https?://') {
    $null = Resolve-PackageSource $RestoreSource
}

$appRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$solution = Join-Path $appRoot 'Contoso.eShop.sln'
$web = Join-Path $appRoot 'src\Contoso.eShop.Web\Contoso.eShop.Web.csproj'
$core = Join-Path $appRoot 'src\Contoso.eShop.Core\Contoso.eShop.Core.csproj'
$dist = Join-Path $appRoot 'dist'
if (-not $CommitSha) {
    $CommitSha = 'local'
    $resolved = & git -C $appRoot rev-parse HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and $resolved -match '^[0-9a-fA-F]{40}$') { $CommitSha = $resolved.Trim() }
}
if ($CommitSha -ne 'local' -and $CommitSha -notmatch '^[0-9a-fA-F]{40}$') {
    throw 'CommitSha must be a full 40-character hexadecimal Git SHA, or local.'
}

function Invoke-DotNet([string[]] $Arguments, [string] $Failure) {
    Write-Host ('dotnet ' + ($Arguments -join ' '))
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Failure (dotnet exit $LASTEXITCODE)." }
}

New-Item -ItemType Directory -Path $dist -Force | Out-Null
$work = Join-Path $dist ('.build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$oldPackages = [Environment]::GetEnvironmentVariable('NUGET_PACKAGES', 'Process')
$oldHttpCache = [Environment]::GetEnvironmentVariable('NUGET_HTTP_CACHE_PATH', 'Process')
$oldNodeReuse = [Environment]::GetEnvironmentVariable('MSBUILDDISABLENODEREUSE', 'Process')
$oldBuildServer = [Environment]::GetEnvironmentVariable('DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER', 'Process')
try {
    if ($UseNuGetCorePackage) {
        $env:NUGET_PACKAGES = Join-Path $work 'packages'
        $env:NUGET_HTTP_CACHE_PATH = Join-Path $work 'http-cache'
        $env:MSBUILDDISABLENODEREUSE = '1'
        $env:DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER = '1'
        New-Item -ItemType Directory -Path $env:NUGET_PACKAGES, $env:NUGET_HTTP_CACHE_PATH -Force | Out-Null
    }

    $props = @("-p:Version=$Version", "-p:SourceRevisionId=$CommitSha")
    if ($UseNuGetCorePackage) { $props += '-p:UseSharedCompilation=false' }
    if ($versionInfo.RequiresAssemblyVersionOverride) {
        $props += @('-p:AssemblyVersion=0.0.0.0', '-p:FileVersion=0.0.0.0')
    }
    $sourceArgs = if ($RestoreSource) { @('--source', $RestoreSource) } else { @() }
    $restoreArgs = @('restore', $solution, '--nologo') + $sourceArgs + $props
    if ($UseNuGetCorePackage) { $restoreArgs += @('--force', '--no-http-cache') }
    Invoke-DotNet $restoreArgs 'Solution restore failed'
    Invoke-DotNet (@('build', $solution, '-c', $Configuration, '--no-restore', '--nologo') + $props) 'Solution build failed'

    if (-not $SkipTests) {
        $testDirectory = if ($TestResultsDirectory) {
            [IO.Path]::GetFullPath($TestResultsDirectory)
        } else {
            Join-Path $dist 'test-results'
        }
        New-Item -ItemType Directory -Path $testDirectory -Force | Out-Null
        Invoke-DotNet (@('test', $solution, '-c', $Configuration, '--no-build', '--no-restore', '--nologo',
                '--results-directory', $testDirectory, '--logger', 'trx') + $props) 'Tests failed'
    }

    $packageProps = @()
    $manifestFeed = $null
    if ($UseNuGetCorePackage) {
        if (-not $CorePackageFeed) {
            $CorePackageFeed = Join-Path $work 'local-feed'
            New-Item -ItemType Directory -Path $CorePackageFeed | Out-Null
            $coreProps = @("-p:Version=$CorePackageVersion", "-p:SourceRevisionId=$CommitSha")
            if ($coreVersionInfo.RequiresAssemblyVersionOverride) {
                $coreProps += @('-p:AssemblyVersion=0.0.0.0', '-p:FileVersion=0.0.0.0')
            }
            Invoke-DotNet (@('pack', $core, '-c', $Configuration, '--no-restore', '-o', $CorePackageFeed, '--nologo') + $coreProps) 'Core pack failed'
            $manifestFeed = 'isolated local build'
        }
        else { $manifestFeed = $CorePackageFeed }
        $packageProps = @('-p:UseNuGetCorePackage=true', "-p:CorePackageVersion=$CorePackageVersion")
        # Dependencies were already restored into this fresh cache; resolve Core only from its selected feed.
        $packageSources = @('--source', $CorePackageFeed)
        Invoke-DotNet (@('restore', $web, '--force', '--no-http-cache', '--nologo') + $packageSources + $props + $packageProps) 'Package-mode restore failed'
        $metadataPath = Join-Path $env:NUGET_PACKAGES "contoso.eshop.core\$($CorePackageVersion.ToLowerInvariant())\.nupkg.metadata"
        if (-not (Test-Path -LiteralPath $metadataPath -PathType Leaf)) {
            throw 'The isolated package cache does not contain the requested Core package.'
        }
        $metadata = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json
        $actualSource = Resolve-PackageSource ([string]$metadata.source)
        $expectedSource = Resolve-PackageSource $CorePackageFeed
        if ($actualSource -ine $expectedSource) {
            throw 'Core was not restored from the requested package feed.'
        }
        Invoke-DotNet (@('build', $web, '-c', $Configuration, '--no-restore', '--nologo') + $props + $packageProps) 'Package-mode build failed'
    }

    $publish = Join-Path $work 'publish'
    Invoke-DotNet (@('publish', $web, '-c', $Configuration, '--no-build', '--no-restore', '--nologo',
            '-o', $publish, '-p:UseAppHost=false') + $props + $packageProps) 'Publish failed'
    if (-not (Test-Path -LiteralPath (Join-Path $publish 'Contoso.eShop.Web.dll') -PathType Leaf)) {
        throw 'Publish did not produce Contoso.eShop.Web.dll.'
    }
    $pendingZip = Join-Path $work 'package.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($publish, $pendingZip, [IO.Compression.CompressionLevel]::Optimal, $false)
    $zip = Join-Path $dist "contoso-eshop-$Version.zip"
    $manifest = [ordered]@{
        version = $Version
        commitSha = $CommitSha
        timestamp = [DateTimeOffset]::UtcNow.ToString('o')
        coreSource = if ($UseNuGetCorePackage) { 'NuGet package' } else { 'project reference' }
    }
    if ($UseNuGetCorePackage) {
        $manifest.corePackageVersion = $CorePackageVersion
        $manifest.corePackageFeed = $manifestFeed
    }
    $pendingManifest = Join-Path $work 'package-manifest.json'
    [IO.File]::WriteAllText($pendingManifest, ($manifest | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($pendingZip, $zip, $true)
    [IO.File]::Move($pendingManifest, (Join-Path $dist 'package-manifest.json'), $true)
    Write-Host "Package: $zip; version=$Version; commit=$CommitSha; core=$($manifest.coreSource)"
}
finally {
    [Environment]::SetEnvironmentVariable('NUGET_PACKAGES', $oldPackages, 'Process')
    [Environment]::SetEnvironmentVariable('NUGET_HTTP_CACHE_PATH', $oldHttpCache, 'Process')
    [Environment]::SetEnvironmentVariable('MSBUILDDISABLENODEREUSE', $oldNodeReuse, 'Process')
    [Environment]::SetEnvironmentVariable('DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER', $oldBuildServer, 'Process')
    for ($attempt = 1; $attempt -le 5 -and (Test-Path -LiteralPath $work); $attempt++) {
        try { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction Stop }
        catch {
            if ($attempt -eq 5) { Write-Warning "Could not remove owned build workspace '$work': $($_.Exception.Message)" }
            else { Start-Sleep -Seconds 1 }
        }
    }
}
