[CmdletBinding()]
param(
  [string] $ResourceGroupName = $env:AZ400_RESOURCE_GROUP,
  [string] $AppName = $env:AZ400_APP_NAME,
  [string] $DemoAppPath = $env:AZ400_DEMO_APP_PATH
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
  $PSNativeCommandUseErrorActionPreference = $false
}

$script:AzureCliPython = $null
if ($IsWindows) {
  $azCommand = Get-Command az -ErrorAction SilentlyContinue
  if ($null -ne $azCommand -and "$($azCommand.Source)".EndsWith(".cmd", [StringComparison]::OrdinalIgnoreCase)) {
    $candidate = Join-Path (Split-Path -Parent $azCommand.Source) "..\python.exe"
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
      $script:AzureCliPython = (Resolve-Path -LiteralPath $candidate).Path
    }
  }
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

  $commandOutput = if ($null -ne $script:AzureCliPython) {
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $script:AzureCliPython
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @("-IBm", "azure.cli") + $cliArguments) {
      [void] $startInfo.ArgumentList.Add("$argument")
    }

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    if (-not $process.Start()) {
      throw "Could not start the Azure CLI Python interpreter."
    }
    $standardOutputTask = $process.StandardOutput.ReadToEndAsync()
    $standardErrorTask = $process.StandardError.ReadToEndAsync()
    $process.WaitForExit()
    $standardOutput = $standardOutputTask.GetAwaiter().GetResult()
    $standardError = $standardErrorTask.GetAwaiter().GetResult()
    $script:LastAzureCliExitCode = $process.ExitCode
    $script:LastAzureCliStandardError = $standardError.Trim()
    if ([string]::IsNullOrWhiteSpace($standardOutput)) {
      @()
    }
    else {
      $standardOutput.TrimEnd("`r", "`n") -split "\r?\n"
    }
  }
  else {
    & az @cliArguments
  }
  $exitCode = if ($null -ne $script:AzureCliPython) {
    $script:LastAzureCliExitCode
  }
  else {
    $LASTEXITCODE
  }
  if ($exitCode -ne 0) {
    $detail = if ($null -ne $script:AzureCliPython -and
        -not [string]::IsNullOrWhiteSpace($script:LastAzureCliStandardError)) {
      " $($script:LastAzureCliStandardError)"
    }
    else {
      ""
    }
    throw "Azure CLI exited with code $exitCode while seeding the data plane.$detail"
  }

  return $commandOutput
}

function Invoke-WithRetry {
  [CmdletBinding()]
  param(
    [Parameter(Mandatory)]
    [scriptblock] $Operation,
    [int] $Attempts = 30,
    [int] $DelaySeconds = 10
  )

  for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
    try {
      return & $Operation
    }
    catch {
      if ($attempt -eq $Attempts) {
        throw
      }

      Write-Host "Retry $attempt/$Attempts after a transient Azure data-plane failure: $($_.Exception.Message)"
      Start-Sleep -Seconds $DelaySeconds
    }
  }
}

function Get-FirstLine {
  param(
    [AllowNull()]
    [object[]] $Values
  )

  if ($null -eq $Values) {
    return $null
  }

  return @($Values) |
    ForEach-Object { "$_".Trim() } |
    Where-Object { $_ -ne "" } |
    Select-Object -First 1
}

function Resolve-DiscoveredName {
  param(
    [AllowNull()]
    [AllowEmptyString()]
    [string] $ConfiguredName,
    [Parameter(Mandatory)]
    [string] $EnvironmentName,
    [Parameter(Mandatory)]
    [scriptblock] $Discovery
  )

  $resolved = if ([string]::IsNullOrWhiteSpace($ConfiguredName)) {
    [Environment]::GetEnvironmentVariable($EnvironmentName)
  }
  else {
    $ConfiguredName
  }

  if ([string]::IsNullOrWhiteSpace($resolved)) {
    $resolved = & $Discovery
  }

  $resolved = "$resolved".Trim()
  if ([string]::IsNullOrWhiteSpace($resolved)) {
    throw "Could not resolve $EnvironmentName. Pass it through the environment or run against the OrderOps resource group."
  }

  return $resolved
}

