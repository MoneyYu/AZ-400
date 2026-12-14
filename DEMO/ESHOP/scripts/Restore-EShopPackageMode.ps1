#Requires -Version 7.0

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

function Invoke-DotNet([string[]] $Arguments, [string] $Failure) {
    Write-Host ('dotnet ' + ($Arguments -join ' '))
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Failure (dotnet exit $LASTEXITCODE)." }
}

function Restore-EShopPackageMode {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string] $Project,
        [Parameter(Mandatory)][string] $CorePackageVersion,
        [Parameter(Mandatory)][string] $CorePackageFeed,
        [string] $DependencySource,
        [Parameter(Mandatory)][string] $WorkDirectory,
        [string[]] $Properties = @()
    )

    $feed = Resolve-PackageSource $CorePackageFeed
    if ($DependencySource) { $DependencySource = Resolve-PackageSource $DependencySource }
    if ([string]::IsNullOrWhiteSpace($env:NUGET_PACKAGES)) {
        throw 'Package-mode restore requires a fresh isolated NUGET_PACKAGES directory.'
    }
    New-Item -ItemType Directory -Path $env:NUGET_PACKAGES -Force | Out-Null
    if (@(Get-ChildItem -LiteralPath $env:NUGET_PACKAGES -Force).Count -ne 0) {
        throw 'Package-mode restore requires an empty NUGET_PACKAGES directory.'
    }

    $seedDirectory = Join-Path $WorkDirectory ('core-download-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $seedDirectory -Force | Out-Null
    $seedProject = Join-Path $seedDirectory 'DownloadCore.csproj'
    $version = [Security.SecurityElement]::Escape($CorePackageVersion)
    $projectXml = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><NuGetAudit>false</NuGetAudit></PropertyGroup>
  <ItemGroup><PackageDownload Include="Contoso.eShop.Core" Version="[$version]" /></ItemGroup>
</Project>
"@
    [IO.File]::WriteAllText($seedProject, $projectXml, [Text.UTF8Encoding]::new($false))
    Invoke-DotNet @('restore', $seedProject, '--source', $feed, '--force', '--no-http-cache', '--nologo') 'Selected Core package download failed'

    $metadataPath = Join-Path $env:NUGET_PACKAGES "contoso.eshop.core\$($CorePackageVersion.ToLowerInvariant())\.nupkg.metadata"
    function Assert-CoreOrigin {
        if (-not (Test-Path -LiteralPath $metadataPath -PathType Leaf)) {
            throw 'The isolated package cache does not contain the requested Core package.'
        }
        $metadata = Get-Content -LiteralPath $metadataPath -Raw | ConvertFrom-Json
        if ((Resolve-PackageSource ([string]$metadata.source)) -ine $feed) {
            throw 'Core was not restored from the requested package feed.'
        }
    }
    Assert-CoreOrigin

    $dependencyArgs = if ($DependencySource) { @('--source', $DependencySource) } else { @() }
    Invoke-DotNet (@('restore', $Project, '--force', '--no-http-cache', '--nologo') + $dependencyArgs + $Properties) 'Package-mode restore failed'
    Assert-CoreOrigin
}
