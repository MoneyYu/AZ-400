#Requires -Version 7.0
<#
.SYNOPSIS
  Verify the exact deployed source SHA and, when provided, semantic app version.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BaseUrl,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{40}$')]
    [string]$ExpectedSha,

    [string]$ExpectedVersion,

    [ValidateRange(1, 40)]
    [int]$RetryCount = 12,

    [ValidateRange(0, 60)]
    [int]$RetrySeconds = 5
)

$ErrorActionPreference = 'Stop'
$uri = $null
if ($BaseUrl -match '[<>]' -or -not [Uri]::TryCreate($BaseUrl, [UriKind]::Absolute, [ref]$uri) -or
    $uri.Scheme -notin @('http', 'https')) {
    throw 'Set BaseUrl to an HTTP(S) app endpoint.'
}
$lastError = ''
for ($attempt = 1; $attempt -le $RetryCount; $attempt++) {
    try {
        $info = Invoke-RestMethod -Uri "$($BaseUrl.TrimEnd('/'))/api/info?x-ms-routing-name=self" -TimeoutSec 20
        if ([string]$info.gitSha -ine $ExpectedSha) {
            throw "Expected full SHA $ExpectedSha, received '$($info.gitSha)'."
        }
        if (-not [string]::IsNullOrWhiteSpace($ExpectedVersion) -and [string]$info.version -cne $ExpectedVersion) {
            throw "Expected version $ExpectedVersion, received '$($info.version)'."
        }
        Write-Host "Verified version=$($info.version) SHA=$($info.gitSha) slot=$($info.slotRole)"
        return $info
    }
    catch {
        $lastError = $_.Exception.Message
        if ($attempt -lt $RetryCount -and $RetrySeconds -gt 0) { Start-Sleep -Seconds $RetrySeconds }
    }
}
throw "Application identity verification failed at $BaseUrl after $RetryCount attempt(s): $lastError"
