#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$FilePath,

    [string[]]$Arguments = @(),

    [Parameter(Mandatory)]
    [ValidateRange(1, 120000)]
    [int]$TimeoutMilliseconds
)

$ErrorActionPreference = 'Stop'
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $FilePath
$start.UseShellExecute = $false
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
$process = [Diagnostics.Process]::new()
$process.StartInfo = $start
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    if (-not $process.Start()) { throw 'Could not start the native command.' }
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $remaining = [Math]::Max(1, $TimeoutMilliseconds - [int]$clock.ElapsedMilliseconds)
    if (-not $process.WaitForExit($remaining)) {
        $ids = [Collections.Generic.List[int]]::new()
        $ids.Add($process.Id)
        if ($IsLinux) {
            for ($index = 0; $index -lt $ids.Count; $index++) {
                try {
                    foreach ($task in [IO.Directory]::EnumerateDirectories("/proc/$($ids[$index])/task")) {
                        $children = [IO.File]::ReadAllText((Join-Path $task 'children'))
                        foreach ($child in ($children -split '\s+')) {
                            $childId = 0
                            if ([int]::TryParse($child, [ref]$childId) -and -not $ids.Contains($childId)) {
                                $ids.Add($childId)
                            }
                        }
                    }
                }
                catch [IO.IOException] { }
                catch [UnauthorizedAccessException] { }
            }
        }
        foreach ($id in $ids) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
        throw "Native command timed out after $TimeoutMilliseconds ms; a submitted remote operation may still complete."
    }
    $remaining = [Math]::Max(1, $TimeoutMilliseconds - [int]$clock.ElapsedMilliseconds)
    if (-not $stdout.Wait($remaining)) { throw 'Native command output timed out.' }
    $remaining = [Math]::Max(1, $TimeoutMilliseconds - [int]$clock.ElapsedMilliseconds)
    if (-not $stderr.Wait($remaining)) { throw 'Native command error output timed out.' }
    [pscustomobject]@{
        ExitCode = $process.ExitCode
        StandardOutput = $stdout.Result
    }
}
finally {
    $process.Dispose()
}
