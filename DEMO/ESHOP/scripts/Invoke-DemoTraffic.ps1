#Requires -Version 7.0
<#
.SYNOPSIS
  Send cookieless requests and print a live slot / version / gitSha histogram.

.DESCRIPTION
  Hit the production hostname (not a slot hostname) when demonstrating traffic routing.
  Cookies are disabled, so ARRAffinity cannot stick. By default the five read endpoints
  are sampled in turn; non-info probes make a separate identity request, which can
  reach another instance. Use -Path /api/info for strict per-response rollout checks.
  Stop with -DurationSeconds, -MaxRequests, or both (whichever comes first).
  -FailUnderPercent exits non-zero when the validated 2xx/3xx rate is below the threshold.
  -ReadyFile and -StopFile coordinate a bounded, same-job probe around a slot swap.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BaseUrl,

    [string]$Path = '',

    [int]$DurationSeconds = 0,

    [int]$MaxRequests = 0,

    [ValidateRange(0, 5000)]
    [int]$IntervalMilliseconds = 200,

    [ValidateRange(0, 100)]
    [int]$FailUnderPercent = 0,

    [string[]]$ExpectedSlots = @(),

    [string[]]$ExpectedVersions = @(),

    [string[]]$ExpectedShas = @(),

    [switch]$RequireExactSha,

    [hashtable]$ExpectedVersionBySha = @{},

    [string[]]$ExpectedRevisions = @(),

    [string]$RequireSlot,

    [ValidateRange(1, 10000)]
    [int]$MinRequiredSlotRequests = 1,

    [string]$RequireSha,

    [ValidateRange(1, 10000)]
    [int]$MinRequiredShaRequests = 1,

    [string]$ReadyFile,

    [string]$StopFile
)

$ErrorActionPreference = 'Stop'
if ($DurationSeconds -le 0 -and $MaxRequests -le 0) {
    throw "Set -DurationSeconds or -MaxRequests so the demo cannot run forever."
}
if ($DurationSeconds -lt 0 -or $MaxRequests -lt 0) {
    throw "Bounds must be zero or positive."
}
if ($RequireExactSha -and $ExpectedShas.Count -eq 0) {
    throw '-RequireExactSha needs at least one expected SHA.'
}
$mappedShas = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($key in $ExpectedVersionBySha.Keys) {
    if ([string]$key -notmatch '^[0-9a-fA-F]{40}$' -or
        [string]::IsNullOrWhiteSpace([string]$ExpectedVersionBySha[$key]) -or
        -not $mappedShas.Add([string]$key)) {
        throw 'ExpectedVersionBySha requires unique full SHAs and nonempty versions.'
    }
}
if ($ReadyFile -and $StopFile -and $ReadyFile -eq $StopFile) {
    throw 'ReadyFile and StopFile must be different paths.'
}

$base = $BaseUrl.TrimEnd('/')
if ($base -notmatch '^https?://') { $base = "https://$base" }
$paths = if ($Path) {
    if (-not $Path.StartsWith('/')) { $Path = "/$Path" }
    @($Path)
} else {
    @('/health/live', '/health/ready', '/api/info', '/api/catalog', '/api/orders')
}

function Get-Prop {
    param($Object, [string[]]$Names)
    if ($null -eq $Object) { return $null }
    foreach ($name in $Names) {
        $prop = $Object.PSObject.Properties | Where-Object { $_.Name -eq $name } | Select-Object -First 1
        if ($prop -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) { return [string]$prop.Value }
    }
    return $null
}

function Test-RevisionMatch {
    param(
        [string]$Slot,
        [string]$Version,
        [string]$Sha,
        [string]$ExpectedRevision
    )

    $parts = $ExpectedRevision -split '\|', 3
    if ($parts.Count -ne 3) { return $false }
    return $Slot -eq $parts[0] -and
        $Version -eq $parts[1] -and (
            $Sha.Equals($parts[2], [StringComparison]::OrdinalIgnoreCase) -or
            $Sha.StartsWith($parts[2], [StringComparison]::OrdinalIgnoreCase) -or
            $parts[2].StartsWith($Sha, [StringComparison]::OrdinalIgnoreCase)
        )
}

