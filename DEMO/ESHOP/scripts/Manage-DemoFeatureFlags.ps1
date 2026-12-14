#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('snapshot', 'toggle-banner', 'promote-ring', 'dark-launch', 'restore')]
    [string] $Action,
    [Parameter(Mandatory)][string] $StoreName,
    [Parameter(Mandatory)][string] $SnapshotPath,
    [Parameter(Mandatory)][string] $ResourceGroup,
    [Parameter(Mandatory)][string] $AppName,
    [ValidateSet('production', 'staging', 'canary')][string] $Slot = 'production',
    [ValidateSet('enabled', 'disabled')][string] $TargetState = 'enabled',
    [ValidateSet('Beta', 'All', 'Off')][string] $Ring = 'Beta',
    [Parameter(DontShow)][scriptblock] $AzureCliInvoker
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}
if ($StoreName -notmatch '^[A-Za-z0-9][A-Za-z0-9-]*[A-Za-z0-9]$' -or
    $AppName -notmatch '^[A-Za-z0-9][A-Za-z0-9-]*[A-Za-z0-9]$' -or
    $ResourceGroup -notmatch '^[A-Za-z0-9_.()\-]+$' -or
    [string]::IsNullOrWhiteSpace($SnapshotPath) -or $SnapshotPath -match '[<>\x00-\x1f]') {
    throw 'Provide a valid store, resource group, web app, and explicit snapshot path.'
}

$keys = @(
    'FeatureFlags:FreeShippingBanner'
    'FeatureFlags:FlashSaleDiscount'
    'FeatureFlags:CheckoutV2Experiment'
    'FeatureFlags:DarkLaunchSimilarItems'
    'FeatureTargets:CheckoutV2Experiment:0'
)

function Invoke-Az([string[]] $Arguments) {
    if ($AzureCliInvoker) {
        $result = & $AzureCliInvoker -Arguments $Arguments
    }
    else {
        $output = @(& az @Arguments)
        $result = [pscustomobject]@{ ExitCode = $LASTEXITCODE; StandardOutput = ($output -join "`n") }
    }
    if ($null -eq $result -or $result.ExitCode -ne 0) {
        throw 'Azure CLI command failed; check the selected resource and permissions.'
    }
    return [string]$result.StandardOutput
}

function Assert-FlagEntry([System.Collections.IDictionary] $Entry, [string] $Key) {
    if ($null -eq $Entry -or $Entry['key'] -cne $Key -or
        -not [string]::IsNullOrEmpty([string]$Entry['label']) -or $Entry['locked'] -eq $true -or
        [string]::IsNullOrWhiteSpace([string]$Entry['content_type']) -or
        [string]::IsNullOrWhiteSpace([string]$Entry['value'])) {
        throw "Key '$Key' is missing, locked, labelled, or lacks scalar metadata."
    }
    if ($Key -clike 'FeatureFlags:*' -and [string]$Entry['value'] -cnotin @('true', 'false')) {
        throw "Key '$Key' must contain the scalar text true or false."
    }
    if ([string]$Entry['value'] -match '[\x00-\x1f]') { throw "Key '$Key' contains control characters." }
    if ($null -ne $Entry['tags'] -and $Entry['tags'] -isnot [System.Collections.IDictionary]) {
        throw "Key '$Key' has invalid tags."
    }
    $tags = if ($null -eq $Entry['tags']) { @{} } else { $Entry['tags'] }
    foreach ($tag in @($tags.Keys)) {
        if ([string]::IsNullOrWhiteSpace([string]$tag) -or $tag -match '=' -or $tag -like '--*' -or
            $tags[$tag] -isnot [string] -or [string]$tags[$tag] -match '[\x00-\x1f]') {
            throw "Key '$Key' has tags that cannot be safely preserved."
        }
    }
}

function Get-FlagEntry([string] $Key) {
    $json = Invoke-Az @('appconfig', 'kv', 'show', '--name', $StoreName, '--key', $Key,
        '--auth-mode', 'login', '--only-show-errors', '--output', 'json')
    if ([string]::IsNullOrWhiteSpace($json)) { throw "Could not read key '$Key'." }
    $entry = $json | ConvertFrom-Json -AsHashtable -Depth 100
    Assert-FlagEntry $entry $Key
    return $entry
}

function Set-FlagEntry([System.Collections.IDictionary] $Entry) {
    Assert-FlagEntry $Entry $Entry['key']
    $arguments = @('appconfig', 'kv', 'set', '--name', $StoreName, '--key', $Entry['key'],
        '--value', $Entry['value'], '--content-type', $Entry['content_type'])
    if ($null -ne $Entry['description']) { $arguments += @('--description', [string]$Entry['description']) }
    $arguments += '--tags'
    $tags = if ($null -eq $Entry['tags']) { @{} } else { $Entry['tags'] }
    $tagArguments = @($tags.Keys | Sort-Object | ForEach-Object { "$_=$($tags[$_])" })
    if ($tagArguments.Count -eq 0) { $tagArguments = @('') }
    $arguments += $tagArguments
    $arguments += @('--auth-mode', 'login', '--yes', '--only-show-errors', '--output', 'none')
    $null = Invoke-Az $arguments
}

