[CmdletBinding()]
param(
  [string] $ResourceGroupName = $env:AZ400_RESOURCE_GROUP,
  [string] $AppName = $env:AZ400_APP_NAME,
  [string] $DemoAppPath = $env:AZ400_DEMO_APP_PATH,
  [string] $ProductionUrl = $env:AZ400_PRODUCTION_URL,
  [string] $StagingUrl = $env:AZ400_STAGING_URL,
  [string] $CanaryUrl = $env:AZ400_CANARY_URL,
  [ValidateRange(1, 20)]
  [int] $Rounds = 3,
  [ValidateRange(1, 60)]
  [int] $HealthRetryCount = 30,
  [ValidateRange(1, 60)]
  [int] $HealthRetrySeconds = 10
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
    throw "Azure CLI exited with code $LASTEXITCODE while discovering OrderOps endpoints."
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

function ConvertTo-BaseUrl {
  param([Parameter(Mandatory)][string] $Url)

  $trimmed = $Url.Trim()
  if (-not $trimmed.StartsWith("http://") -and -not $trimmed.StartsWith("https://")) {
    $trimmed = "https://$trimmed"
  }

  return $trimmed.TrimEnd("/")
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
    throw "Generate-DemoData.ps1 does not expose any supported parameter from: $($Names -join ', ')."
  }

  return $false
}

function Test-SlotHealth {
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

  $healthUrl = "$(ConvertTo-BaseUrl -Url $BaseUrl)/health/ready"
  $lastError = $null
  for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
    try {
      $response = Invoke-WebRequest -Uri $healthUrl -Method Get -TimeoutSec 30
      if ($response.StatusCode -eq 200) {
        Write-Host "$Name is healthy: HTTP 200 from $healthUrl"
        return
      }

      $lastError = "HTTP $($response.StatusCode)"
    }
    catch {
      $lastError = $_.Exception.Message
    }

    if ($attempt -lt $Attempts) {
      Write-Host "Waiting for $Name health ($attempt/$Attempts): $lastError"
      Start-Sleep -Seconds $DelaySeconds
    }
  }

  throw "Timed out waiting for '$Name' at '$healthUrl'. Last error: $lastError"
}

function Invoke-TelemetryGenerator {
  param(
    [Parameter(Mandatory)]
    [System.Management.Automation.CommandInfo] $GeneratorCommand,
    [Parameter(Mandatory)]
    [string] $Name,
    [Parameter(Mandatory)]
    [string] $BaseUrl,
    [Parameter(Mandatory)]
    [int] $BoundedRounds
  )

  $arguments = @{
    BaseUrl = ConvertTo-BaseUrl -Url $BaseUrl
  }

  if (-not $GeneratorCommand.Parameters.ContainsKey("BaseUrl")) {
    throw "Generate-DemoData.ps1 is missing the required -BaseUrl parameter."
  }

  [void] (Add-SupportedArgument -InvocationArguments $arguments -AvailableParameters $GeneratorCommand.Parameters `
      -Names @("Rounds", "RoundCount", "Iterations", "Count") -Value $BoundedRounds -Required)

  Write-Host "Generating $BoundedRounds bounded telemetry round(s) against $Name."
  & $GeneratorCommand.Path @arguments
  if ((Test-Path Variable:LASTEXITCODE) -and $LASTEXITCODE -ne 0) {
    throw "Generate-DemoData.ps1 failed for '$Name' with exit code $LASTEXITCODE."
  }
}

if (-not $PSBoundParameters.ContainsKey("Rounds") -and -not [string]::IsNullOrWhiteSpace($env:AZ400_WARM_ROUNDS)) {
  $parsedRounds = 0
  if (-not [int]::TryParse($env:AZ400_WARM_ROUNDS, [ref] $parsedRounds) -or $parsedRounds -lt 1 -or $parsedRounds -gt 20) {
    throw "AZ400_WARM_ROUNDS must be an integer from 1 through 20."
  }
  $Rounds = $parsedRounds
}

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
  throw "Azure CLI 'az' is required and must be signed in with 'az login'."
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
  throw "The Northwind OrderOps app root required for telemetry warming was not found: $DemoAppPath"
}
$DemoAppPath = (Resolve-Path -LiteralPath $DemoAppPath).Path

$generatorPath = Join-Path $DemoAppPath "scripts\Generate-DemoData.ps1"
if (-not (Test-Path -LiteralPath $generatorPath -PathType Leaf)) {
  throw "Required helper '$generatorPath' was not found. Build the Northwind OrderOps demo scripts before warming telemetry."
}
$generatorCommand = Get-Command -Name $generatorPath -CommandType ExternalScript -ErrorAction Stop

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

$slotEndpoints = @(
  @{ Name = "production"; Url = ConvertTo-BaseUrl -Url $ProductionUrl },
  @{ Name = "staging"; Url = ConvertTo-BaseUrl -Url $StagingUrl },
  @{ Name = "canary"; Url = ConvertTo-BaseUrl -Url $CanaryUrl }
)

foreach ($slot in $slotEndpoints) {
  Test-SlotHealth -Name $slot.Name -BaseUrl $slot.Url `
    -Attempts $HealthRetryCount -DelaySeconds $HealthRetrySeconds
}

Push-Location $DemoAppPath
try {
  foreach ($slot in $slotEndpoints) {
    Invoke-TelemetryGenerator `
      -GeneratorCommand $generatorCommand `
      -Name $slot.Name `
      -BaseUrl $slot.Url `
      -BoundedRounds $Rounds
  }
}
finally {
  Pop-Location
}

Write-Host "Warmed production, staging, and canary with $Rounds bounded telemetry round(s) each."
