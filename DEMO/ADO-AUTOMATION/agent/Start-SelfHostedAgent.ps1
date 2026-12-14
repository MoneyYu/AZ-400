#Requires -Version 7.0

[CmdletBinding()]
param(
    [ValidateSet('WSLC', 'Docker', 'ACI', 'WindowsSandbox')]
    [string]$Carrier = 'WSLC',

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$Organization,

    [string]$Pool = 'AZ400-SelfHosted-Sandbox',
    [string]$AgentName = "az400-$($Carrier.ToLowerInvariant())-$(hostname)",
    [string]$PatEnvVar = 'AZP_TOKEN',
    [string]$ImageName = 'az400-selfhosted-agent:latest',
    [switch]$SkipBuild,
    [switch]$MountDockerSocket,
    [string]$ResourceGroup,
    [string]$AgentImage,
    [string]$AcrName,
    [switch]$DryRun
)

$agentDir = $PSScriptRoot
$dockerfile = Join-Path $agentDir 'Dockerfile'
$sandboxDir = Join-Path $agentDir 'windows-sandbox'
$sandboxTemplate = Join-Path $sandboxDir 'az400-agent.wsb.template'
$wslc = 'C:\Program Files\WSL\wslc.exe'
$windowsSandbox = Join-Path $env:windir 'System32\WindowsSandbox.exe'

function Quote-Argument {
    param([AllowEmptyString()][string]$Value)

    if ($Value -match '[\s"]') {
        return '"' + $Value.Replace('"', '\"') + '"'
    }
    $Value
}

function Format-Command {
    param(
        [Parameter(Mandatory)][string]$Executable,
        [string[]]$Arguments = @()
    )

    (@($Executable) + @($Arguments) | ForEach-Object { Quote-Argument $_ }) -join ' '
}

function New-AgentEnvironmentFile {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Pat
    )

    $lines = @(
        "AZP_URL=$Organization"
        "AZP_TOKEN=$Pat"
        "AZP_POOL=$Pool"
        "AZP_AGENT_NAME=$AgentName"
        "OS_CARRIER=$Carrier"
    )
    [IO.File]::WriteAllLines($Path, $lines, [Text.UTF8Encoding]::new($false))
}

function New-StartResult {
    param(
        [AllowNull()][string]$ContainerId,
        [Parameter(Mandatory)][string[]]$Commands
    )

    [pscustomobject][ordered]@{
        Carrier = $Carrier
        ContainerName = $AgentName
        ContainerId = $ContainerId
        Pool = $Pool
        AgentName = $AgentName
        Commands = $Commands
    }
}

if ($Carrier -eq 'ACI' -and (
    [string]::IsNullOrWhiteSpace($ResourceGroup) -or
    [string]::IsNullOrWhiteSpace($AgentImage)
)) {
    throw '-Carrier ACI requires both -ResourceGroup and -AgentImage.'
}

$pat = [Environment]::GetEnvironmentVariable($PatEnvVar, 'Process')
if ([string]::IsNullOrWhiteSpace($pat)) {
    throw "Environment variable '$PatEnvVar' must contain an Agent Pools PAT."
}

$commands = [Collections.Generic.List[string]]::new()

