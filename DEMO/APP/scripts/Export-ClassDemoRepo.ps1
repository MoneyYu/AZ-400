#Requires -Version 7.0
<#
.SYNOPSIS
  Copy an allowlisted classroom repo to an empty destination without modifying the source.

.DESCRIPTION
  Allowlist is tracked files plus non-ignored untracked files under DEMO/APP and TERRAFORM,
  plus root .gitignore and .gitattributes. DEMO/APP copies of those two files win.
  Mapping: workflows-github -> .github/workflows, github-meta -> .github, other DEMO/APP
  paths move to the destination root. Active TERRAFORM/ is included.
  Excludes legacy, Terraform state, tfvars, and bin/obj/dist/App_Data. A non-empty
  destination throws before any copy.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Destination
)

$ErrorActionPreference = 'Stop'

function Get-CourseRoot {
    $candidate = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
    if (Test-Path -LiteralPath (Join-Path $candidate 'DEMO\APP')) {
        return $candidate
    }
    throw "Run this script from the course repo (DEMO\APP\scripts). Source was not modified."
}

function ConvertTo-RepoRelative {
    param([string]$RelativePath)
    # Do not use TrimStart('./'): that treats the argument as a character set and strips ".gitignore".
    return (($RelativePath -replace '\\', '/') -replace '^\./', '').TrimStart('/')
}

function Test-ExcludedPath {
    param([string]$RelativePath)
    $norm = ConvertTo-RepoRelative $RelativePath
    if ($norm -match '(^|/)legacy(/|$)') { return $true }
    foreach ($segment in ($norm -split '/')) {
        if ($segment -in @('bin', 'obj', 'dist', 'App_Data', '.terraform')) { return $true }
    }
    $leaf = Split-Path -Path $norm -Leaf
    if ($leaf -like '*.tfstate' -or $leaf -like '*.tfstate.*' -or $leaf -like '*.tfvars' -or $leaf -like '*.tfvars.json' -or $leaf -like '*.auto.tfvars') {
        return $true
    }
    return $false
}

function Get-DestinationRelative {
    param([string]$RelativePath)
    $norm = ConvertTo-RepoRelative $RelativePath
    if ($norm -in @('docs/demo-environment.md', 'docs/demo-environment.zh-TW.md')) { return $norm }
    if ($norm -in @('.gitignore', '.gitattributes')) { return $norm }
    if ($norm.StartsWith('TERRAFORM/')) { return $norm }
    if ($norm.StartsWith('DEMO/APP/')) {
        $rest = $norm.Substring('DEMO/APP/'.Length)
        if ($rest -in @('.gitignore', '.gitattributes')) { return $rest }
        if ($rest.StartsWith('workflows-github/')) {
            return '.github/workflows/' + $rest.Substring('workflows-github/'.Length)
        }
        if ($rest.StartsWith('github-meta/')) {
            return '.github/' + $rest.Substring('github-meta/'.Length)
        }
        return $rest
    }
    return $null
}

$courseRoot = Get-CourseRoot
$destFull = [System.IO.Path]::GetFullPath($Destination)
$sourceApp = [System.IO.Path]::GetFullPath((Join-Path $courseRoot 'DEMO\APP'))
$sourceTf = [System.IO.Path]::GetFullPath((Join-Path $courseRoot 'TERRAFORM'))
foreach ($blocked in @($courseRoot, $sourceApp, $sourceTf)) {
    if ($destFull.Equals($blocked, [StringComparison]::OrdinalIgnoreCase) -or
        $destFull.StartsWith($blocked + [System.IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Destination must not be the course repo, DEMO\APP, or TERRAFORM. Source was not modified."
    }
}

if (Test-Path -LiteralPath $destFull) {
    $existing = @(Get-ChildItem -Force -LiteralPath $destFull | Where-Object { $_.Name -notin @('.', '..') })
    if ($existing.Count -gt 0) {
        throw "Destination is not empty ($($existing.Count) item(s)): $destFull. Export aborted. Source was not modified."
    }
}
else {
    New-Item -ItemType Directory -Path $destFull | Out-Null
}

Push-Location $courseRoot
try {
    $listed = @(& git ls-files -- "DEMO/APP" "TERRAFORM" "docs/demo-environment.md" "docs/demo-environment.zh-TW.md" ".gitignore" ".gitattributes")
    if ($LASTEXITCODE -ne 0) { throw "git ls-files failed (exit $LASTEXITCODE). Source was not modified." }
    $untracked = @(& git ls-files --others --exclude-standard -- "DEMO/APP" "TERRAFORM" "docs/demo-environment.md" "docs/demo-environment.zh-TW.md" ".gitignore" ".gitattributes")
    if ($LASTEXITCODE -ne 0) { throw "git ls-files --others failed (exit $LASTEXITCODE). Source was not modified." }
}
finally {
    Pop-Location
}

$mapped = foreach ($relative in (@($listed) + @($untracked) | Where-Object { $_ } | Select-Object -Unique)) {
    if (Test-ExcludedPath $relative) { continue }
    $destRel = Get-DestinationRelative $relative
    if (-not $destRel) { continue }
    [pscustomobject]@{ SourceRel = ($relative -replace '\\', '/'); DestRel = $destRel }
}

$chosen = foreach ($group in ($mapped | Group-Object DestRel)) {
    $fromApp = $group.Group | Where-Object { $_.SourceRel -like 'DEMO/APP/*' } | Select-Object -First 1
    if ($fromApp) { $fromApp } else { $group.Group | Select-Object -First 1 }
}

if (-not $chosen) {
    throw "Allowlist produced no files. Source was not modified."
}

$copied = 0
foreach ($item in $chosen) {
    $source = Join-Path $courseRoot ($item.SourceRel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Allowlisted file is missing, export stopped before completing: $source"
    }
    $target = Join-Path $destFull ($item.DestRel -replace '/', '\')
    $parent = Split-Path -Parent $target
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    if ($item.SourceRel -like 'DEMO/APP/README*' -and $item.DestRel -like 'README*') {
        $content = Get-Content -LiteralPath $source -Raw -Encoding utf8
        $content = $content.Replace('..\..\docs\demo-environment.md', 'docs\demo-environment.md')
        $content = $content.Replace('..\..\docs\demo-environment.zh-TW.md', 'docs\demo-environment.zh-TW.md')
        $content | Set-Content -LiteralPath $target -Encoding utf8
    }
    else {
        Copy-Item -LiteralPath $source -Destination $target -Force
    }
    $copied++
}

Write-Host "Exported $copied file(s) to $destFull"
Write-Host "Source was not modified."
