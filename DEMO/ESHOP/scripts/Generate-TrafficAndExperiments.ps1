#Requires -Version 7.0
<#
.SYNOPSIS
  Exercise the real measured checkout experiment using distinct visitor sessions.
.DESCRIPTION
  Creates real baskets and a bounded number of fictional orders in the selected demo.
  The application allocates sessions with a 50/50 hash; realized counts vary.
  The printed summary is the application's live, process-local measurement, not a forecast.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $BaseUrl,
    [string] $Sku,
    [ValidateRange(200, 2000)][int] $Sessions = 200,
    [ValidateRange(1, 2000)][int] $CompleteEvery = 5,
    [string] $ExpectedRunId
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'EshopDemoHttp.ps1')
$base = Get-EShopBaseUri $BaseUrl
$discovery = New-EShopHttpSession -BaseUri $base
try {
    $info = (Invoke-EShopHttp -Session $discovery -Path '/api/info').Body | ConvertFrom-Json
    if (-not $info.experimentMode -or $info.experimentMode.enabled -ne $true -or
        [string]::IsNullOrWhiteSpace([string]$info.experimentMode.runId)) {
        throw 'The measured checkout experiment must be enabled with a run ID before generating traffic.'
    }
    $runId = [string]$info.experimentMode.runId
    if ($ExpectedRunId -and $runId -cne $ExpectedRunId) {
        throw "The enabled experiment run does not match -ExpectedRunId."
    }
    $before = (Invoke-EShopHttp -Session $discovery -Path '/api/experiments/summary').Body | ConvertFrom-Json
    if ($before.enabled -ne $true -or $before.runId -cne $runId) {
        throw 'Experiment summary does not match the enabled checkout run.'
    }
    $selectedSku = Get-EShopCatalogSku -Session $discovery -Sku $Sku
}
finally { $discovery.Client.Dispose() }

$visitors = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$variantCounts = @{ VariantA = 0; VariantB = 0 }
$orders = 0
for ($i = 1; $i -le $Sessions; $i++) {
    $session = Start-EShopBasket -BaseUri $base -Sku $selectedSku
    try {
        $checkout = Start-EShopCheckout -Session $session
        if (-not $visitors.Add($checkout.VisitorCookie)) { throw 'The application reused an eShop visitor cookie across sessions.' }
        $variantCounts[$checkout.Variant]++
        if ($i % $CompleteEvery -eq 0) {
            Complete-EShopCheckout -Session $session -Checkout $checkout
            $orders++
        }
    }
    finally { $session.Client.Dispose() }
    if ($i % 25 -eq 0 -or $i -eq $Sessions) { Write-Host "Generated $i/$Sessions measured checkout sessions." }
}

$summarySession = New-EShopHttpSession -BaseUri $base
try { $summary = (Invoke-EShopHttp -Session $summarySession -Path '/api/experiments/summary').Body | ConvertFrom-Json }
finally { $summarySession.Client.Dispose() }
if ($summary.enabled -ne $true -or $summary.runId -cne $runId -or @($summary.variants).Count -ne 2) {
    throw 'The live experiment summary changed run or did not return both variants.'
}
$beforeCount = ($before.variants | Measure-Object -Property impressions -Sum).Sum
$afterCount = ($summary.variants | Measure-Object -Property impressions -Sum).Sum
if ($afterCount -lt ($beforeCount + $Sessions)) {
    Write-Warning 'The summary is process-local and did not observe all generated sessions; check replicas, affinity, or restarts.'
}
Write-Host "Generated variants: VariantA=$($variantCounts.VariantA), VariantB=$($variantCounts.VariantB); 50/50 is the allocation target, not an exact sample guarantee."
Write-Host "Submitted $orders real demo orders; the following is the application's live measured summary:"
Write-Host ($summary | ConvertTo-Json -Depth 10)
[pscustomobject]@{ Sessions = $visitors.Count; Orders = $orders; Variants = $variantCounts; Summary = $summary }
