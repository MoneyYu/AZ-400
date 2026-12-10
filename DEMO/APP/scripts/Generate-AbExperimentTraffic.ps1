[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $ProductionBaseUrl,
    [ValidateRange(200, 1000)]
    [int] $Sessions = 200,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$')]
    [string] $ExperimentRunId = 'q4-demo-01'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$baseUri = $null
if ($ProductionBaseUrl -match '[<>]' -or
    -not [Uri]::TryCreate($ProductionBaseUrl, [UriKind]::Absolute, [ref]$baseUri) -or
    $baseUri.Scheme -notin @('http', 'https') -or
    ($baseUri.Scheme -eq 'http' -and -not $baseUri.IsLoopback) -or
    $baseUri.UserInfo -or $baseUri.Query -or $baseUri.Fragment -or $baseUri.AbsolutePath -ne '/') {
    throw 'Supply a production HTTPS origin without a path, query, credentials, or placeholder.'
}
$base = $baseUri.GetLeftPart([UriPartial]::Authority)
$headers = @{ 'Cache-Control' = 'no-cache'; 'X-Demo-Persona' = 'alice' }

function Get-DemoIdentity {
    param([Microsoft.PowerShell.Commands.WebRequestSession] $WebSession)
    $info = Invoke-RestMethod -Uri "$base/api/info?x-ms-routing-name=self" -WebSession $WebSession `
        -Headers $headers -TimeoutSec 30 -MaximumRedirection 0
    if ($info.gitSha -notmatch '^[0-9a-fA-F]{40}$' -or
        [string]::IsNullOrWhiteSpace([string]$info.version) -or $info.slot -ine 'production') {
        throw 'Production /api/info must report a full SHA, version, and production slot.'
    }
    $properties = @($info.features.PSObject.Properties)
    foreach ($name in @('BulkDiscountCalculator', 'ExpressCheckoutUI', 'DarkLaunchRecommendations')) {
        if (@($properties | Where-Object { $_.Name -ceq $name -and $_.Value -is [bool] }).Count -ne 1) {
            throw "Production /api/info must report the evaluated $name flag."
        }
    }
    $signature = @($properties | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ';'
    [pscustomobject]@{ Sha = $info.gitSha; Version = $info.version; Flags = $signature }
}

function Assert-DemoIdentity {
    param($Current, $Expected)
    if ($Current.Sha -ine $Expected.Sha) { throw 'Production SHA changed during the experiment.' }
    if ($Current.Version -cne $Expected.Version -or $Current.Flags -cne $Expected.Flags) {
        throw 'Production version or evaluated feature flags changed during the experiment.'
    }
}

function Get-ExperimentSummary {
    param([Microsoft.PowerShell.Commands.WebRequestSession] $WebSession)
    $summary = Invoke-RestMethod -Uri "$base/api/experiments/summary?x-ms-routing-name=self" -WebSession $WebSession `
        -Headers $headers -TimeoutSec 30 -MaximumRedirection 0
    if ($summary.enabled -ne $true -or $summary.runId -cne $ExperimentRunId) {
        throw "Experiment must already be enabled with CheckoutExperiment__RunId=$ExperimentRunId."
    }
    foreach ($name in @('Classic', 'Express')) {
        if (@($summary.variants | Where-Object { $_.variant -ceq $name }).Count -ne 1) {
            throw 'The experiment summary must contain Classic and Express variants.'
        }
    }
    return $summary
}

function Get-CheckoutVariant {
    param([Microsoft.PowerShell.Commands.WebRequestSession] $WebSession)
    $response = Invoke-WebRequest -Uri "$base/orders/new?x-ms-routing-name=self" -WebSession $WebSession `
        -Headers $headers -TimeoutSec 30 -MaximumRedirection 0
    $variantMatches = [regex]::Matches($response.Content, 'data-order-form\s*=\s*["''](classic|express)["'']', 'IgnoreCase')
    if ($variantMatches.Count -ne 1 -or $response.Content -notmatch 'data-experiment-assignment') {
        throw 'Checkout did not render exactly one measured experiment variant.'
    }
    return $variantMatches[0].Groups[1].Value.ToLowerInvariant()
}

function Get-SessionCookie {
    param([Microsoft.PowerShell.Commands.WebRequestSession] $WebSession)
    $cookies = @($WebSession.Cookies.GetCookies($baseUri) | Where-Object { $_.Name -ceq 'nw_checkout_session' })
    if ($cookies.Count -ne 1 -or [string]::IsNullOrWhiteSpace($cookies[0].Value)) {
        throw 'Checkout did not issue exactly one experiment session cookie.'
    }
    return $cookies[0].Value
}

$controlSession = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
$baseline = Get-DemoIdentity $controlSession
$null = Get-ExperimentSummary $controlSession
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$counts = @{ classic = 0; express = 0 }

for ($i = 1; $i -le $Sessions; $i++) {
    $shopper = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
    Assert-DemoIdentity (Get-DemoIdentity $shopper) $baseline
    $first = Get-CheckoutVariant $shopper
    $cookie = Get-SessionCookie $shopper
    if (-not $seen.Add($cookie)) { throw 'The server reused an experiment session cookie across shoppers.' }
    $second = Get-CheckoutVariant $shopper
    if ((Get-SessionCookie $shopper) -cne $cookie -or $first -cne $second) {
        throw 'A shopper session changed cookie or experiment variant on the second request.'
    }
    Assert-DemoIdentity (Get-DemoIdentity $shopper) $baseline
    $counts[$first]++
}

Assert-DemoIdentity (Get-DemoIdentity $controlSession) $baseline
$summary = Get-ExperimentSummary $controlSession
if ($counts.classic -eq 0 -or $counts.express -eq 0) {
    throw 'The generated sample did not include both variants.'
}
Write-Host "Production SHA $($baseline.Sha); run $ExperimentRunId; evaluated flags: $($baseline.Flags)"
Write-Host 'Observed assignments (the underlying 50/50 random allocation is not an exact sample quota):'
@(
    [pscustomobject]@{ Variant = 'Classic'; Sessions = $counts.classic; Percent = [math]::Round(100 * $counts.classic / $Sessions, 1) }
    [pscustomobject]@{ Variant = 'Express'; Sessions = $counts.express; Percent = [math]::Round(100 * $counts.express / $Sessions, 1) }
) | Format-Table -AutoSize | Out-String | Write-Host
Write-Host 'The API summary is per instance and may include earlier sessions; it is not a fleet-wide total.'
$summary.variants | Select-Object variant, impressions, conversions | Format-Table -AutoSize | Out-String | Write-Host

[pscustomobject]@{
    RunId = $ExperimentRunId
    Sha = $baseline.Sha
    Sessions = $Sessions
    Classic = $counts.classic
    Express = $counts.express
    Summary = $summary
}
