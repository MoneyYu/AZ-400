#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [AllowEmptyString()]
    [string]$Path,

    [Parameter(DontShow)]
    [scriptblock]$WritableProbe,

    [Parameter(DontShow)]
    [scriptblock]$OwnerProbe,

    [Parameter(DontShow)]
    [scriptblock]$TreeProbe
)

$ErrorActionPreference = 'Stop'
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}
if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.Path]::IsPathFullyQualified($Path)) {
    throw 'The extension directory must be an absolute path.'
}
if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
    throw 'The extension directory must already exist.'
}
if (Test-Path -LiteralPath (Join-Path $Path '.disabled-dev-sources')) {
    throw 'The reserved development extension source must not exist.'
}
$probeCount = @(@($WritableProbe, $OwnerProbe, $TreeProbe) | Where-Object { $null -ne $_ }).Count
if ($probeCount -ne 0 -and $probeCount -ne 3) {
    throw 'All trust probes must be supplied together.'
}
if ($probeCount -eq 0) {
    if (-not $IsLinux -or -not (Test-Path -LiteralPath '/usr/bin/test' -PathType Leaf) -or
        -not (Test-Path -LiteralPath '/usr/bin/find' -PathType Leaf) -or
        -not (Test-Path -LiteralPath '/usr/bin/id' -PathType Leaf)) {
        throw 'Trusted extension validation requires Linux with /usr/bin/test, /usr/bin/id, and GNU find.'
    }
    $uidResult = @(& /usr/bin/id -u)
    if ($LASTEXITCODE -ne 0 -or $uidResult.Count -ne 1 -or $uidResult[0] -notmatch '^[0-9]+$') {
        throw 'Could not determine the effective agent user ID.'
    }
    $agentUid = [string]$uidResult[0]
    $WritableProbe = {
        param($itemPath)
        & /usr/bin/test -w $itemPath
        if ($LASTEXITCODE -eq 0) { return $true }
        if ($LASTEXITCODE -eq 1) { return $false }
        throw 'Could not determine whether an extension path is writable.'
    }
    $OwnerProbe = {
        param($itemPath)
        $owned = & /usr/bin/find -P $itemPath -maxdepth 0 -uid $agentUid -print -quit
        if ($LASTEXITCODE -ne 0) { throw 'Could not determine whether an extension path is agent-owned.' }
        return [bool]$owned
    }
    $TreeProbe = {
        param($directory)
        $unsafe = & /usr/bin/find -P $directory '(' -type l -o -writable -o -uid $agentUid ')' -print -quit
        if ($LASTEXITCODE -ne 0) { throw 'Could not inspect the complete extension directory.' }
        return $unsafe
    }
}

$directory = Get-Item -LiteralPath $Path -Force
$item = $directory
while ($null -ne $item) {
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Extension directory or ancestor is a link: $($item.FullName)"
    }
    $writable = & $WritableProbe $item.FullName
    if ($writable -isnot [bool]) { throw 'Writable-path check returned an invalid result.' }
    if ($writable) { throw "Extension directory or ancestor is writable by the agent: $($item.FullName)" }
    $owned = & $OwnerProbe $item.FullName
    if ($owned -isnot [bool]) { throw 'Owner-path check returned an invalid result.' }
    if ($owned) { throw "Extension directory or ancestor is owned by the agent: $($item.FullName)" }
    $item = $item.Parent
}
$unsafe = & $TreeProbe $directory.FullName
if ($unsafe) { throw "Extension directory contains an agent-writable or agent-owned item or link: $unsafe" }
Write-Host "Verified extension directory and ancestors are not writable or owned by the agent: $($directory.FullName)"