function Write-Histogram {
    param($Counts, [int]$Total, [int]$Healthy, [int]$Failed)
    Write-Host ""
    Write-Host "slot / version / gitSha"
    $ordered = $Counts.Keys | Sort-Object
    foreach ($key in $ordered) {
        $count = [int]$Counts[$key]
        $pct = if ($Total -gt 0) { 100.0 * $count / $Total } else { 0 }
        $bars = [Math]::Min(24, [int][Math]::Round(24 * $count / [Math]::Max($Total, 1)))
        Write-Host ("  {0,-48} {1,4} {2,6:N1}% {3}" -f $key, $count, $pct, ('#' * $bars))
    }
    $rate = if ($Total -gt 0) { 100.0 * $Healthy / $Total } else { 0 }
    Write-Host ("Zero-downtime success: {0:N1}% ({1}/{2} successful, {3} failed)" -f $rate, $Healthy, $Total, $Failed)
    Write-Host ("Error rate: {0:N1}%" -f (100.0 - $rate))
}

$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseCookies = $false
$handler.AllowAutoRedirect = $true
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(15)
$client.DefaultRequestHeaders.TryAddWithoutValidation('Cache-Control', 'no-cache') | Out-Null
$client.DefaultRequestHeaders.TryAddWithoutValidation('Pragma', 'no-cache') | Out-Null

