#Requires -Version 7.0
<#
.SYNOPSIS
  Drive real HTTP traffic against Northwind OrderOps so Monitor has classroom data.

.DESCRIPTION
  Discovers App Service and slot hostnames in -ResourceGroup, or uses -BaseUrl.
  If neither is set, reads Terraform outputs for azurewebsites.net / http values.
  Orders and attachments are created through the app API. This script does not write
  synthetic table or blob rows. -SimulateFault calls /api/diagnostics/simulate.
#>
[CmdletBinding()]
param(
    [string]$BaseUrl,

    [string]$ResourceGroup,

    [ValidateRange(1, 30)]
    [int]$Rounds = 3,

    [string]$AttachDemoToken,

    [switch]$SimulateFault,

    [string]$TerraformDir
)

$ErrorActionPreference = 'Stop'

function Write-Section {
    param([string]$Title)
    Write-Host ""
    Write-Host ("========== {0} ==========" -f $Title) -ForegroundColor Cyan
}

function Get-AppRoot {
    [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
}

function Get-Prop {
    param($Object, [string[]]$Names)
    if ($null -eq $Object) { return $null }
    foreach ($name in $Names) {
        $prop = $Object.PSObject.Properties | Where-Object { $_.Name -eq $name } | Select-Object -First 1
        if ($prop -and $null -ne $prop.Value -and "$($prop.Value)" -ne '') { return $prop.Value }
    }
    return $null
}

function Add-DemoHeaders {
    param($Parameters)
    $Parameters.Headers = @{ 'Cache-Control' = 'no-cache' }
    if (-not [string]::IsNullOrWhiteSpace($AttachDemoToken)) {
        $Parameters.Headers['X-Demo-Token'] = $AttachDemoToken
    }
    return $Parameters
}

function Invoke-DemoRequest {
    param(
        [string]$Uri,
        [string]$Method = 'Get',
        $Body,
        [string]$ContentType = 'application/json',
        [switch]$AllowFailure
    )
    $params = @{ Uri = $Uri; Method = $Method; TimeoutSec = 30 }
    Add-DemoHeaders $params | Out-Null
    if ($null -ne $Body) {
        $params.Body = $Body
        $params.ContentType = $ContentType
    }
    try {
        return Invoke-RestMethod @params
    }
    catch {
        if ($AllowFailure) {
            Write-Host "  expected fault: $($_.Exception.Message)"
            return $null
        }
        throw
    }
}

function Get-FirstSku {
    param([string]$AppRoot)
    $catalogPath = Join-Path $AppRoot 'sample-data\seed-catalog.json'
    if (Test-Path -LiteralPath $catalogPath) {
        $catalog = Get-Content -LiteralPath $catalogPath -Raw -Encoding utf8 | ConvertFrom-Json
        $nodes = @($catalog)
        if ($catalog.PSObject.Properties.Name -contains 'products') { $nodes = @($catalog.products) }
        elseif ($catalog.PSObject.Properties.Name -contains 'items') { $nodes = @($catalog.items) }
        foreach ($node in $nodes) {
            $sku = Get-Prop -Object $node -Names @('sku', 'Sku', 'productId', 'id')
            if ($sku) { return [string]$sku }
        }
    }
    return 'VLV-400'
}

function Get-UrlsFromObject {
    param($Node, [System.Collections.Generic.List[string]]$Sink)
    if ($null -eq $Node) { return }
    if ($Node -is [string]) {
        if ($Node -match '^https?://' -or $Node -match 'azurewebsites\.net') { $Sink.Add($Node) }
        return
    }
    if ($Node -is [System.Collections.IEnumerable] -and $Node -isnot [string]) {
        foreach ($child in $Node) { Get-UrlsFromObject -Node $child -Sink $Sink }
        return
    }
    foreach ($prop in $Node.PSObject.Properties) {
        $value = $prop.Value
        if ($value -is [string]) {
            Get-UrlsFromObject -Node $value -Sink $Sink
        }
        elseif ($null -ne $value -and $value.PSObject.Properties.Name -contains 'value') {
            Get-UrlsFromObject -Node $value.value -Sink $Sink
        }
        else {
            Get-UrlsFromObject -Node $value -Sink $Sink
        }
    }
}

function Get-TargetUrls {
    $urls = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($BaseUrl)) {
        $urls.Add($BaseUrl.TrimEnd('/'))
    }
    if (-not [string]::IsNullOrWhiteSpace($ResourceGroup)) {
        if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
            throw "Azure CLI is required to discover endpoints in resource group '$ResourceGroup'."
        }
        $appsRaw = & az webapp list -g $ResourceGroup --query "[].{name:name,host:defaultHostName}" -o json
        if ($LASTEXITCODE -ne 0) { throw "az webapp list failed for '$ResourceGroup'." }
        $apps = @($appsRaw | ConvertFrom-Json)
        foreach ($app in $apps) {
            if ($app.host) { $urls.Add("https://$($app.host)") }
            $slotsRaw = & az webapp deployment slot list -g $ResourceGroup -n $app.name --query "[].defaultHostName" -o json 2>$null
            if ($LASTEXITCODE -eq 0 -and $slotsRaw) {
                foreach ($slotHost in @($slotsRaw | ConvertFrom-Json)) {
                    if ($slotHost) { $urls.Add("https://$slotHost") }
                }
            }
        }
    }
    if ($urls.Count -eq 0) {
        $tf = $TerraformDir
        if ([string]::IsNullOrWhiteSpace($tf)) {
            $appRoot = Get-AppRoot
            foreach ($candidate in @((Join-Path $appRoot 'TERRAFORM'), (Join-Path $appRoot '..\..\TERRAFORM'))) {
                if (Test-Path -LiteralPath (Join-Path $candidate 'MAIN.tf')) {
                    $tf = (Resolve-Path -LiteralPath $candidate).Path
                    break
                }
            }
        }
        if ($tf -and (Get-Command terraform -ErrorAction SilentlyContinue)) {
            Write-Host "Reading Terraform outputs from $tf"
            $raw = & terraform -chdir="$tf" output -json 2>$null
            if ($LASTEXITCODE -eq 0 -and $raw) {
                $sink = New-Object System.Collections.Generic.List[string]
                Get-UrlsFromObject -Node ($raw | ConvertFrom-Json) -Sink $sink
                foreach ($found in $sink) { $urls.Add($found) }
            }
            else {
                Write-Host "Terraform output was not available. Pass -BaseUrl or -ResourceGroup."
            }
        }
    }
    $normalized = foreach ($url in $urls) {
        $text = $url.Trim()
        if ($text -notmatch '^https?://') { $text = "https://$text" }
        $text.TrimEnd('/')
    }
    return @($normalized | Where-Object { $_ } | Select-Object -Unique)
}

