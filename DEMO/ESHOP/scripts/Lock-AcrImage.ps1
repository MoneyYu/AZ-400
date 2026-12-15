[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $RegistryName,
    [Parameter(Mandatory)] [string] $Repository,
    [Parameter(Mandatory)] [string] $SourceSha,
    [Parameter(Mandatory)] [string] $ExpectedDigest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}
if ($RegistryName -notmatch '^[A-Za-z0-9]{5,50}$' -or
    $Repository -notmatch '^[a-z0-9]+(?:[._/-][a-z0-9]+)*$' -or
    $SourceSha -notmatch '^[0-9a-fA-F]{40}$' -or $ExpectedDigest -notmatch '^sha256:[0-9a-f]{64}$') {
    throw 'Supply a valid registry, repository, full source SHA, and SHA-256 manifest digest.'
}

function Protect-ImageReference([string] $Image) {
    & az acr repository update --name $RegistryName --image $Image `
        --write-enabled false --delete-enabled false --only-show-errors --output none
    if ($LASTEXITCODE -ne 0) { throw "Could not lock image reference '$Image'." }
    $json = & az acr repository show --name $RegistryName --image $Image --only-show-errors --output json
    if ($LASTEXITCODE -ne 0 -or -not $json) { throw "Could not verify image reference '$Image'." }
    $metadata = ($json -join "`n") | ConvertFrom-Json -AsHashtable
    $attributes = $metadata['changeableAttributes']
    if ($metadata['digest'] -cne $ExpectedDigest -or $attributes -isnot [System.Collections.IDictionary] -or
        $attributes['writeEnabled'] -ne $false -or $attributes['deleteEnabled'] -ne $false) {
        throw "Image reference '$Image' moved or its lock could not be verified; inspect the registry before retrying."
    }
}

Protect-ImageReference "${Repository}:$SourceSha"
Protect-ImageReference "$Repository@$ExpectedDigest"
Write-Host "Locked and verified SHA tag $SourceSha and manifest $ExpectedDigest."
