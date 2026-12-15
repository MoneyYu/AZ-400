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
    [string]$PipIndexUrl,
    [switch]$SkipBuild,
    [switch]$MountDockerSocket,
    [string]$ResourceGroup,
    [string]$AgentImage,
    [string]$AcrName,
    [string]$AcrPullIdentityId,
    [string]$RegistryServer,
    [string]$RegistryUsername,
    [string]$RegistryPasswordEnvVar,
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

function ConvertTo-AciContainerGroupName {
    param([Parameter(Mandatory)][string]$Name)

    $normalized = $Name.ToLowerInvariant()
    $normalized = [regex]::Replace($normalized, '[^a-z0-9-]+', '-')
    $normalized = [regex]::Replace($normalized, '-+', '-').Trim('-')
    if ($normalized.Length -gt 63) {
        $normalized = $normalized.Substring(0, 63).TrimEnd('-')
    }
    if ($normalized -notmatch '^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$') {
        throw "AgentName '$Name' cannot be normalized to a valid ACI container group name."
    }
    $normalized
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

$pat = $null
if ($Carrier -ne 'WindowsSandbox') {
    $pat = [Environment]::GetEnvironmentVariable($PatEnvVar, 'Process')
    if ([string]::IsNullOrWhiteSpace($pat)) {
        throw "Environment variable '$PatEnvVar' must contain an Agent Pools PAT."
    }
}

$commands = [Collections.Generic.List[string]]::new()

switch ($Carrier) {
    'WSLC' {
        $planBuildArgs = @('build', '-t', $ImageName, '-f', $dockerfile)
        if (-not [string]::IsNullOrWhiteSpace($PipIndexUrl)) {
            $planBuildArgs += @('--secret', 'id=pip_index_url,src=<temporary-pip-index-file>')
        }
        $planBuildArgs += $agentDir
        if (-not $SkipBuild) {
            [void]$commands.Add((Format-Command $wslc $planBuildArgs))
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
            $pipFile = $null
            try {
                $buildArgs = @('build', '-t', $ImageName, '-f', $dockerfile)
                if (-not [string]::IsNullOrWhiteSpace($PipIndexUrl)) {
                    $pipFile = Join-Path ([IO.Path]::GetTempPath()) ".az400-pip-$([guid]::NewGuid().ToString('N')).txt"
                    [IO.File]::WriteAllText($pipFile, $PipIndexUrl.Trim(), [Text.UTF8Encoding]::new($false))
                    $buildArgs += @('--secret', "id=pip_index_url,src=$pipFile")
                }
                $buildArgs += $agentDir
                & $wslc @buildArgs
                if ($LASTEXITCODE -ne 0) {
                    throw "WSLC image build failed with exit code $LASTEXITCODE."
                }
            }
            finally {
                if ($pipFile) { Remove-Item -LiteralPath $pipFile -Force -ErrorAction SilentlyContinue }
            }
        }

        $id = [guid]::NewGuid().ToString('N')
        $envFile = Join-Path ([IO.Path]::GetTempPath()) ".az400-agent-$id.env"
        $cidFile = Join-Path ([IO.Path]::GetTempPath()) ".az400-agent-$id.cid"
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
        $planBuildArgs = @('build', '-t', $ImageName, '-f', $dockerfile)
        if (-not [string]::IsNullOrWhiteSpace($PipIndexUrl)) {
            $planBuildArgs += @('--secret', 'id=pip_index_url,src=<temporary-pip-index-file>')
        }
        $planBuildArgs += $agentDir
        if (-not $SkipBuild) {
            [void]$commands.Add((Format-Command 'docker' $planBuildArgs))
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
            $pipFile = $null
            try {
                $buildArgs = @('build', '-t', $ImageName, '-f', $dockerfile)
                if (-not [string]::IsNullOrWhiteSpace($PipIndexUrl)) {
                    $pipFile = Join-Path ([IO.Path]::GetTempPath()) ".az400-pip-$([guid]::NewGuid().ToString('N')).txt"
                    [IO.File]::WriteAllText($pipFile, $PipIndexUrl.Trim(), [Text.UTF8Encoding]::new($false))
                    $buildArgs += @('--secret', "id=pip_index_url,src=$pipFile")
                }
                $buildArgs += $agentDir
                & $docker @buildArgs
                if ($LASTEXITCODE -ne 0) {
                    throw "Docker image build failed with exit code $LASTEXITCODE."
                }
            }
            finally {
                if ($pipFile) { Remove-Item -LiteralPath $pipFile -Force -ErrorAction SilentlyContinue }
            }
        }

        $envFile = Join-Path ([IO.Path]::GetTempPath()) ".az400-agent-$([guid]::NewGuid().ToString('N')).env"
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
        $AgentName = ConvertTo-AciContainerGroupName $AgentName
        $buildImage = $AgentImage
        $resolvedImage = $AgentImage
        $registryParameterCount = @(
            $RegistryServer,
            $RegistryUsername,
            $RegistryPasswordEnvVar
        | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
        if ($registryParameterCount -gt 0 -and $registryParameterCount -lt 3) {
            throw '-RegistryServer, -RegistryUsername, and -RegistryPasswordEnvVar must be supplied together.'
        }
        if (-not [string]::IsNullOrWhiteSpace($AcrPullIdentityId) -and
            $registryParameterCount -gt 0) {
            throw '-AcrPullIdentityId and registry username/password credentials are mutually exclusive.'
        }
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

        $targetsPrivateAcr = $resolvedImage -match '^[^/]+\.azurecr\.io(?:/|$)'
        $hasPullIdentity = -not [string]::IsNullOrWhiteSpace($AcrPullIdentityId)
        $hasRegistryCredentials = $registryParameterCount -eq 3
        $aciSpecPlan = '<temporary-aci-spec-file>'
        if ($targetsPrivateAcr -and -not $hasPullIdentity -and -not $hasRegistryCredentials) {
            if (-not $DryRun) {
                throw "Private ACR image '$resolvedImage' requires -AcrPullIdentityId or -RegistryServer, -RegistryUsername, and -RegistryPasswordEnvVar."
            }
            $aciSpecPlan = '<temporary-aci-spec-file; ACR pull auth required: -AcrPullIdentityId or -RegistryServer/-RegistryUsername/-RegistryPasswordEnvVar>'
        }
        [void]$commands.Add((Format-Command 'az' @(
            'container', 'create',
            '--resource-group', $ResourceGroup,
            '--file', $aciSpecPlan,
            '--output', 'json'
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

        $locationOutput = @(
            & $az group show --name $ResourceGroup --query location --output tsv 2>&1
        )
        if ($LASTEXITCODE -ne 0) {
            throw "Could not resolve the Azure location for resource group '$ResourceGroup'."
        }
        $aciLocation = ([string]($locationOutput | Select-Object -Last 1)).Trim()
        if ([string]::IsNullOrWhiteSpace($aciLocation)) {
            throw "Resource group '$ResourceGroup' did not report an Azure location."
        }

        $aciProperties = [ordered]@{
            osType = 'Linux'
            restartPolicy = 'Never'
            containers = @(
                [ordered]@{
                    name = $AgentName
                    properties = [ordered]@{
                        image = $resolvedImage
                        environmentVariables = @(
                            [ordered]@{ name = 'AZP_URL'; value = $Organization }
                            [ordered]@{ name = 'AZP_POOL'; value = $Pool }
                            [ordered]@{ name = 'AZP_AGENT_NAME'; value = $AgentName }
                            [ordered]@{ name = 'OS_CARRIER'; value = 'ACI' }
                            [ordered]@{ name = 'AZP_TOKEN'; secureValue = $pat }
                        )
                        resources = [ordered]@{
                            requests = [ordered]@{
                                cpu = 1
                                memoryInGB = 1.5
                            }
                        }
                    }
                }
            )
        }

        $aciSpec = [ordered]@{
            name = $AgentName
            type = 'Microsoft.ContainerInstance/containerGroups'
            apiVersion = '2023-05-01'
            location = $aciLocation
            tags = [ordered]@{ SecurityControl = 'Ignore' }
            properties = $aciProperties
        }
        $registryPassword = $null
        if ($hasPullIdentity) {
            $registryHost = ($resolvedImage -split '/', 2)[0]
            $userAssignedIdentities = [ordered]@{}
            $userAssignedIdentities[$AcrPullIdentityId] = [ordered]@{}
            $aciSpec['identity'] = [ordered]@{
                type = 'UserAssigned'
                userAssignedIdentities = $userAssignedIdentities
            }
            $aciProperties['imageRegistryCredentials'] = @(
                [ordered]@{
                    server = $registryHost
                    identity = $AcrPullIdentityId
                }
            )
        }
        elseif ($hasRegistryCredentials) {
            $registryPassword = [Environment]::GetEnvironmentVariable(
                $RegistryPasswordEnvVar,
                'Process'
            )
            if ([string]::IsNullOrWhiteSpace($registryPassword)) {
                throw "Environment variable '$RegistryPasswordEnvVar' must contain the registry password."
            }
            $aciProperties['imageRegistryCredentials'] = @(
                [ordered]@{
                    server = $RegistryServer
                    username = $RegistryUsername
                    password = $registryPassword
                }
            )
        }

        $aciSpecFile = Join-Path ([IO.Path]::GetTempPath()) ".az400-aci-$([guid]::NewGuid().ToString('N')).json"
        try {
            [IO.File]::WriteAllText(
                $aciSpecFile,
                ($aciSpec | ConvertTo-Json -Depth 12),
                [Text.UTF8Encoding]::new($false)
            )
            $aciOutput = @(
                & $az container create `
                    --resource-group $ResourceGroup `
                    --file $aciSpecFile `
                    --output json 2>&1
            )
            $aciExitCode = $LASTEXITCODE
        }
        finally {
            Remove-Item -LiteralPath $aciSpecFile -Force -ErrorAction SilentlyContinue
            $registryPassword = $null
        }
        if ($aciExitCode -ne 0) {
            throw "ACI container group creation failed with exit code $aciExitCode."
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

        $sandboxConfig = Join-Path $agentDir ".az400-agent-$([guid]::NewGuid().ToString('N')).wsb"
        $escapedHostFolder = [Security.SecurityElement]::Escape($sandboxDir)
        $content = Get-Content -LiteralPath $sandboxTemplate -Raw
        $content = $content.Replace('{{HOST_FOLDER}}', $escapedHostFolder)
        $content = $content.Replace('{{ORGANIZATION}}', [Security.SecurityElement]::Escape($Organization))
        $content = $content.Replace('{{POOL}}', [Security.SecurityElement]::Escape($Pool))
        $content = $content.Replace('{{AGENT_NAME}}', [Security.SecurityElement]::Escape($AgentName))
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