$targets = @(Get-TargetUrls)
if ($targets.Count -eq 0) {
    throw "No endpoints found. Pass -BaseUrl or -ResourceGroup (AZ400-<postfix>)."
}
if ($SimulateFault) {
    foreach ($target in $targets) {
        $targetInfo = Invoke-DemoRequest -Uri "$target/api/info" -Method Get
        if (-not [bool](Get-Prop -Object $targetInfo.diagnostics -Names @('enabled'))) {
            throw "Diagnostics simulation is disabled at $target. Temporarily set Diagnostics__EnableSimulation=true on that slot, rerun, then restore it to false."
        }
    }
}
Write-Section "Targets"
$targets | ForEach-Object { Write-Host "  $_" }

$appRoot = Get-AppRoot
$sku = Get-FirstSku -AppRoot $appRoot
$attachment = Get-ChildItem -LiteralPath (Join-Path $appRoot 'sample-data\attachments') -File -ErrorAction SilentlyContinue |
    Select-Object -First 1
$expectedFaults = 0
$acceptedFaults = 0

for ($round = 1; $round -le $Rounds; $round++) {
    Write-Section "Round $round / $Rounds"
    foreach ($base in $targets) {
        Write-Host "Traffic: $base"
        foreach ($path in @('/', '/health/live', '/health/ready', '/api/info', '/api/catalog', '/api/products')) {
            try {
                $params = @{ Uri = "$base$path"; Method = 'Get'; TimeoutSec = 20; UseBasicParsing = $true }
                Add-DemoHeaders $params | Out-Null
                $response = Invoke-WebRequest @params
                Write-Host "  GET $path -> $($response.StatusCode)"
            }
            catch {
                Write-Host "  GET $path -> skipped ($($_.Exception.Message))"
            }
        }

        $order = $null
        $orderBodies = @(
            (@{ customer = 'Contoso Industrial'; lines = @(@{ sku = $sku; quantity = 2 }) } | ConvertTo-Json -Depth 5),
            (@{ customerName = 'Contoso Industrial'; sku = $sku; quantity = 1 } | ConvertTo-Json)
        )
        foreach ($payload in $orderBodies) {
            try {
                $order = Invoke-DemoRequest -Uri "$base/api/orders" -Method Post -Body $payload
                Write-Host "  POST /api/orders -> created"
                break
            }
            catch {
                Write-Host "  POST /api/orders -> retry ($($_.Exception.Message))"
            }
        }
        try {
            Invoke-DemoRequest -Uri "$base/api/orders" -Method Get | Out-Null
            Write-Host "  GET /api/orders -> read"
        }
        catch {
            Write-Host "  GET /api/orders -> skipped ($($_.Exception.Message))"
        }
        $orderId = Get-Prop -Object $order -Names @('id', 'orderId', 'Id')
        if ($orderId) {
            try {
                Invoke-DemoRequest -Uri "$base/api/orders/$orderId" | Out-Null
                Write-Host "  GET /api/orders/$orderId -> read"
            }
            catch {
                Write-Host "  GET order -> skipped ($($_.Exception.Message))"
            }
        }

        if ($attachment) {
            try {
                $form = @{ file = Get-Item -LiteralPath $attachment.FullName }
                $uploadParams = @{ Uri = "$base/api/attachments"; Method = 'Post'; Form = $form; TimeoutSec = 40 }
                Add-DemoHeaders $uploadParams | Out-Null
                $uploaded = Invoke-RestMethod @uploadParams
                Write-Host "  POST /api/attachments -> $($attachment.Name)"
                $download = Get-Prop -Object $uploaded -Names @('url', 'href', 'downloadUrl')
                $name = Get-Prop -Object $uploaded -Names @('name', 'fileName', 'id')
                if (-not $download -and $name) { $download = "$base/api/attachments/$name" }
                if ($download) {
                    if ($download -notmatch '^https?://') { $download = "$base$download" }
                    $getParams = @{ Uri = $download; Method = 'Get'; TimeoutSec = 40; UseBasicParsing = $true }
                    Add-DemoHeaders $getParams | Out-Null
                    Invoke-WebRequest @getParams | Out-Null
                    Write-Host "  GET attachment -> downloaded"
                }
            }
            catch {
                Write-Host "  attachment -> skipped ($($_.Exception.Message))"
            }
        }

        if ($SimulateFault) {
            for ($faultIndex = 1; $faultIndex -le 2; $faultIndex++) {
                $expectedFaults++
                $fault = @{ fault = 'http500'; delayMs = 250 } | ConvertTo-Json
                $faultParams = @{
                    Uri         = "$base/api/diagnostics/simulate"
                    Method      = 'Post'
                    Body        = $fault
                    ContentType = 'application/json'
                    TimeoutSec  = 30
                }
                Add-DemoHeaders $faultParams | Out-Null
                try {
                    Invoke-RestMethod @faultParams | Out-Null
                    throw "Diagnostics request $faultIndex unexpectedly succeeded instead of returning HTTP 500."
                }
                catch {
                    $statusCode = 0
                    if ($_.Exception.Response -and $_.Exception.Response.StatusCode) {
                        $statusCode = [int]$_.Exception.Response.StatusCode
                    }
                    if ($statusCode -ne 500) {
                        throw "Diagnostics request $faultIndex returned HTTP $statusCode; expected HTTP 500. $($_.Exception.Message)"
                    }
                    $acceptedFaults++
                    Write-Host "  diagnostics fault $faultIndex -> HTTP 500 confirmed"
                }
            }
        }
    }
}

Write-Section "Done"
if ($SimulateFault -and $acceptedFaults -ne $expectedFaults) {
    throw "Only $acceptedFaults of $expectedFaults expected diagnostics 500 responses were confirmed."
}
Write-Host "Real requests were sent to the app. Allow a few minutes for Application Insights ingestion."
Write-Host "Queries: observability/kql-queries.kql"
