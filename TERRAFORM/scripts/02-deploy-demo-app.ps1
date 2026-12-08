[CmdletBinding()]
param(
  [string] $ResourceGroupName = $env:AZ400_RESOURCE_GROUP,
  [string] $AppName = $env:AZ400_APP_NAME,
  [string] $DemoAppPath = $env:AZ400_DEMO_APP_PATH,
  [string] $ProductionUrl = $env:AZ400_PRODUCTION_URL,
  [string] $StagingUrl = $env:AZ400_STAGING_URL,
  [string] $CanaryUrl = $env:AZ400_CANARY_URL,
  [string] $BaselineGitRef = $env:AZ400_BASELINE_GIT_REF,
  [string] $CandidateGitRef = $env:AZ400_CANDIDATE_GIT_REF,
  [ValidateRange(1, 120)]
  [int] $RetryCount = 60,
  [ValidateRange(1, 60)]
  [int] $RetrySeconds = 10
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
  $PSNativeCommandUseErrorActionPreference = $false
}

function Invoke-Az {
  [CmdletBinding()]
  param(
    [Parameter(Mandatory)]
    [string[]] $CommandArguments
  )

  $cliArguments = @($CommandArguments)
  if ($cliArguments -notcontains "--only-show-errors") {
    $cliArguments += "--only-show-errors"
  }

  $commandOutput = & az @cliArguments
  if ($LASTEXITCODE -ne 0) {
    throw "Azure CLI exited with code $LASTEXITCODE while preparing the OrderOps deployment."
  }

  return $commandOutput
}

function Get-FirstLine {
  param([AllowNull()][object[]] $Values)

  if ($null -eq $Values) {
    return $null
  }

  return @($Values) |
    ForEach-Object { "$_".Trim() } |
    Where-Object { $_ -ne "" } |
    Select-Object -First 1
}

function Add-SupportedArgument {
  param(
    [Parameter(Mandatory)]
    [hashtable] $InvocationArguments,
    [Parameter(Mandatory)]
    [System.Collections.IDictionary] $AvailableParameters,
    [Parameter(Mandatory)]
    [string[]] $Names,
    [AllowNull()]
    [object] $Value,
    [switch] $Required
  )

  foreach ($name in $Names) {
    if ($AvailableParameters.ContainsKey($name)) {
      $InvocationArguments[$name] = $Value
      return $true
    }
  }

  if ($Required) {
    throw "The helper script does not expose any supported parameter from: $($Names -join ', ')."
  }

  return $false
}

function Get-ZipInventory {
  param([Parameter(Mandatory)][string] $Root)

  $inventory = @{}
  Get-ChildItem -LiteralPath $Root -File -Filter "*.zip" -Recurse -ErrorAction SilentlyContinue |
    ForEach-Object {
      $inventory[$_.FullName] = $_.LastWriteTimeUtc.Ticks
    }

  return $inventory
}

function Resolve-BuiltPackage {
  param(
    [Parameter(Mandatory)]
    [AllowEmptyCollection()]
    [object[]] $BuildOutput,
    [Parameter(Mandatory)]
    [string] $ExpectedPath,
    [Parameter(Mandatory)]
    [hashtable] $BeforeInventory,
    [Parameter(Mandatory)]
    [string] $DemoRoot,
    [Parameter(Mandatory)]
    [string] $Version
  )

  if (Test-Path -LiteralPath $ExpectedPath -PathType Leaf) {
    return (Resolve-Path -LiteralPath $ExpectedPath).Path
  }

  foreach ($outputItem in $BuildOutput) {
    $candidate = $null
    if ($outputItem -is [System.IO.FileInfo]) {
      $candidate = $outputItem.FullName
    }
    elseif ($outputItem -is [string] -and (Test-Path -LiteralPath $outputItem -PathType Leaf)) {
      $candidate = $outputItem
    }
    elseif ($null -ne $outputItem) {
      foreach ($propertyName in @("ZipPath", "PackagePath", "OutputPath", "Path")) {
        $property = $outputItem.PSObject.Properties[$propertyName]
        if ($null -ne $property -and (Test-Path -LiteralPath "$($property.Value)" -PathType Leaf)) {
          $candidate = "$($property.Value)"
          break
        }
      }
    }

    if ($null -ne $candidate -and $candidate.EndsWith(".zip", [System.StringComparison]::OrdinalIgnoreCase)) {
      return (Resolve-Path -LiteralPath $candidate).Path
    }
  }

  $changedPackages = @(
    Get-ChildItem -LiteralPath $DemoRoot -File -Filter "*.zip" -Recurse -ErrorAction SilentlyContinue |
      Where-Object {
        -not $BeforeInventory.ContainsKey($_.FullName) -or
        $BeforeInventory[$_.FullName] -ne $_.LastWriteTimeUtc.Ticks
      } |
      Sort-Object @{
        Expression = {
          if ($_.Name -like "*$($Version.TrimStart('v'))*" -or $_.FullName -like "*$Version*") {
            0
          }
          else {
            1
          }
        }
      },
      @{ Expression = "LastWriteTimeUtc"; Descending = $true }
  )

  if ($changedPackages.Count -gt 0) {
    return $changedPackages[0].FullName
  }

  throw "Build-DeployPackage.ps1 did not produce a ZIP package for $Version."
}

