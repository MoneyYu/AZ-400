#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Workspace
)

$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathFullyQualified($Workspace) -or
    -not (Test-Path -LiteralPath $Workspace -PathType Container)) {
    throw 'Pipeline workspace must be an existing absolute directory.'
}
$ciBuild = Join-Path $Workspace 'ciBuild'
$drop = Join-Path $ciBuild 'drop'
foreach ($path in @($ciBuild, $drop)) {
    if (Test-Path -LiteralPath $path) {
        $item = Get-Item -LiteralPath $path -Force
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing to clean a linked CI artifact path: $path"
        }
    }
}
if (Test-Path -LiteralPath $drop) {
    Remove-Item -LiteralPath $drop -Recurse -Force
}
