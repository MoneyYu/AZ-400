#Requires -Version 7.0
<#
.SYNOPSIS
  Create fictional basket, review, and order activity through the actual eShop forms.
.DESCRIPTION
  Sends real writes to the selected application. Use only a disposable demo environment.
  -SimulateFault explicitly requests one diagnostic HTTP 500 and requires simulation to be enabled.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $BaseUrl,
    [string] $Sku,
    [ValidateRange(1, 30)][int] $Rounds = 3,
    [switch] $SimulateFault
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'EshopDemoHttp.ps1')
$base = Get-EShopBaseUri $BaseUrl
$discovery = New-EShopHttpSession -BaseUri $base
try { $selectedSku = Get-EShopCatalogSku -Session $discovery -Sku $Sku }
finally { $discovery.Client.Dispose() }

$visitors = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
for ($i = 1; $i -le $Rounds; $i++) {
    $session = Start-EShopBasket -BaseUri $base -Sku $selectedSku
    try {
        Add-EShopDemoReview -Session $session
        $checkout = Start-EShopCheckout -Session $session
        if (-not $visitors.Add($checkout.VisitorCookie)) { throw 'The application reused an eShop visitor cookie across sessions.' }
        Complete-EShopCheckout -Session $session -Checkout $checkout
        Write-Host "Created demo basket, review, and $($checkout.Variant) order ($i/$Rounds)."
    }
    finally { $session.Client.Dispose() }
}

if ($SimulateFault) {
    $session = New-EShopHttpSession -BaseUri $base
    try {
        $null = Invoke-EShopHttp -Session $session -Path '/api/diagnostics/simulate' -Method POST `
            -Json '{"fault":"http500"}' -ExpectedStatus @(500)
        Write-Host 'Requested one diagnostic HTTP 500.'
    }
    finally { $session.Client.Dispose() }
}

[pscustomobject]@{ Sessions = $visitors.Count; Reviews = $Rounds; Orders = $Rounds; SimulatedFault = [bool]$SimulateFault }
