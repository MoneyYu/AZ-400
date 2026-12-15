#Requires -Version 7.0

function Invoke-ReadyGatedSwap {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)] $Probe,
        [Parameter(Mandatory)][string] $ReadyFile,
        [Parameter(Mandatory)][scriptblock] $Swap,
        [ValidateRange(0, 600)][int] $TimeoutSeconds = 60
    )

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while (-not (Test-Path -LiteralPath $ReadyFile) -and
        $Probe.State -eq 'Running' -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }
    if (-not (Test-Path -LiteralPath $ReadyFile) -or $Probe.State -ne 'Running') {
        throw 'The traffic probe did not become ready; no swap was attempted.'
    }
    & $Swap
}
