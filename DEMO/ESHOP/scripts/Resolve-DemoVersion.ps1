#Requires -Version 7.0
<#
.SYNOPSIS
  Resolve the shared application and package version without changing its identity.
.DESCRIPTION
  Version is normalized SemVer without build metadata: the application reserves the
  informational-version metadata for the full source SHA. Auto resolves to 1.1.BuildId.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [AllowEmptyString()]
    [string]$Version,

    [AllowEmptyString()]
    [string]$BuildId = ''
)

$ErrorActionPreference = 'Stop'
if ($Version -ieq 'auto') {
    if ($BuildId -notmatch '^(0|[1-9][0-9]*)$') {
        throw 'Auto versioning requires a nonnegative, normalized numeric Build ID.'
    }
    $Version = "1.1.$BuildId"
}

$pattern = '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$'
if ($Version -cnotmatch $pattern) {
    throw 'Use normalized major.minor.patch[-prerelease] without +build metadata.'
}
$components = @($Matches[1], $Matches[2], $Matches[3])
$prerelease = $Matches[4]
$requiresOverride = $false
foreach ($component in $components) {
    $number = 0
    if (-not [int]::TryParse($component, [ref]$number)) {
        throw 'Each numeric version component must fit in a signed 32-bit integer.'
    }
    if ($number -gt 65534) { $requiresOverride = $true }
}
if ($prerelease) {
    foreach ($identifier in ($prerelease -split '\.')) {
        if ($identifier -cmatch '^0[0-9]+$') {
            throw 'Numeric prerelease identifiers cannot have leading zeros.'
        }
    }
}

[pscustomobject]@{
    Version = $Version
    RequiresAssemblyVersionOverride = $requiresOverride
}
