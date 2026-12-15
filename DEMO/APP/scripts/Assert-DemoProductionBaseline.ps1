#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$ResourceGroup,
    [Parameter(Mandatory)] [string]$AppName,
    [Parameter(Mandatory)] [string]$BaseUrl,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-fA-F]{40}$')] [string]$ExpectedSha,
    [Parameter(Mandatory)] [AllowEmptyString()] [string]$ExpectedVersion,
    [ValidateRange(1, 40)] [int]$RetryCount = 12,
    [ValidateRange(0, 60)] [int]$RetrySeconds = 5
)

$ErrorActionPreference = 'Stop'
foreach ($value in @($ResourceGroup, $AppName, $BaseUrl)) {
    if ([string]::IsNullOrWhiteSpace($value) -or $value -match '[<>\x00-\x1f]') {
        throw 'Set the resource group, web app and production URL.'
    }
}
try {
    & (Join-Path $PSScriptRoot 'Resolve-DemoVersion.ps1') -Version $ExpectedVersion | Out-Null
}
catch { throw "Invalid baseline version: $($_.Exception.Message)" }
$uri = $null
if (-not [Uri]::TryCreate($BaseUrl, [UriKind]::Absolute, [ref]$uri) -or
    $uri.Scheme -ne 'https' -or -not $uri.IsDefaultPort -or $uri.UserInfo -or
    $uri.Query -or $uri.Fragment -or $uri.AbsolutePath -ne '/') {
    throw 'Production URL must be an HTTPS origin without a path, query, credentials, or non-default port.'
}
$json = & az webapp show --resource-group $ResourceGroup --name $AppName `
    --query hostNames --only-show-errors --output json
if ($LASTEXITCODE -ne 0 -or -not $json) { throw 'Could not discover the production web app.' }
$hosts = @(($json -join "`n") | ConvertFrom-Json)
if ($uri.Host -notin $hosts) { throw 'Production hostname is not assigned to the selected web app.' }
& (Join-Path $PSScriptRoot 'Assert-DemoInfo.ps1') -BaseUrl $BaseUrl -ExpectedSha $ExpectedSha `
    -ExpectedVersion $ExpectedVersion -RetryCount $RetryCount -RetrySeconds $RetrySeconds
