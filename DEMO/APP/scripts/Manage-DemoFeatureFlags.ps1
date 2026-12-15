[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('snapshot', 'toggle-banner', 'promote-ring', 'dark-launch', 'restore')]
    [string] $Action,
    [Parameter(Mandatory)]
    [string] $StoreName,
    [string] $SnapshotPath,
    [ValidateSet('enabled', 'disabled')]
    [string] $TargetState = 'enabled',
    [ValidateSet('Beta', '50', '100')]
    [string] $Ring = 'Beta'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$names = @('BulkDiscountCalculator', 'ExpressCheckoutUI', 'DarkLaunchRecommendations')
$prefix = '.appconfig.featureflag/'
if ([string]::IsNullOrWhiteSpace($StoreName) -or $StoreName -match '[<>]' -or
    $StoreName -notmatch '^[A-Za-z0-9][A-Za-z0-9-]*[A-Za-z0-9]$') {
    throw 'Supply a valid App Configuration store name, not a placeholder.'
}
if ($Action -in @('snapshot', 'restore') -and
    ([string]::IsNullOrWhiteSpace($SnapshotPath) -or $SnapshotPath -match '[<>]')) {
    throw 'Snapshot and restore require an explicit snapshot file path.'
}

function Assert-FlagEntry {
    param([System.Collections.IDictionary] $Entry, [string] $Key)
    if ($null -eq $Entry -or $Entry['key'] -cne $Key -or
        -not [string]::IsNullOrEmpty([string]$Entry['label']) -or $Entry['locked'] -eq $true -or
        [string]::IsNullOrWhiteSpace([string]$Entry['content_type']) -or
        [string]$Entry['content_type'] -notmatch '^application/vnd\.microsoft\.appconfig\.ff\+json(?:;|$)' -or
        [string]::IsNullOrWhiteSpace([string]$Entry['value'])) {
        throw "Flag '$Key' is missing, locked, labelled, or has an invalid feature-flag content type."
    }
    if ($null -ne $Entry['tags'] -and $Entry['tags'] -isnot [System.Collections.IDictionary]) {
        throw "Flag '$Key' has invalid tags."
    }
    $tags = if ($null -eq $Entry['tags']) { @{} } else { $Entry['tags'] }
    foreach ($tag in @($tags.Keys)) {
        if ([string]::IsNullOrWhiteSpace([string]$tag) -or $tag -match '=' -or $tag -like '--*' -or
            $null -eq $tags[$tag] -or $tags[$tag] -isnot [string]) {
            throw "Flag '$Key' has a tag that cannot be safely preserved by Azure CLI."
        }
    }
    try { $value = $Entry['value'] | ConvertFrom-Json -AsHashtable -Depth 100 }
    catch { throw "Flag '$Key' is not valid feature-flag JSON." }
    if ($value -isnot [System.Collections.IDictionary] -or $value['id'] -cne $Key.Substring($prefix.Length) -or
        $value['enabled'] -isnot [bool]) {
        throw "Flag '$Key' has an unexpected id or enabled value."
    }
}

function Get-FlagEntry {
    param([string] $Key)
    $json = & az appconfig kv show --name $StoreName --key $Key --auth-mode login --only-show-errors --output json
    if ($LASTEXITCODE -ne 0 -or -not $json) { throw "Could not read feature flag '$Key'." }
    $entry = ($json -join "`n") | ConvertFrom-Json -AsHashtable -Depth 100
    Assert-FlagEntry $entry $Key
    return $entry
}

function Set-FlagEntry {
    param([System.Collections.IDictionary] $Entry)
    Assert-FlagEntry $Entry $Entry['key']
    $arguments = @(
        'appconfig', 'kv', 'set', '--name', $StoreName, '--key', $Entry['key'],
        '--value', $Entry['value'], '--content-type', $Entry['content_type']
    )
    if ($null -ne $Entry['description']) { $arguments += @('--description', [string]$Entry['description']) }
    $arguments += '--tags'
    $tags = if ($null -eq $Entry['tags']) { @{} } else { $Entry['tags'] }
    $tagArguments = @($tags.Keys | Sort-Object | ForEach-Object { "$_=$($tags[$_])" })
    if ($tagArguments.Count -eq 0) { $tagArguments = @('') }
    $arguments += $tagArguments
    $arguments += @('--auth-mode', 'login', '--yes', '--only-show-errors', '--output', 'none')
    & az @arguments
    if ($LASTEXITCODE -ne 0) { throw "Could not write feature flag '$($Entry['key'])'." }
}