function Get-SeedCollection {
  param(
    [Parameter(Mandatory)]
    [string] $Path,
    [Parameter(Mandatory)]
    [string[]] $CollectionNames
  )

  $jsonRoot = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json -Depth 100
  if ($jsonRoot -is [System.Array]) {
    return @($jsonRoot)
  }

  foreach ($collectionName in $CollectionNames) {
    $property = $jsonRoot.PSObject.Properties |
      Where-Object { $_.Name -ieq $collectionName } |
      Select-Object -First 1
    if ($null -ne $property) {
      return @($property.Value)
    }
  }

  $arrayProperties = @($jsonRoot.PSObject.Properties | Where-Object { $_.Value -is [System.Array] })
  if ($arrayProperties.Count -eq 1) {
    return @($arrayProperties[0].Value)
  }

  throw "The seed file '$Path' does not contain a top-level $($CollectionNames -join ' or ') collection."
}

function Get-Property {
  param(
    [Parameter(Mandatory)]
    [pscustomobject] $InputObject,
    [Parameter(Mandatory)]
    [string[]] $Names
  )

  foreach ($name in $Names) {
    $property = $InputObject.PSObject.Properties |
      Where-Object { $_.Name -ieq $name } |
      Select-Object -First 1
    if ($null -ne $property) {
      return $property
    }
  }

  return $null
}

function ConvertTo-TableKey {
  param(
    [Parameter(Mandatory)]
    [string] $Value
  )

  $normalized = $Value -replace "[\x00-\x1F\x7F/\\#?]", "-"
  if ($normalized.Length -gt 1024) {
    throw "A table key longer than 1024 characters was produced from '$Value'."
  }

  return $normalized
}

function Get-RowKey {
  param(
    [Parameter(Mandatory)]
    [pscustomobject] $Row,
    [Parameter(Mandatory)]
    [string[]] $CandidateNames
  )

  $property = Get-Property -InputObject $Row -Names $CandidateNames
  if ($null -ne $property -and -not [string]::IsNullOrWhiteSpace("$($property.Value)")) {
    return ConvertTo-TableKey -Value "$($property.Value)"
  }

  $canonicalJson = $Row | ConvertTo-Json -Depth 100 -Compress
  $hash = [System.Security.Cryptography.SHA256]::HashData(
    [System.Text.Encoding]::UTF8.GetBytes($canonicalJson)
  )
  return [Convert]::ToHexString($hash).Substring(0, 24).ToLowerInvariant()
}

function Get-PartitionKey {
  param(
    [Parameter(Mandatory)]
    [pscustomobject] $Row,
    [Parameter(Mandatory)]
    [string] $Fallback,
    [Parameter(Mandatory)]
    [AllowEmptyCollection()]
    [string[]] $CandidateNames
  )

  $property = Get-Property -InputObject $Row -Names (@("PartitionKey") + $CandidateNames)
  if ($null -ne $property -and -not [string]::IsNullOrWhiteSpace("$($property.Value)")) {
    return ConvertTo-TableKey -Value "$($property.Value)"
  }

  return $Fallback
}