function Resolve-CheckoutDemoRoot {
  param([Parameter(Mandatory)][string] $CheckoutRoot)

  $courseLayout = Join-Path $CheckoutRoot "DEMO\APP"
  if (Test-Path -LiteralPath (Join-Path $courseLayout "Northwind.OrderOps.sln") -PathType Leaf) {
    return (Resolve-Path -LiteralPath $courseLayout).Path
  }
  if (Test-Path -LiteralPath (Join-Path $CheckoutRoot "Northwind.OrderOps.sln") -PathType Leaf) {
    return (Resolve-Path -LiteralPath $CheckoutRoot).Path
  }
  throw "The Git ref does not contain a Northwind.OrderOps.sln at repo root or under DEMO\APP."
}

function Build-DemoPackageFromGitRef {
  param(
    [Parameter(Mandatory)][string] $GitRef,
    [Parameter(Mandatory)][string] $DemoRoot,
    [Parameter(Mandatory)][string] $ArtifactDirectory,
    [Parameter(Mandatory)][string] $Version
  )

  $repositoryRoot = (& git -C $DemoRoot rev-parse --show-toplevel 2>$null)
  if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repositoryRoot)) {
    throw "Building two revisions requires DEMO\APP to be inside a Git worktree."
  }
  $repositoryRoot = $repositoryRoot.Trim()
  $sourceSha = (& git -C $repositoryRoot rev-parse --verify "$GitRef^{commit}" 2>$null)
  if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($sourceSha)) {
    throw "Git ref '$GitRef' does not resolve to a commit."
  }
  $sourceSha = $sourceSha.Trim()
  $checkout = Join-Path ([System.IO.Path]::GetTempPath()) ("az400-orderops-" + [Guid]::NewGuid().ToString("N"))
  $buildCommand = $null

  & git -C $repositoryRoot worktree add --quiet --detach $checkout $sourceSha
  if ($LASTEXITCODE -ne 0) { throw "Could not create a temporary worktree for '$GitRef'." }
  try {
    $checkoutDemoRoot = Resolve-CheckoutDemoRoot -CheckoutRoot $checkout
    $buildPath = Join-Path $checkoutDemoRoot "scripts\Build-DeployPackage.ps1"
    if (-not (Test-Path -LiteralPath $buildPath -PathType Leaf)) {
      throw "Git ref '$GitRef' does not contain scripts\Build-DeployPackage.ps1."
    }
    $buildCommand = Get-Command -Name $buildPath -CommandType ExternalScript -ErrorAction Stop
    $checkoutArtifactDirectory = Join-Path $checkoutDemoRoot "dist"
    $package = Build-DemoPackage `
      -BuildCommand $buildCommand `
      -DemoRoot $checkoutDemoRoot `
      -ArtifactDirectory $checkoutArtifactDirectory `
      -Version $Version `
      -GitSha $sourceSha
    $target = Join-Path $ArtifactDirectory "northwind-orderops-$Version-$($sourceSha.Substring(0, 12)).zip"
    Copy-Item -LiteralPath $package -Destination $target -Force
    return @{
      PackagePath = (Resolve-Path -LiteralPath $target).Path
      GitSha      = $sourceSha
    }
  }
  finally {
    & git -C $repositoryRoot worktree remove --force $checkout 2>$null
    if ($LASTEXITCODE -ne 0 -and (Test-Path -LiteralPath $checkout)) {
      Write-Warning "Temporary worktree cleanup did not complete for '$checkout'. The source repository was not modified."
    }
  }
}

function Build-DemoPackage {
  param(
    [Parameter(Mandatory)]
    [System.Management.Automation.CommandInfo] $BuildCommand,
    [Parameter(Mandatory)]
    [string] $DemoRoot,
    [Parameter(Mandatory)]
    [string] $ArtifactDirectory,
    [Parameter(Mandatory)]
    [string] $Version,
    [Parameter(Mandatory)]
    [string] $GitSha
  )

  $expectedPath = Join-Path $ArtifactDirectory "northwind-orderops-$Version.zip"
  $before = Get-ZipInventory -Root $DemoRoot
  $arguments = @{}

  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $BuildCommand.Parameters `
      -Names @("Version", "PackageVersion", "AppVersion") -Value $Version -Required)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $BuildCommand.Parameters `
      -Names @("GitSha", "Revision", "CommitSha") -Value $GitSha)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $BuildCommand.Parameters `
      -Names @("OutputPath", "PackagePath", "ZipPath", "OutputFile") -Value $expectedPath)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $BuildCommand.Parameters `
      -Names @("ProjectPath", "AppPath") -Value $DemoRoot)
  if (-not [string]::IsNullOrWhiteSpace($env:AZ400_NUGET_SOURCE)) {
    [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $BuildCommand.Parameters `
        -Names @("RestoreSource") -Value $env:AZ400_NUGET_SOURCE -Required)
  }

  $buildOutput = @()
  Push-Location $DemoRoot
  try {
    $buildOutput = @(& $BuildCommand.Path @arguments)
  }
  finally {
    Pop-Location
  }

  return Resolve-BuiltPackage `
    -BuildOutput $buildOutput `
    -ExpectedPath $expectedPath `
    -BeforeInventory $before `
    -DemoRoot $DemoRoot `
    -Version $Version
}

function Deploy-DemoPackage {
  param(
    [Parameter(Mandatory)]
    [System.Management.Automation.CommandInfo] $DeployCommand,
    [Parameter(Mandatory)]
    [string] $ResourceGroup,
    [Parameter(Mandatory)]
    [string] $WebAppName,
    [Parameter(Mandatory)]
    [string] $Slot,
    [Parameter(Mandatory)]
    [string] $PackagePath,
    [Parameter(Mandatory)]
    [string] $Version,
    [Parameter(Mandatory)]
    [string] $GitSha
  )

  $arguments = @{}
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $DeployCommand.Parameters `
      -Names @("ResourceGroupName", "ResourceGroup") -Value $ResourceGroup -Required)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $DeployCommand.Parameters `
      -Names @("WebAppName", "AppName", "Name") -Value $WebAppName -Required)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $DeployCommand.Parameters `
      -Names @("SlotName", "Slot") -Value $Slot -Required)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $DeployCommand.Parameters `
      -Names @("PackagePath", "ZipPath", "ArtifactPath", "Package") -Value $PackagePath -Required)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $DeployCommand.Parameters `
      -Names @("ExpectedVersion", "Version", "PackageVersion", "AppVersion") -Value $Version)
  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $DeployCommand.Parameters `
      -Names @("ExpectedSha", "GitSha", "CommitSha") -Value $GitSha)

  & $DeployCommand.Path @arguments
  if ((Test-Path Variable:LASTEXITCODE) -and $LASTEXITCODE -ne 0) {
    throw "Deploy-WebAppSlot.ps1 failed for '$Slot' with exit code $LASTEXITCODE."
  }
}

function ConvertTo-BaseUrl {
  param([Parameter(Mandatory)][string] $Url)

  $trimmed = $Url.Trim()
  if (-not $trimmed.StartsWith("http://") -and -not $trimmed.StartsWith("https://")) {
    $trimmed = "https://$trimmed"
  }

  return $trimmed.TrimEnd("/")
}

function Get-AppInfo {
  param(
    [Parameter(Mandatory)]
    [string] $Name,
    [Parameter(Mandatory)]
    [string] $BaseUrl,
    [Parameter(Mandatory)]
    [int] $Attempts,
    [Parameter(Mandatory)]
    [int] $DelaySeconds
  )

  $endpoint = "$(ConvertTo-BaseUrl -Url $BaseUrl)/api/info"
  $lastError = $null
  for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
    try {
      $result = Invoke-RestMethod -Uri $endpoint -Method Get -TimeoutSec 30
      $versionProperty = $result.PSObject.Properties["version"]
      $gitShaProperty = $result.PSObject.Properties["gitSha"]
      if ($null -eq $versionProperty) {
        $versionProperty = $result.PSObject.Properties["appVersion"]
      }
      if ($null -eq $gitShaProperty) {
        $gitShaProperty = $result.PSObject.Properties["revision"]
      }

      if ($null -ne $versionProperty -and
          $null -ne $gitShaProperty -and
          -not [string]::IsNullOrWhiteSpace("$($versionProperty.Value)") -and
          -not [string]::IsNullOrWhiteSpace("$($gitShaProperty.Value)")) {
        return @{
          Name    = $Name
          Url     = $BaseUrl
          Version = "$($versionProperty.Value)"
          GitSha  = "$($gitShaProperty.Value)"
        }
      }

      $lastError = "The response did not include version and gitSha."
    }
    catch {
      $lastError = $_.Exception.Message
    }

    if ($attempt -lt $Attempts) {
      Write-Host "Waiting for $Name $endpoint ($attempt/$Attempts): $lastError"
      Start-Sleep -Seconds $DelaySeconds
    }
  }

  throw "Timed out verifying '$Name' at '$endpoint'. Last error: $lastError"
}

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
  throw "Azure CLI 'az' is required and must be signed in with 'az login'."
}

if (-not $PSBoundParameters.ContainsKey("RetryCount") -and -not [string]::IsNullOrWhiteSpace($env:AZ400_DEPLOY_RETRY_COUNT)) {
  $parsedRetryCount = 0
  if (-not [int]::TryParse($env:AZ400_DEPLOY_RETRY_COUNT, [ref] $parsedRetryCount) -or $parsedRetryCount -lt 1 -or $parsedRetryCount -gt 120) {
    throw "AZ400_DEPLOY_RETRY_COUNT must be an integer from 1 through 120."
  }
  $RetryCount = $parsedRetryCount
}

if (-not $PSBoundParameters.ContainsKey("RetrySeconds") -and -not [string]::IsNullOrWhiteSpace($env:AZ400_DEPLOY_RETRY_SECONDS)) {
  $parsedRetrySeconds = 0
  if (-not [int]::TryParse($env:AZ400_DEPLOY_RETRY_SECONDS, [ref] $parsedRetrySeconds) -or $parsedRetrySeconds -lt 1 -or $parsedRetrySeconds -gt 60) {
    throw "AZ400_DEPLOY_RETRY_SECONDS must be an integer from 1 through 60."
  }
  $RetrySeconds = $parsedRetrySeconds
}

if ([string]::IsNullOrWhiteSpace($ResourceGroupName)) {
  throw "Provide -ResourceGroupName or set AZ400_RESOURCE_GROUP."
}

if ([string]::IsNullOrWhiteSpace($AppName)) {
  $AppName = Get-FirstLine -Values @(
    Invoke-Az @(
      "webapp", "list",
      "--resource-group", $ResourceGroupName,
      "--query", "[].name",
      "--output", "tsv"
    )
  )
}

if ([string]::IsNullOrWhiteSpace($AppName)) {
  throw "Could not determine the OrderOps App Service name."
}

if ([string]::IsNullOrWhiteSpace($DemoAppPath)) {
  $repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
  $courseLayout = Join-Path $repositoryRoot "DEMO\APP"
  $exportedLayout = $repositoryRoot
  $DemoAppPath = if (Test-Path -LiteralPath (Join-Path $courseLayout "Northwind.OrderOps.sln")) {
    $courseLayout
  }
  elseif (Test-Path -LiteralPath (Join-Path $exportedLayout "Northwind.OrderOps.sln")) {
    $exportedLayout
  }
  else {
    throw "Could not locate Northwind.OrderOps.sln in '$courseLayout' or '$exportedLayout'."
  }
}

if (-not (Test-Path -LiteralPath $DemoAppPath -PathType Container)) {
  throw "The Northwind OrderOps app root required by the deployment was not found: $DemoAppPath"
}
$DemoAppPath = (Resolve-Path -LiteralPath $DemoAppPath).Path

$buildScriptPath = Join-Path $DemoAppPath "scripts\Build-DeployPackage.ps1"
$deployScriptPath = Join-Path $DemoAppPath "scripts\Deploy-WebAppSlot.ps1"
if (-not (Test-Path -LiteralPath $buildScriptPath -PathType Leaf)) {
  throw "Required helper '$buildScriptPath' was not found. Build it before running the integration deployment."
}
if (-not (Test-Path -LiteralPath $deployScriptPath -PathType Leaf)) {
  throw "Required helper '$deployScriptPath' was not found. Build it before running the integration deployment."
}

$buildCommand = Get-Command -Name $buildScriptPath -CommandType ExternalScript -ErrorAction Stop
$deployCommand = Get-Command -Name $deployScriptPath -CommandType ExternalScript -ErrorAction Stop
$artifactDirectory = Join-Path $DemoAppPath "artifacts\terraform"
[void] (New-Item -ItemType Directory -Path $artifactDirectory -Force)

$baselineVersion = "1.0.0"
$candidateVersion = "1.1.0"
$hasBaselineRef = -not [string]::IsNullOrWhiteSpace($BaselineGitRef)
$hasCandidateRef = -not [string]::IsNullOrWhiteSpace($CandidateGitRef)
if ($hasBaselineRef -xor $hasCandidateRef) {
  throw "Set both -BaselineGitRef and -CandidateGitRef (or neither) so production and canary always come from an explicit pair."
}

if ($hasBaselineRef) {
  $baselineBuild = Build-DemoPackageFromGitRef -GitRef $BaselineGitRef -DemoRoot $DemoAppPath `
    -ArtifactDirectory $artifactDirectory -Version $baselineVersion
  $candidateBuild = Build-DemoPackageFromGitRef -GitRef $CandidateGitRef -DemoRoot $DemoAppPath `
    -ArtifactDirectory $artifactDirectory -Version $candidateVersion
  $baselinePackage = $baselineBuild.PackagePath
  $candidatePackage = $candidateBuild.PackagePath
  $baselineGitSha = $baselineBuild.GitSha
  $candidateGitSha = $candidateBuild.GitSha
  if ($baselineGitSha -eq $candidateGitSha) {
    throw "BaselineGitRef and CandidateGitRef resolve to the same commit '$baselineGitSha'. Supply two real classroom revisions."
  }
}
else {
  $repositoryGitSha = Get-FirstLine -Values @(
    git -C $DemoAppPath rev-parse HEAD 2>$null
  )
  if ([string]::IsNullOrWhiteSpace($repositoryGitSha)) {
    $repositoryGitSha = "workspace"
  }
  $baselineGitSha = $repositoryGitSha
  $candidateGitSha = $repositoryGitSha
  $baselinePackage = Build-DemoPackage `
    -BuildCommand $buildCommand `
    -DemoRoot $DemoAppPath `
    -ArtifactDirectory $artifactDirectory `
    -Version $baselineVersion `
    -GitSha $repositoryGitSha
  $candidatePackage = Build-DemoPackage `
    -BuildCommand $buildCommand `
    -DemoRoot $DemoAppPath `
    -ArtifactDirectory $artifactDirectory `
    -Version $candidateVersion `
    -GitSha $repositoryGitSha
  Write-Warning "Backup fallback built both versions from the current revision. For a full Blue-Green/Canary class, set AZ400_BASELINE_GIT_REF and AZ400_CANDIDATE_GIT_REF to two real commits."
}

Write-Host "Deploying v$baselineVersion to production from '$baselinePackage'."
Deploy-DemoPackage -DeployCommand $deployCommand -ResourceGroup $ResourceGroupName -WebAppName $AppName `
  -Slot "production" -PackagePath $baselinePackage -Version $baselineVersion `
  -GitSha $baselineGitSha
Write-Host "Deploying v$candidateVersion to staging from '$candidatePackage'."
Deploy-DemoPackage -DeployCommand $deployCommand -ResourceGroup $ResourceGroupName -WebAppName $AppName `
  -Slot "staging" -PackagePath $candidatePackage -Version $candidateVersion `
  -GitSha $candidateGitSha
Write-Host "Deploying v$candidateVersion to canary from '$candidatePackage'."
Deploy-DemoPackage -DeployCommand $deployCommand -ResourceGroup $ResourceGroupName -WebAppName $AppName `
  -Slot "canary" -PackagePath $candidatePackage -Version $candidateVersion `
  -GitSha $candidateGitSha

if ([string]::IsNullOrWhiteSpace($ProductionUrl)) {
  $ProductionUrl = Get-FirstLine -Values @(
    Invoke-Az @(
      "webapp", "show",
      "--resource-group", $ResourceGroupName,
      "--name", $AppName,
      "--query", "defaultHostName",
      "--output", "tsv"
    )
  )
}
if ([string]::IsNullOrWhiteSpace($StagingUrl)) {
  $StagingUrl = Get-FirstLine -Values @(
    Invoke-Az @(
      "webapp", "show",
      "--resource-group", $ResourceGroupName,
      "--name", $AppName,
      "--slot", "staging",
      "--query", "defaultHostName",
      "--output", "tsv"
    )
  )
}
if ([string]::IsNullOrWhiteSpace($CanaryUrl)) {
  $CanaryUrl = Get-FirstLine -Values @(
    Invoke-Az @(
      "webapp", "show",
      "--resource-group", $ResourceGroupName,
      "--name", $AppName,
      "--slot", "canary",
      "--query", "defaultHostName",
      "--output", "tsv"
    )
  )
}

$productionInfo = Get-AppInfo -Name "production" -BaseUrl $ProductionUrl -Attempts $RetryCount -DelaySeconds $RetrySeconds
$stagingInfo = Get-AppInfo -Name "staging" -BaseUrl $StagingUrl -Attempts $RetryCount -DelaySeconds $RetrySeconds
$canaryInfo = Get-AppInfo -Name "canary" -BaseUrl $CanaryUrl -Attempts $RetryCount -DelaySeconds $RetrySeconds

$productionVersion = ($productionInfo.Version -replace "\+.*$", "").TrimStart("v")
if ($productionVersion -ne "1.0.0") {
  throw "Production reported '$($productionInfo.Version)' instead of v1.0.0."
}
foreach ($candidateInfo in @($stagingInfo, $canaryInfo)) {
  $candidateVersion = ($candidateInfo.Version -replace "\+.*$", "").TrimStart("v")
  if ($candidateVersion -ne "1.1.0") {
    throw "$($candidateInfo.Name) reported '$($candidateInfo.Version)' instead of v1.1.0."
  }
  if ($hasBaselineRef -and $candidateInfo.GitSha -eq $productionInfo.GitSha) {
    throw "$($candidateInfo.Name) and production reported the same gitSha '$($productionInfo.GitSha)'."
  }
}

if ($stagingInfo.GitSha -ne $canaryInfo.GitSha) {
  throw "staging and canary were deployed from the same candidate package but reported different gitSha values."
}

Write-Host "Verified slot package identities:"
@($productionInfo, $stagingInfo, $canaryInfo) |
  ForEach-Object { Write-Host ("  {0}: version={1}, gitSha={2}" -f $_.Name, $_.Version, $_.GitSha) }