switch ($Action) {
    'snapshot' {
        if (Test-Path -LiteralPath $SnapshotPath) { throw 'Snapshot already exists; choose a new path to avoid overwriting it.' }
        $flags = @($names | ForEach-Object { Get-FlagEntry "$prefix$_" })
        $parent = Split-Path -Parent $SnapshotPath
        if ($parent -and -not (Test-Path -LiteralPath $parent)) {
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
        }
        $snapshot = [ordered]@{
            schemaVersion = 1
            storeName = $StoreName
            capturedUtc = [DateTime]::UtcNow.ToString('o')
            flags = $flags
        }
        $snapshot | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $SnapshotPath -Encoding utf8 -NoNewline
        Write-Host "Saved three null-label feature flags to $SnapshotPath. Treat this artifact as operational configuration."
    }
    'restore' {
        if (-not (Test-Path -LiteralPath $SnapshotPath -PathType Leaf)) { throw 'Snapshot file does not exist on this agent.' }
        $snapshot = Get-Content -LiteralPath $SnapshotPath -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable -Depth 100
        if ($snapshot['schemaVersion'] -ne 1 -or $snapshot['storeName'] -ine $StoreName -or @($snapshot['flags']).Count -ne $names.Count) {
            throw 'Snapshot schema, store name, or flag count does not match this demo.'
        }
        $byKey = @{}
        foreach ($entry in $snapshot['flags']) {
            $key = [string]$entry['key']
            if ($key -cnotin @($names | ForEach-Object { "$prefix$_" }) -or $byKey.ContainsKey($key)) {
                throw 'Snapshot contains an unexpected or duplicate feature flag.'
            }
            Assert-FlagEntry $entry $key
            $byKey[$key] = $entry
        }
        foreach ($name in $names) { $null = Get-FlagEntry "$prefix$name" }
        foreach ($name in $names) { Set-FlagEntry $byKey["$prefix$name"] }
        Write-Host 'Restored the three null-label flags from the snapshot.'
    }
    { $_ -in @('toggle-banner', 'dark-launch') } {
        $name = if ($Action -eq 'toggle-banner') { 'BulkDiscountCalculator' } else { 'DarkLaunchRecommendations' }
        $entry = Get-FlagEntry "$prefix$name"
        $flag = $entry['value'] | ConvertFrom-Json -AsHashtable -Depth 100
        $flag['enabled'] = $TargetState -eq 'enabled'
        $entry['value'] = $flag | ConvertTo-Json -Depth 100 -Compress
        Set-FlagEntry $entry
        Write-Host "$name is $TargetState."
    }
    'promote-ring' {
        $entry = Get-FlagEntry "${prefix}ExpressCheckoutUI"
        $flag = $entry['value'] | ConvertFrom-Json -AsHashtable -Depth 100
        $conditions = $flag['conditions']
        $filters = if ($conditions -is [System.Collections.IDictionary]) { @($conditions['client_filters']) } else { @() }
        $targeting = @($filters | Where-Object { $_ -is [System.Collections.IDictionary] -and $_['name'] -eq 'Microsoft.Targeting' })
        if ($targeting.Count -ne 1 -or $targeting[0]['parameters'] -isnot [System.Collections.IDictionary] -or
            $targeting[0]['parameters']['Audience'] -isnot [System.Collections.IDictionary]) {
            throw 'ExpressCheckoutUI must have exactly one existing Microsoft.Targeting audience.'
        }
        $audience = $targeting[0]['parameters']['Audience']
        $users = @($audience['Users'] | Where-Object { $null -ne $_ })
        if ($users -notcontains 'beta') { $users += 'beta' }
        $groups = @($audience['Groups'] | Where-Object { $null -ne $_ })
        $betaGroups = @($groups | Where-Object { $_ -is [System.Collections.IDictionary] -and $_['Name'] -eq 'Beta' })
        if ($betaGroups.Count -gt 1) { throw 'Targeting contains duplicate Beta groups.' }
        if ($betaGroups.Count -eq 0) { $groups += @{ Name = 'Beta'; RolloutPercentage = 100 } }
        else { $betaGroups[0]['RolloutPercentage'] = 100 }
        $audience['Users'] = $users
        $audience['Groups'] = $groups
        $audience['DefaultRolloutPercentage'] = if ($Ring -eq 'Beta') { 0 } else { [int]$Ring }
        $flag['enabled'] = $true
        $entry['value'] = $flag | ConvertTo-Json -Depth 100 -Compress
        Set-FlagEntry $entry
        Write-Host "ExpressCheckoutUI ring: $Ring."
    }
}