function ConvertTo-TableEntityValueList {
  param(
    [Parameter(Mandatory)]
    [pscustomobject] $Row,
    [Parameter(Mandatory)]
    [string] $PartitionKey,
    [Parameter(Mandatory)]
    [string] $RowKey
  )

  $entity = @(
    "PartitionKey=$PartitionKey",
    "RowKey=$RowKey"
  )

  foreach ($property in $Row.PSObject.Properties) {
    if ($property.Name -in @("PartitionKey", "RowKey") -or $null -eq $property.Value) {
      continue
    }

    $value = $property.Value
    $odataType = "Edm.String"
    switch ($value.GetType().FullName) {
      "System.Boolean" {
        $formatted = if ($value) { "true" } else { "false" }
        $odataType = "Edm.Boolean"
      }
      "System.Byte" {
        $formatted = "$value"
        $odataType = "Edm.Int32"
      }
      "System.Int16" {
        $formatted = "$value"
        $odataType = "Edm.Int32"
      }
      "System.Int32" {
        $formatted = "$value"
        $odataType = "Edm.Int32"
      }
      "System.Int64" {
        $formatted = $value.ToString([System.Globalization.CultureInfo]::InvariantCulture)
        if ($value -ge [int]::MinValue -and $value -le [int]::MaxValue) {
          $odataType = "Edm.Int32"
        }
        else {
          $odataType = "Edm.Int64"
        }
      }
      "System.Decimal" {
        $formatted = $value.ToString([System.Globalization.CultureInfo]::InvariantCulture)
        $odataType = "Edm.Double"
      }
      "System.Single" {
        $formatted = $value.ToString([System.Globalization.CultureInfo]::InvariantCulture)
        $odataType = "Edm.Double"
      }
      "System.Double" {
        $formatted = $value.ToString([System.Globalization.CultureInfo]::InvariantCulture)
        $odataType = "Edm.Double"
      }
      "System.DateTime" {
        $formatted = $value.ToUniversalTime().ToString("o", [System.Globalization.CultureInfo]::InvariantCulture)
        $odataType = "Edm.DateTime"
      }
      default {
        $formatted = if ($value -is [string]) {
          $value
        }
        else {
          $value | ConvertTo-Json -Depth 100 -Compress
        }
      }
    }

    $entity += "$($property.Name)=$formatted"
    $entity += "$($property.Name)@odata.type=$odataType"
  }

  return $entity
}

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
  throw "Azure CLI 'az' is required. Sign in with 'az login' before running this script."
}

if ([string]::IsNullOrWhiteSpace($AppName) -and [string]::IsNullOrWhiteSpace($ResourceGroupName)) {
  throw "Provide -ResourceGroupName and optionally -AppName, or set AZ400_RESOURCE_GROUP and AZ400_APP_NAME."
}

if ([string]::IsNullOrWhiteSpace($ResourceGroupName)) {
  $ResourceGroupName = Get-FirstLine -Values @(
    Invoke-Az @(
      "webapp", "list",
      "--query", "[?name=='$AppName'].resourceGroup",
      "--output", "tsv"
    )
  )
}