function Read-Snapshot {
    if (-not (Test-Path -LiteralPath $SnapshotPath -PathType Leaf)) { throw 'Snapshot file does not exist.' }
    $snapshot = Get-Content -LiteralPath $SnapshotPath -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable -Depth 100
    if ($snapshot['schemaVersion'] -ne 1 -or $snapshot['storeName'] -ine $StoreName -or
        @($snapshot['flags']).Count -ne $keys.Count) {
        throw 'Snapshot schema, store name, or key count does not match this demo.'
    }
    $result = @{}
    foreach ($entry in $snapshot['flags']) {
        $key = [string]$entry['key']
        if ($key -cnotin $keys -or $result.ContainsKey($key)) { throw 'Snapshot has an unexpected or duplicate key.' }
        Assert-FlagEntry $entry $key
        $result[$key] = $entry
    }
    return $result
}

function Test-SameEntry([System.Collections.IDictionary] $Left, [System.Collections.IDictionary] $Right) {
    foreach ($field in @('value', 'content_type', 'description', 'etag')) {
        if ([string]$Left[$field] -cne [string]$Right[$field]) { return $false }
    }
    $leftTags = if ($null -eq $Left['tags']) { @{} } else { $Left['tags'] }
    $rightTags = if ($null -eq $Right['tags']) { @{} } else { $Right['tags'] }
    if ($leftTags.Count -ne $rightTags.Count) { return $false }
    foreach ($tag in $leftTags.Keys) {
        if (-not $rightTags.Contains($tag) -or [string]$leftTags[$tag] -cne [string]$rightTags[$tag]) { return $false }
    }
    return $true
}

if ($Action -eq 'snapshot' -and (Test-Path -LiteralPath $SnapshotPath)) {
    throw 'Snapshot already exists; choose a new path.'
}
$current = @{}
foreach ($key in $keys) { $current[$key] = Get-FlagEntry $key }

if ($Action -eq 'snapshot') {
    $parent = Split-Path -Parent $SnapshotPath
    if ($parent -and -not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    $snapshot = [ordered]@{
        schemaVersion = 1
        storeName = $StoreName
        capturedUtc = [DateTime]::UtcNow.ToString('o')
        flags = @($keys | ForEach-Object { $current[$_] })
    }
    $stream = [IO.File]::Open($SnapshotPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $writer = [IO.StreamWriter]::new($stream, [Text.UTF8Encoding]::new($false))
        try { $writer.Write(($snapshot | ConvertTo-Json -Depth 100)) } finally { $writer.Dispose() }
    }
    finally { $stream.Dispose() }
    Write-Host "Saved five null-label scalar keys to $SnapshotPath."
    return
}

$saved = Read-Snapshot
if ($Action -ne 'restore') {
    foreach ($key in $keys) {
        if (-not (Test-SameEntry $current[$key] $saved[$key])) {
            throw "Key '$key' changed since the snapshot; capture a new snapshot before changing flags."
        }
    }
}

try {
    switch ($Action) {
        'restore' {
            foreach ($key in $keys) { Set-FlagEntry $saved[$key] }
        }
        'toggle-banner' {
            $current['FeatureFlags:FreeShippingBanner']['value'] = ($TargetState -eq 'enabled').ToString().ToLowerInvariant()
            Set-FlagEntry $current['FeatureFlags:FreeShippingBanner']
        }
        'dark-launch' {
            $current['FeatureFlags:DarkLaunchSimilarItems']['value'] = ($TargetState -eq 'enabled').ToString().ToLowerInvariant()
            Set-FlagEntry $current['FeatureFlags:DarkLaunchSimilarItems']
        }
        'promote-ring' {
            $flag = $current['FeatureFlags:CheckoutV2Experiment']
            $target = $current['FeatureTargets:CheckoutV2Experiment:0']
            $flag['value'] = if ($Ring -eq 'All') { 'true' } else { 'false' }
            $target['value'] = if ($Ring -eq 'Off') { '__disabled__' } else { 'beta' }
            if ($Ring -eq 'All') { Set-FlagEntry $target; Set-FlagEntry $flag }
            else { Set-FlagEntry $flag; Set-FlagEntry $target }
        }
    }
}
catch {
    throw "Flag operation failed and may be partial; use the saved snapshot to restore before restarting. $($_.Exception.Message)"
}

$restart = @('webapp', 'restart', '--resource-group', $ResourceGroup, '--name', $AppName)
if ($Slot -ne 'production') { $restart += @('--slot', $Slot) }
$restart += @('--only-show-errors', '--output', 'none')
try { $null = Invoke-Az $restart }
catch { throw "Flags were changed but the selected app/slot did not restart; restore or retry restart. $($_.Exception.Message)" }
Write-Host "Action '$Action' completed; restarted $AppName ($Slot) to refresh App Configuration references."