switch ($Carrier) {
    'WSLC' {
        if (-not $SkipBuild) {
            [void]$commands.Add((Format-Command $wslc @(
                'build', '-t', $ImageName, '-f', $dockerfile, $agentDir
            )))
        }
        [void]$commands.Add((Format-Command $wslc @(
            'run', '-d', '--rm', '--name', $AgentName,
            '--cidfile', '<temporary-cid-file>',
            '--env-file', '<temporary-env-file>',
            $ImageName
        )))

        if ($DryRun) {
            return New-StartResult -Commands $commands.ToArray()
        }
        if (-not (Test-Path -LiteralPath $wslc)) {
            throw "WSLC was not found at '$wslc'."
        }
        if (-not (Test-Path -LiteralPath $dockerfile)) {
            throw "Dockerfile was not found at '$dockerfile'."
        }

        if (-not $SkipBuild) {
            & $wslc build -t $ImageName -f $dockerfile $agentDir
            if ($LASTEXITCODE -ne 0) {
                throw "WSLC image build failed with exit code $LASTEXITCODE."
            }
        }

        $id = [guid]::NewGuid().ToString('N')
        $envFile = Join-Path ([IO.Path]::GetTempPath()) "az400-agent-$id.env"
        $cidFile = Join-Path ([IO.Path]::GetTempPath()) "az400-agent-$id.cid"
        try {
            New-AgentEnvironmentFile -Path $envFile -Pat $pat
            try {
                & $wslc run -d --rm --name $AgentName --cidfile $cidFile --env-file $envFile $ImageName
                $exitCode = $LASTEXITCODE
            }
            finally {
                Remove-Item -LiteralPath $envFile -Force -ErrorAction SilentlyContinue
            }
            if ($exitCode -ne 0) {
                throw "WSLC agent start failed with exit code $exitCode."
            }
            $containerId = (Get-Content -LiteralPath $cidFile -Raw).Trim()
        }
        finally {
            Remove-Item -LiteralPath $envFile -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $cidFile -Force -ErrorAction SilentlyContinue
        }
        if ([string]::IsNullOrWhiteSpace($containerId)) {
            throw 'WSLC did not report a container ID.'
        }
        return New-StartResult -ContainerId $containerId -Commands $commands.ToArray()
    }

    'Docker' {
        if (-not $SkipBuild) {
            [void]$commands.Add((Format-Command 'docker' @(
                'build', '-t', $ImageName, '-f', $dockerfile, $agentDir
            )))
        }
        $runPlan = @(
            'run', '-d', '--rm', '--name', $AgentName,
            '--env-file', '<temporary-env-file>'
        )
        if ($MountDockerSocket) {
            $runPlan += @('-v', '/var/run/docker.sock:/var/run/docker.sock')
        }
        $runPlan += $ImageName
        [void]$commands.Add((Format-Command 'docker' $runPlan))

        if ($DryRun) {
            return New-StartResult -Commands $commands.ToArray()
        }
        $docker = (Get-Command docker -ErrorAction Stop).Source
        if (-not $SkipBuild) {
            & $docker build -t $ImageName -f $dockerfile $agentDir
            if ($LASTEXITCODE -ne 0) {
                throw "Docker image build failed with exit code $LASTEXITCODE."
            }
        }

        $envFile = Join-Path ([IO.Path]::GetTempPath()) "az400-agent-$([guid]::NewGuid().ToString('N')).env"
        try {
            New-AgentEnvironmentFile -Path $envFile -Pat $pat
            $runArguments = @(
                'run', '-d', '--rm', '--name', $AgentName,
                '--env-file', $envFile
            )
            if ($MountDockerSocket) {
                $runArguments += @('-v', '/var/run/docker.sock:/var/run/docker.sock')
            }
            $runArguments += $ImageName
            $output = @(& $docker @runArguments 2>&1)
            $exitCode = $LASTEXITCODE
        }
        finally {
            Remove-Item -LiteralPath $envFile -Force -ErrorAction SilentlyContinue
        }
        if ($exitCode -ne 0) {
            throw "Docker agent start failed with exit code $exitCode."
        }
        $containerId = ([string]($output | Select-Object -Last 1)).Trim()
        if ([string]::IsNullOrWhiteSpace($containerId)) {
            throw 'Docker did not report a container ID.'
        }
        return New-StartResult -ContainerId $containerId -Commands $commands.ToArray()
    }

    'ACI' {
        $buildImage = $AgentImage
        $resolvedImage = $AgentImage
        if ($AcrName) {
            $slash = $AgentImage.IndexOf('/')
            if ($slash -ge 0) {
                $buildImage = $AgentImage.Substring($slash + 1)
            }
            $resolvedImage = "$AcrName.azurecr.io/$buildImage"
            if (-not $SkipBuild) {
                [void]$commands.Add((Format-Command 'az' @(
                    'acr', 'build', '--registry', $AcrName,
                    '--image', $buildImage, '--file', $dockerfile, $agentDir
                )))
            }
        }
        [void]$commands.Add((Format-Command 'az' @(
            'container', 'create',
            '--resource-group', $ResourceGroup,
            '--name', $AgentName,
            '--image', $resolvedImage,
            '--secure-environment-variables', 'AZP_TOKEN=<redacted>',
            '--tags', 'SecurityControl=Ignore'
        )))

        if ($DryRun) {
            return New-StartResult -Commands $commands.ToArray()
        }
        $az = (Get-Command az -ErrorAction Stop).Source
        if ($AcrName) {
            if (-not $SkipBuild) {
                & $az acr build --registry $AcrName --image $buildImage --file $dockerfile $agentDir
                if ($LASTEXITCODE -ne 0) {
                    throw "ACR image build failed with exit code $LASTEXITCODE."
                }
            }
            $loginServer = (& $az acr show --name $AcrName --query loginServer --output tsv).Trim()
            if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($loginServer)) {
                throw "Could not resolve the login server for ACR '$AcrName'."
            }
            $resolvedImage = "$loginServer/$buildImage"
        }

        $aciArguments = @(
            'container', 'create',
            '--resource-group', $ResourceGroup,
            '--name', $AgentName,
            '--image', $resolvedImage,
            '--os-type', 'Linux',
            '--restart-policy', 'Never',
            '--environment-variables',
            "AZP_URL=$Organization",
            "AZP_POOL=$Pool",
            "AZP_AGENT_NAME=$AgentName",
            'OS_CARRIER=ACI',
            '--secure-environment-variables',
            "AZP_TOKEN=$pat",
            '--tags', 'SecurityControl=Ignore',
            '--output', 'json'
        )
        $aciOutput = @(& $az @aciArguments 2>&1)
        if ($LASTEXITCODE -ne 0) {
            throw "ACI container group creation failed with exit code $LASTEXITCODE."
        }
        $group = ($aciOutput -join [Environment]::NewLine | ConvertFrom-Json)
        return New-StartResult -ContainerId $group.id -Commands $commands.ToArray()
    }

    'WindowsSandbox' {
        $sandboxConfig = '<temporary-az400-agent.wsb>'
        [void]$commands.Add((Format-Command $windowsSandbox @($sandboxConfig)))
        if ($DryRun) {
            return New-StartResult -Commands $commands.ToArray()
        }
        if (-not (Test-Path -LiteralPath $windowsSandbox)) {
            throw "Windows Sandbox was not found at '$windowsSandbox'."
        }
        if (-not (Test-Path -LiteralPath $sandboxTemplate)) {
            throw "Windows Sandbox template was not found at '$sandboxTemplate'."
        }

        $sandboxConfig = Join-Path ([IO.Path]::GetTempPath()) "az400-agent-$([guid]::NewGuid().ToString('N')).wsb"
        $escapedHostFolder = [Security.SecurityElement]::Escape($sandboxDir)
        $content = (Get-Content -LiteralPath $sandboxTemplate -Raw).Replace(
            '{{HOST_FOLDER}}', $escapedHostFolder
        )
        try {
            [IO.File]::WriteAllText($sandboxConfig, $content, [Text.UTF8Encoding]::new($false))
            $process = Start-Process -FilePath $windowsSandbox -ArgumentList @($sandboxConfig) -PassThru
        }
        finally {
            Remove-Item -LiteralPath $sandboxConfig -Force -ErrorAction SilentlyContinue
        }
        return New-StartResult -ContainerId $process.Id.ToString() -Commands @(
            Format-Command $windowsSandbox @($sandboxConfig)
        )
    }
}