$ResourceGroupName = "$ResourceGroupName".Trim()
if ([string]::IsNullOrWhiteSpace($ResourceGroupName)) {
  throw "Could not determine the OrderOps resource group."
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

$AppName = "$AppName".Trim()
if ([string]::IsNullOrWhiteSpace($AppName)) {
  throw "Could not determine the OrderOps App Service name."
}

[void] (Invoke-Az @(
    "webapp", "show",
    "--resource-group", $ResourceGroupName,
    "--name", $AppName,
    "--output", "none"
  ))

$storageAccountName = Resolve-DiscoveredName -ConfiguredName $env:AZ400_STORAGE_ACCOUNT -EnvironmentName "AZ400_STORAGE_ACCOUNT" -Discovery {
  Get-FirstLine -Values @(
    Invoke-Az @(
      "storage", "account", "list",
      "--resource-group", $ResourceGroupName,
      "--query", "[?starts_with(name, 'staz400')].name",
      "--output", "tsv"
    )
  )
}

$storageContainerName = Resolve-DiscoveredName -ConfiguredName $env:AZ400_STORAGE_CONTAINER -EnvironmentName "AZ400_STORAGE_CONTAINER" -Discovery {
  "attachments"
}

$productsTableName = Resolve-DiscoveredName -ConfiguredName $env:AZ400_PRODUCTS_TABLE -EnvironmentName "AZ400_PRODUCTS_TABLE" -Discovery {
  "products"
}

$ordersTableName = Resolve-DiscoveredName -ConfiguredName $env:AZ400_ORDERS_TABLE -EnvironmentName "AZ400_ORDERS_TABLE" -Discovery {
  "orders"
}

$appConfigurationName = Resolve-DiscoveredName -ConfiguredName $env:AZ400_APP_CONFIGURATION -EnvironmentName "AZ400_APP_CONFIGURATION" -Discovery {
  Get-FirstLine -Values @(
    Invoke-Az @(
      "appconfig", "list",
      "--resource-group", $ResourceGroupName,
      "--query", "[?starts_with(name, 'appcs-az400-')].name",
      "--output", "tsv"
    )
  )
}

$keyVaultName = Resolve-DiscoveredName -ConfiguredName $env:AZ400_KEY_VAULT -EnvironmentName "AZ400_KEY_VAULT" -Discovery {
  Get-FirstLine -Values @(
    Invoke-Az @(
      "keyvault", "list",
      "--resource-group", $ResourceGroupName,
      "--query", "[?starts_with(name, 'kv-az400-')].name",
      "--output", "tsv"
    )
  )
}

$keyVaultSecretName = if ([string]::IsNullOrWhiteSpace($env:AZ400_KEY_VAULT_SECRET_NAME)) {
  "OrderOps-DemoSecret"
}
else {
  $env:AZ400_KEY_VAULT_SECRET_NAME.Trim()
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

$DemoAppPath = (Resolve-Path -LiteralPath $DemoAppPath -ErrorAction Stop).Path
$sampleDataPath = Join-Path $DemoAppPath "sample-data"
$attachmentsPath = Join-Path $sampleDataPath "attachments"
$catalogPath = Join-Path $sampleDataPath "seed-catalog.json"
$ordersPath = Join-Path $sampleDataPath "seed-orders.json"

foreach ($requiredPath in @($sampleDataPath, $attachmentsPath, $catalogPath, $ordersPath)) {
  if (-not (Test-Path -LiteralPath $requiredPath)) {
    throw "Required OrderOps sample-data path was not found: $requiredPath"
  }
}

$attachmentFiles = @(Get-ChildItem -LiteralPath $attachmentsPath -File -Recurse)
if ($attachmentFiles.Count -eq 0) {
  throw "No attachment files were found under '$attachmentsPath'."
}

$catalogRows = @(Get-SeedCollection -Path $catalogPath -CollectionNames @("products", "catalog", "items"))
$orderRows = @(Get-SeedCollection -Path $ordersPath -CollectionNames @("orders", "items"))
if ($catalogRows.Count -eq 0 -or $orderRows.Count -eq 0) {
  throw "The catalog and orders seed files must each contain at least one record."
}

$storageKeysJson = Invoke-Az @(
  "storage", "account", "keys", "list",
  "--resource-group", $ResourceGroupName,
  "--account-name", $storageAccountName,
  "--output", "json"
)
$storageKeys = ($storageKeysJson -join [Environment]::NewLine) | ConvertFrom-Json -Depth 20
$storageAccountKey = "$($storageKeys[0].value)"
if ([string]::IsNullOrWhiteSpace($storageAccountKey)) {
  throw "Azure CLI did not return a storage account key for '$storageAccountName'."
}

Write-Host "Confirming Blob container '$storageContainerName' and Table '$productsTableName' / '$ordersTableName'."
[void] (Invoke-Az @(
    "storage", "container", "create",
    "--account-name", $storageAccountName,
    "--account-key", $storageAccountKey,
    "--name", $storageContainerName,
    "--auth-mode", "key",
    "--output", "none"
  ))

foreach ($tableName in @($productsTableName, $ordersTableName)) {
  [void] (Invoke-Az @(
      "storage", "table", "create",
      "--account-name", $storageAccountName,
      "--account-key", $storageAccountKey,
      "--name", $tableName,
      "--auth-mode", "key",
      "--output", "none"
    ))
}

foreach ($attachment in $attachmentFiles) {
  $blobName = [System.IO.Path]::GetRelativePath($attachmentsPath, $attachment.FullName).Replace("\", "/")
  $contentType = switch ($attachment.Extension.ToLowerInvariant()) {
    ".pdf" { "application/pdf"; break }
    ".png" { "image/png"; break }
    ".jpg" { "image/jpeg"; break }
    ".jpeg" { "image/jpeg"; break }
    ".json" { "application/json"; break }
    default { "application/octet-stream" }
  }

  [void] (Invoke-Az @(
      "storage", "blob", "upload",
      "--account-name", $storageAccountName,
      "--account-key", $storageAccountKey,
      "--container-name", $storageContainerName,
      "--name", $blobName,
      "--file", $attachment.FullName,
      "--content-type", $contentType,
      "--overwrite", "true",
      "--auth-mode", "key",
      "--output", "none"
    ))
}

foreach ($product in $catalogRows) {
  $rowKey = Get-RowKey -Row $product -CandidateNames @("sku", "SKU", "productId", "ProductId", "id")
  $partitionKey = Get-PartitionKey -Row $product -Fallback "catalog" -CandidateNames @()
  $entity = ConvertTo-TableEntityValueList -Row $product -PartitionKey $partitionKey -RowKey $rowKey

  $insertArguments = @(
    "storage", "entity", "insert",
    "--account-name", $storageAccountName,
    "--account-key", $storageAccountKey,
    "--table-name", $productsTableName,
    "--entity"
  ) + @($entity) + @(
    "--if-exists", "merge",
    "--auth-mode", "key",
    "--output", "none"
  )
  [void] (Invoke-Az $insertArguments)
}

foreach ($order in $orderRows) {
  $rowKey = Get-RowKey -Row $order -CandidateNames @("orderId", "OrderId", "orderNumber", "id")
  $partitionKey = Get-PartitionKey -Row $order -Fallback "orders" -CandidateNames @()
  $entity = ConvertTo-TableEntityValueList -Row $order -PartitionKey $partitionKey -RowKey $rowKey

  $insertArguments = @(
    "storage", "entity", "insert",
    "--account-name", $storageAccountName,
    "--account-key", $storageAccountKey,
    "--table-name", $ordersTableName,
    "--entity"
  ) + @($entity) + @(
    "--if-exists", "merge",
    "--auth-mode", "key",
    "--output", "none"
  )
  [void] (Invoke-Az $insertArguments)
}

$firstOrder = $orderRows | Select-Object -First 1
$firstOrderRowKey = Get-RowKey -Row $firstOrder -CandidateNames @("orderId", "OrderId", "orderNumber", "id")
$firstOrderPartitionKey = Get-PartitionKey -Row $firstOrder -Fallback "orders" -CandidateNames @()
$orderReadback = Invoke-Az @(
    "storage", "entity", "show",
    "--account-name", $storageAccountName,
    "--account-key", $storageAccountKey,
    "--table-name", $ordersTableName,
    "--partition-key", $firstOrderPartitionKey,
    "--row-key", $firstOrderRowKey,
    "--auth-mode", "key",
    "--output", "json"
) | Out-String | ConvertFrom-Json -Depth 30
$lineItemsProperty = $orderReadback.PSObject.Properties |
    Where-Object { $_.Name -ieq "lineItems" } |
    Select-Object -First 1
try {
    $lineItemsReadback = @($lineItemsProperty.Value | ConvertFrom-Json -Depth 30)
}
catch {
    throw "Seed verification failed: the first order's lineItems were not preserved as JSON."
}
if ($null -eq $lineItemsProperty -or $lineItemsReadback.Count -eq 0) {
    throw "Seed verification failed: the first order has no readable lineItems."
}

$appConfigurationCredentialsJson = Invoke-Az @(
  "appconfig", "credential", "list",
  "--name", $appConfigurationName,
  "--resource-group", $ResourceGroupName,
  "--output", "json"
)
$appConfigurationCredentials = @(
  ($appConfigurationCredentialsJson -join [Environment]::NewLine) | ConvertFrom-Json -Depth 20
)
$writeCredential = $appConfigurationCredentials |
  Where-Object { -not [System.Convert]::ToBoolean($_.readOnly) } |
  Select-Object -First 1
if ($null -eq $writeCredential) {
  throw "No read-write App Configuration credential was returned for '$appConfigurationName'."
}
$appConfigurationConnectionString = "$($writeCredential.connectionString)"

$appConfigurationValues = @{
  "OrderOps:SiteBanner"            = "Northwind OrderOps - production, staging, and canary"
  "OrderOps:MaxBulkDiscountPercent" = "12"
}
foreach ($entry in $appConfigurationValues.GetEnumerator()) {
  [void] (Invoke-Az @(
      "appconfig", "kv", "set",
      "--connection-string", $appConfigurationConnectionString,
      "--key", $entry.Key,
      "--value", $entry.Value,
      "--yes",
      "--output", "none"
    ))
}

foreach ($feature in @("BulkDiscountCalculator", "ExpressCheckoutUI", "DarkLaunchRecommendations")) {
  [void] (Invoke-Az @(
      "appconfig", "feature", "set",
      "--connection-string", $appConfigurationConnectionString,
      "--feature", $feature,
      "--description", "Northwind OrderOps classroom feature",
      "--yes",
      "--output", "none"
    ))

  $filterJson = Invoke-Az @(
    "appconfig", "feature", "filter", "list",
    "--connection-string", $appConfigurationConnectionString,
    "--feature", $feature,
    "--output", "json"
  )
  $existingFilters = @(
    ($filterJson -join [Environment]::NewLine) | ConvertFrom-Json -Depth 20
  )
  if ($existingFilters.Count -gt 0) {
    [void] (Invoke-Az @(
        "appconfig", "feature", "filter", "delete",
        "--connection-string", $appConfigurationConnectionString,
        "--feature", $feature,
        "--all",
        "--yes",
        "--output", "none"
      ))
  }
}

[void] (Invoke-Az @(
    "appconfig", "feature", "disable",
    "--connection-string", $appConfigurationConnectionString,
    "--feature", "BulkDiscountCalculator",
    "--yes",
    "--output", "none"
  ))

$targetingAudience = @{
  Users                    = @("beta")
  Groups                   = @(
    @{
      Name              = "Beta"
      RolloutPercentage = 100
    }
  )
  DefaultRolloutPercentage = 50
} | ConvertTo-Json -Depth 10 -Compress

[void] (Invoke-Az @(
    "appconfig", "feature", "filter", "add",
    "--connection-string", $appConfigurationConnectionString,
    "--feature", "ExpressCheckoutUI",
    "--filter-name", "Microsoft.Targeting",
    "--filter-parameters", "Audience=$targetingAudience",
    "--yes",
    "--output", "none"
  ))
[void] (Invoke-Az @(
    "appconfig", "feature", "enable",
    "--connection-string", $appConfigurationConnectionString,
    "--feature", "ExpressCheckoutUI",
    "--yes",
    "--output", "none"
  ))
[void] (Invoke-Az @(
    "appconfig", "feature", "enable",
    "--connection-string", $appConfigurationConnectionString,
    "--feature", "DarkLaunchRecommendations",
    "--yes",
    "--output", "none"
  ))

$expressFiltersJson = Invoke-Az @(
  "appconfig", "feature", "filter", "list",
  "--connection-string", $appConfigurationConnectionString,
  "--feature", "ExpressCheckoutUI",
  "--output", "json"
) | Out-String
$expressFiltersNormalized = $expressFiltersJson -replace "\s", ""
if ($expressFiltersNormalized -notmatch 'Microsoft\.Targeting' -or
    $expressFiltersNormalized -notmatch 'DefaultRolloutPercentage.?[:=].?50') {
  throw "App Configuration seed verification failed: ExpressCheckoutUI did not retain its Microsoft.Targeting 50% audience."
}

Invoke-WithRetry -Attempts 30 -DelaySeconds 10 -Operation {
  [void] (Invoke-Az @(
      "keyvault", "secret", "set",
      "--vault-name", $keyVaultName,
      "--name", $keyVaultSecretName,
      "--value", "Northwind OrderOps classroom secret",
      "--content-type", "classroom-demo",
      "--output", "none"
    ))
}

Write-Host "Seeded $($attachmentFiles.Count) attachments, $($catalogRows.Count) products, and $($orderRows.Count) orders."
Write-Host "Seeded App Configuration settings, feature flags, and Key Vault secret '$keyVaultSecretName'."
