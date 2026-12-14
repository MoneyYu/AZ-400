#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$sourceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd([IO.Path]::DirectorySeparatorChar)
$destinationRoot = [IO.Path]::GetFullPath($Destination).TrimEnd([IO.Path]::DirectorySeparatorChar)
$comparison = if ($IsWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }

function Assert-NoReparseAncestors([string] $Path) {
    $directory = [IO.DirectoryInfo]::new($Path)
    while ($null -ne $directory) {
        $item = Get-Item -LiteralPath $directory.FullName -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Source and destination paths cannot contain symbolic links or reparse points.'
        }
        $directory = $directory.Parent
    }
}

Assert-NoReparseAncestors $sourceRoot
Assert-NoReparseAncestors $destinationRoot
if ($destinationRoot.Equals($sourceRoot, $comparison) -or
    $destinationRoot.StartsWith($sourceRoot + [IO.Path]::DirectorySeparatorChar, $comparison)) {
    throw 'Destination must be outside the eShop source tree.'
}
if (Test-Path -LiteralPath $destinationRoot) {
    $directory = Get-Item -LiteralPath $destinationRoot -Force
    if (-not $directory.PSIsContainer -or ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Destination must be an ordinary empty directory.'
    }
    if (@(Get-ChildItem -LiteralPath $destinationRoot -Force).Count -ne 0) {
        throw 'Destination must be empty; source and destination were not changed.'
    }
}

$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = 'git'
$start.WorkingDirectory = $sourceRoot
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($arg in @('ls-files', '--cached', '--others', '--exclude-standard', '-z', '--', '.')) {
    $start.ArgumentList.Add($arg)
}
$git = [Diagnostics.Process]::Start($start)
try {
    $output = $git.StandardOutput.ReadToEnd()
    $errorText = $git.StandardError.ReadToEnd()
    $git.WaitForExit()
    if ($git.ExitCode -ne 0) { throw "Cannot enumerate eShop files with git: $errorText" }
}
finally { $git.Dispose() }

$files = [Collections.Generic.List[object]]::new()
foreach ($relative in ($output -split "`0" | Where-Object { $_ })) {
    $segments = $relative -split '[/\\]'
    if (@($segments | Where-Object { $_ -in @('bin', 'obj', 'dist', 'App_Data', '.git', '.terraform') }).Count -gt 0) {
        continue
    }
    if ($segments[-1] -match '\.tfstate($|\.)' -or $segments[-1] -match '\.tfvars(\.json)?$') {
        continue
    }
    $source = [IO.Path]::GetFullPath((Join-Path $sourceRoot ($relative -replace '/', [IO.Path]::DirectorySeparatorChar)))
    if (-not $source.StartsWith($sourceRoot + [IO.Path]::DirectorySeparatorChar, $comparison)) {
        throw "Git returned a path outside the source tree: $relative"
    }
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "An allowlisted source file is missing: $relative"
    }
    $item = Get-Item -LiteralPath $source -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Symbolic links are not exported: $relative"
    }
    if ($segments.Count -ge 3 -and $segments[0] -ieq 'infra' -and $segments[1] -ieq 'bicep' -and
        $segments[-1] -match '\.json$') {
        $isParameters = $segments[-1] -match '\.(parameters|params)\.json$'
        $isGenerated = Test-Path -LiteralPath ([IO.Path]::ChangeExtension($source, '.bicep')) -PathType Leaf
        if (-not $isParameters) {
            try {
                $json = Get-Content -LiteralPath $source -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
                $schema = if ($json -is [Collections.IDictionary]) { [string]$json['$schema'] } else { '' }
                $isParameters = $schema -match '(^|/)deploymentParameters\.json#?$'
                if (-not $isParameters -and $json -is [Collections.IDictionary] -and
                    $json['metadata'] -is [Collections.IDictionary]) {
                    $generator = $json['metadata']['_generator']
                    $isGenerated = $isGenerated -or
                        ($generator -is [Collections.IDictionary] -and $generator['name'] -ieq 'bicep')
                }
            }
            catch { }
        }
        if ($isGenerated -and -not $isParameters) { continue }
    }
    $files.Add([pscustomobject]@{ Relative = $relative; Source = $source })
}
if ($files.Count -eq 0) { throw 'No tracked or nonignored eShop files were found.' }

New-Item -ItemType Directory -Path $destinationRoot -Force | Out-Null
foreach ($file in $files) {
    $target = Join-Path $destinationRoot ($file.Relative -replace '/', [IO.Path]::DirectorySeparatorChar)
    $parent = Split-Path -Parent $target
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    if ($file.Relative -in @('README.md', 'README.zh-TW.md')) {
        $text = Get-Content -LiteralPath $file.Source -Raw -Encoding utf8
        $text = [regex]::Replace($text, '(?i)\.\\DEMO\\ESHOP(?![A-Za-z0-9._-])', '.')
        [IO.File]::WriteAllText($target, $text, [Text.UTF8Encoding]::new($false))
    }
    else {
        Copy-Item -LiteralPath $file.Source -Destination $target
    }
}
Write-Host "Exported $($files.Count) eShop files to $destinationRoot; source was not modified."