$counts = @{}
$requiredSlotCount = 0
$requiredShaCount = 0
$identityMismatches = 0
$total = 0
$healthy = 0
$failed = 0
$started = Get-Date
try {
    while ($true) {
        if ($MaxRequests -gt 0 -and $total -ge $MaxRequests) { break }
        if ($DurationSeconds -gt 0 -and ((Get-Date) - $started).TotalSeconds -ge $DurationSeconds) { break }
        if ($StopFile -and (Test-Path -LiteralPath $StopFile)) { break }

        $total++
        $probePath = $paths[($total - 1) % $paths.Count]
        $uri = "{0}{1}{2}n={3}" -f $base, $probePath, $(if ($probePath.Contains('?')) { '&' } else { '?' }), $total
        $status = 0
        $infoStatus = 0
        $metadataValid = $false
        $slot = 'unknown'
        $version = 'unknown'
        $sha = 'unknown'
        try {
            $response = $client.GetAsync($uri).GetAwaiter().GetResult()
            $status = [int]$response.StatusCode
            $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $response.Dispose()
            if (($probePath -split '\?', 2)[0] -ne '/api/info') {
                $infoResponse = $client.GetAsync("$base/api/info?n=$total").GetAwaiter().GetResult()
                $infoStatus = [int]$infoResponse.StatusCode
                $text = $infoResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $infoResponse.Dispose()
            }
            else { $infoStatus = $status }
            try {
                if ($text.TrimStart().StartsWith('{')) {
                    $info = $text | ConvertFrom-Json
                    $slot = (Get-Prop $info @('slot', 'slotRole', 'slotName', 'role'))
                    if (-not $slot) { $slot = 'unknown' }
                    $version = (Get-Prop $info @('version', 'appVersion', 'informationalVersion'))
                    if (-not $version) { $version = 'unknown' }
                    $sha = (Get-Prop $info @('gitSha', 'gitSHA', 'commitSha', 'sha', 'sourceRevisionId'))
                    if (-not $sha) { $sha = 'unknown' }
                    $metadataValid = $slot -ne 'unknown' -and $version -ne 'unknown' -and $sha -ne 'unknown'
                    if ($ExpectedSlots.Count -gt 0 -and $slot -notin $ExpectedSlots) { $metadataValid = $false }
                    if ($ExpectedVersions.Count -gt 0 -and $version -notin $ExpectedVersions) { $metadataValid = $false }
                    if ($ExpectedShas.Count -gt 0) {
                        $metadataValid = $metadataValid -and [bool](
                            $ExpectedShas | Where-Object {
                                $sha.Equals($_, [StringComparison]::OrdinalIgnoreCase) -or
                                (-not $RequireExactSha -and (
                                    $sha.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) -or
                                    $_.StartsWith($sha, [StringComparison]::OrdinalIgnoreCase)
                                ))
                            } | Select-Object -First 1
                        )
                    }
                    if ($ExpectedVersionBySha.Count -gt 0) {
                        $matchingKeys = @($ExpectedVersionBySha.Keys | Where-Object { [string]$_ -ieq $sha })
                        if ($matchingKeys.Count -ne 1 -or
                            $version -cne [string]$ExpectedVersionBySha[$matchingKeys[0]]) {
                            $metadataValid = $false
                            $identityMismatches++
                        }
                    }
                    if ($ExpectedRevisions.Count -gt 0) {
                        $metadataValid = $metadataValid -and [bool](
                            $ExpectedRevisions |
                                Where-Object { Test-RevisionMatch -Slot $slot -Version $version -Sha $sha -ExpectedRevision $_ } |
                                Select-Object -First 1
                        )
                    }
                }
                else {
                    if ($text -match 'slot[=: ]+([A-Za-z0-9_-]+)') { $slot = $Matches[1] }
                    if ($text -match 'version[=: ]+([0-9A-Za-z\.\-+]+)') { $version = $Matches[1] }
                    if ($text -match 'sha[=: ]+([0-9a-fA-F]{7,40})') { $sha = $Matches[1] }
                }
            }
            catch {
                $slot = 'unparsed'
            }
            if ($status -ge 200 -and $status -lt 400 -and $infoStatus -ge 200 -and $infoStatus -lt 400 -and $metadataValid) {
                $healthy++
                if ($ReadyFile -and -not (Test-Path -LiteralPath $ReadyFile)) {
                    [IO.File]::WriteAllText($ReadyFile, 'ready')
                }
                if (-not [string]::IsNullOrWhiteSpace($RequireSlot) -and $slot -eq $RequireSlot) {
                    $requiredSlotCount++
                }
                if (-not [string]::IsNullOrWhiteSpace($RequireSha) -and $sha -ieq $RequireSha) {
                    $requiredShaCount++
                }
            }
            else {
                $failed++
            }
        }
        catch {
            $failed++
            $status = 0
            $slot = 'error'
        }
        $shortSha = if ($sha.Length -gt 7) { $sha.Substring(0, 7) } else { $sha }
        $key = "slot=$slot version=$version sha=$shortSha"
        if (-not $counts.ContainsKey($key)) { $counts[$key] = 0 }
        $counts[$key] = [int]$counts[$key] + 1
        Write-Host ("#{0} {1} HTTP {2} {3}" -f $total, $probePath, $status, $key)
        if ($total % 10 -eq 0) { Write-Histogram -Counts $counts -Total $total -Healthy $healthy -Failed $failed }
        if ($IntervalMilliseconds -gt 0) { Start-Sleep -Milliseconds $IntervalMilliseconds }
    }
}
finally {
    $client.Dispose()
    $handler.Dispose()
}

Write-Histogram -Counts $counts -Total $total -Healthy $healthy -Failed $failed
if ($total -eq 0) { throw "No requests were sent." }
$rate = 100.0 * $healthy / $total
if ($identityMismatches -gt 0) {
    throw "Observed $identityMismatches response(s) with an unexpected version/SHA identity."
}
if (-not [string]::IsNullOrWhiteSpace($RequireSlot) -and $requiredSlotCount -lt $MinRequiredSlotRequests) {
    throw "Required slot '$RequireSlot' was observed $requiredSlotCount time(s); expected at least $MinRequiredSlotRequests valid response(s)."
}
if (-not [string]::IsNullOrWhiteSpace($RequireSha) -and $requiredShaCount -lt $MinRequiredShaRequests) {
    throw "Required SHA '$RequireSha' was observed $requiredShaCount time(s); expected at least $MinRequiredShaRequests valid response(s)."
}
if ($FailUnderPercent -gt 0 -and $rate -lt $FailUnderPercent) {
    throw "Zero-downtime success ${rate}% is below $FailUnderPercent%."
}
