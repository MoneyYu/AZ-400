#Requires -Version 7.0

[CmdletBinding()]
param(
    [ValidateSet('WSLC', 'Docker', 'ACI', 'WindowsSandbox')]
    [string]$Carrier = 'WSLC',

    [string]$ContainerId,
    [string]$ContainerName,
    [string]$ResourceGroup,
    [string]$ContainerGroupName,
    [switch]$DryRun
)

$wslc = 'C:\Program Files\WSL\wslc.exe'

function Quote-Argument {
    param([AllowEmptyString()][string]$Value)

    if ($Value -match '[\s"]') {
        return '"' + $Value.Replace('"', '\"') + '"'
    }
    $Value
}

switch ($Carrier) {
    'WSLC' {
        $target = if (-not [string]::IsNullOrWhiteSpace($ContainerId)) { $ContainerId } else { $ContainerName }
        if ([string]::IsNullOrWhiteSpace($target)) {
            throw '-Carrier WSLC requires -ContainerId or -ContainerName.'
        }
        $command = (@($wslc, 'container', 'stop', $target) | ForEach-Object { Quote-Argument $_ }) -join ' '
        if (-not $DryRun) {
            if (-not (Test-Path -LiteralPath $wslc)) {
                throw "WSLC was not found at '$wslc'."
            }
            & $wslc container stop $target
            if ($LASTEXITCODE -ne 0) {
                throw "WSLC container stop failed with exit code $LASTEXITCODE."
            }
        }
    }
    'Docker' {
        $target = if (-not [string]::IsNullOrWhiteSpace($ContainerId)) { $ContainerId } else { $ContainerName }
        if ([string]::IsNullOrWhiteSpace($target)) {
            throw '-Carrier Docker requires -ContainerId or -ContainerName.'
        }
        $command = "docker stop $(Quote-Argument $target)"
        if (-not $DryRun) {
            $docker = (Get-Command docker -ErrorAction Stop).Source
            & $docker stop $target
            if ($LASTEXITCODE -ne 0) {
                throw "Docker container stop failed with exit code $LASTEXITCODE."
            }
        }
    }
    'ACI' {
        if ([string]::IsNullOrWhiteSpace($ResourceGroup) -or
            [string]::IsNullOrWhiteSpace($ContainerGroupName)) {
            throw '-Carrier ACI requires both -ResourceGroup and -ContainerGroupName.'
        }
        $target = "$ResourceGroup/$ContainerGroupName"
        $command = (@(
            'az', 'container', 'delete',
            '--resource-group', $ResourceGroup,
            '--name', $ContainerGroupName,
            '--yes'
        ) | ForEach-Object { Quote-Argument $_ }) -join ' '
        if (-not $DryRun) {
            $az = (Get-Command az -ErrorAction Stop).Source
            & $az container delete --resource-group $ResourceGroup --name $ContainerGroupName --yes --output none
            if ($LASTEXITCODE -ne 0) {
                throw "ACI container group deletion failed with exit code $LASTEXITCODE."
            }
        }
    }
    'WindowsSandbox' {
        if ([string]::IsNullOrWhiteSpace($ContainerId) -or $ContainerId -notmatch '^\d+$') {
            throw '-Carrier WindowsSandbox requires the exact process -ContainerId returned by Start-SelfHostedAgent.ps1.'
        }
        $target = $ContainerId
        $command = "Stop-Process -Id $ContainerId"
        if (-not $DryRun) {
            Stop-Process -Id ([int]$ContainerId) -ErrorAction Stop
        }
    }
}

[pscustomobject][ordered]@{
    Carrier = $Carrier
    Target = $target
    Commands = @($command)
}
