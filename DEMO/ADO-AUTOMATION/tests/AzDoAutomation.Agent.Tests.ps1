#Requires -Version 7.0

$automation = Split-Path -Parent $PSScriptRoot
$agentDir = Join-Path $automation 'agent'
$startScript = Join-Path $agentDir 'Start-SelfHostedAgent.ps1'
$stopScript = Join-Path $agentDir 'Stop-SelfHostedAgent.ps1'
$testPat = 'az400-agent-unit-test-secret'

function Read-AgentFile {
    param([Parameter(Mandatory)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Required agent file is missing: $Path"
    }

    Get-Content -LiteralPath $Path -Raw
}

function Invoke-WithAgentPat {
    param([Parameter(Mandatory)][scriptblock]$Action)

    $previous = [Environment]::GetEnvironmentVariable('AZP_TOKEN', 'Process')
    try {
        $env:AZP_TOKEN = $testPat
        & $Action
    }
    finally {
        if ($null -eq $previous) {
            Remove-Item Env:\AZP_TOKEN -ErrorAction SilentlyContinue
        }
        else {
            $env:AZP_TOKEN = $previous
        }
    }
}

Describe 'Self-hosted agent image manifest' {
    It 'uses a non-root agent user and the required Ubuntu toolset' {
        $dockerfile = Read-AgentFile (Join-Path $agentDir 'Dockerfile')
        foreach ($token in @(
            'ubuntu:24.04',
            'dotnet-install.sh',
            '--channel 10.0',
            'powershell',
            'InstallAzureCLIDeb',
            'azure-devops',
            'AZURE_EXTENSION_DIR=/opt/az-extensions',
            'terraform',
            'bicep',
            'kubectl',
            'kustomize',
            'trivy',
            'git',
            'curl',
            'jq',
            'unzip',
            'ca-certificates',
            'libicu-dev',
            'vsts-agent-linux-x64',
            '/azp'
        )) {
            $dockerfile | Should Match ([regex]::Escape($token))
        }
        $dockerfile | Should Match '(?m)^USER agent$'
        $dockerfile | Should Match 'useradd.*agent'
    }
}

Describe 'Linux agent startup contract' {
    It 'is LF-only and protects the PAT before agent registration' {
        $script = Read-AgentFile (Join-Path $agentDir 'start.sh')
        ($script.Contains("`r")) | Should Be $false

        $privateIndex = $script.IndexOf('unset -v TOKEN')
        $tokenIndex = $script.IndexOf('TOKEN=')
        $ignoreIndex = $script.IndexOf('export VSO_AGENT_IGNORE="AZP_TOKEN,AZP_TOKEN_FILE"')
        $unsetIndex = $script.IndexOf('unset AZP_TOKEN')
        $configIndex = $script.IndexOf('./config.sh --unattended')
        ($privateIndex -ge 0) | Should Be $true
        ($tokenIndex -gt $privateIndex) | Should Be $true
        ($ignoreIndex -gt $tokenIndex) | Should Be $true
        ($unsetIndex -gt $ignoreIndex) | Should Be $true
        ($configIndex -gt $unsetIndex) | Should Be $true
    }

    It 'exports sandbox capabilities conditionally and unregisters on exit' {
        $script = Read-AgentFile (Join-Path $agentDir 'start.sh')
        $script | Should Match 'export AZ400_SANDBOX=true'
        $script | Should Match 'export OS_CARRIER='
        $script | Should Match '(?s)if .*?/var/run/docker\.sock.*?export DOCKER_DAEMON=true'
        $script | Should Match 'trap cleanup EXIT INT TERM'
        $script | Should Match './config\.sh remove --unattended --auth pat --token "\$TOKEN"'
        $script | Should Match './run\.sh &'
        $script | Should Match 'wait "\$RUN_PID"'
        $script | Should Not Match '(?im)^\s*(echo|printf).*?(AZP_TOKEN|\$TOKEN)'
    }
}

Describe 'Self-hosted agent start dry runs' {
    It 'defaults to WSLC and plans only the requested build and run' {
        $result = @(Invoke-WithAgentPat { & $startScript -Organization 'https://dev.azure.com/example' -DryRun })
        $result.Count | Should Be 1
        $result[0].Carrier | Should Be 'WSLC'
        $result[0].AgentName | Should Match '^az400-wslc-'
        $commands = $result[0].Commands -join ' '
        $commands | Should Match 'wslc.* build '
        $commands | Should Match 'wslc.* run -d --rm'
        $commands | Should Match '--cidfile'
        $commands | Should Match '--env-file'
        ($result | ConvertTo-Json -Compress -Depth 5) | Should Not Match ([regex]::Escape($testPat))
    }

    It 'plans Docker with an optional daemon socket mount' {
        $result = @(Invoke-WithAgentPat {
            & $startScript -Carrier Docker -Organization 'https://dev.azure.com/example' -MountDockerSocket -DryRun
        })
        $result.Count | Should Be 1
        $result[0].Carrier | Should Be 'Docker'
        $commands = $result[0].Commands -join ' '
        $commands | Should Match 'docker.* build '
        $commands | Should Match 'docker.* run -d --rm'
        $commands | Should Match '/var/run/docker\.sock:/var/run/docker\.sock'
        ($result | ConvertTo-Json -Compress -Depth 5) | Should Not Match ([regex]::Escape($testPat))
    }

    It 'rejects ACI without its required resource group and image' {
        {
            Invoke-WithAgentPat {
                & $startScript -Carrier ACI -Organization 'https://dev.azure.com/example' -DryRun
            }
        } | Should Throw 'ResourceGroup'
    }

    It 'plans an ACI container group with the sandbox tag' {
        $result = @(Invoke-WithAgentPat {
            & $startScript -Carrier ACI -Organization 'https://dev.azure.com/example' `
                -ResourceGroup 'az400-agents' -AgentImage 'example.azurecr.io/az400-agent:latest' `
                -AcrName 'example' -DryRun
        })
        $result.Count | Should Be 1
        $result[0].Carrier | Should Be 'ACI'
        $commands = $result[0].Commands -join ' '
        $commands | Should Match 'az acr build'
        $commands | Should Match 'az container create'
        $commands | Should Match 'SecurityControl=Ignore'
        ($result | ConvertTo-Json -Compress -Depth 5) | Should Not Match ([regex]::Escape($testPat))
    }

    It 'plans Windows Sandbox without a real launch' {
        $result = @(Invoke-WithAgentPat {
            & $startScript -Carrier WindowsSandbox -Organization 'https://dev.azure.com/example' -DryRun
        })
        $result.Count | Should Be 1
        $result[0].Carrier | Should Be 'WindowsSandbox'
        ($result[0].Commands -join ' ') | Should Match 'WindowsSandbox\.exe'
        ($result | ConvertTo-Json -Compress -Depth 5) | Should Not Match ([regex]::Escape($testPat))
    }
}

Describe 'Self-hosted agent stop dry runs' {
    It 'stops only the exact WSLC container name' {
        $result = & $stopScript -Carrier WSLC -ContainerName 'az400-one' -DryRun
        $result.Commands.Count | Should Be 1
        $result.Commands[0] | Should Match 'wslc.* container stop '
        $result.Commands[0] | Should Match 'az400-one'
        $result.Commands[0] | Should Not Match 'az400-other'
    }

    It 'stops only the exact Docker container ID' {
        $result = & $stopScript -Carrier Docker -ContainerId 'docker-id-123' -DryRun
        $result.Commands.Count | Should Be 1
        $result.Commands[0] | Should Match 'docker stop docker-id-123'
        $result.Commands[0] | Should Not Match 'docker (stop|rm).*--all'
    }
}

Describe 'Windows Sandbox registration contract' {
    It 'bootstraps PowerShell, .NET 10, and a private agent registration' {
        $script = Read-AgentFile (Join-Path $agentDir 'windows-sandbox\Register-WindowsSandboxAgent.ps1')
        $script | Should Match 'pwsh\.exe'
        $script | Should Match "-Channel '10\.0'"
        $script | Should Match '\$env:VSO_AGENT_IGNORE = .AZP_TOKEN,AZP_TOKEN_FILE.'
        $script | Should Match '\$env:AZ400_SANDBOX = .true.'
        $script | Should Match '\$env:OS_CARRIER = .WindowsSandbox.'
        $script | Should Match '\.\\config\.cmd remove'
        $script | Should Match '\.\\run\.cmd'
        $script | Should Not Match '(?im)& \$dotnetInstall[^\r\n]*\r?\n\s*if \(\$LASTEXITCODE'
        $script | Should Not Match '(?im)^\s*(Write-Host|Write-Output|Write-Verbose).*?\$TOKEN'
    }

    It 'maps the explicit guest folder and invokes inbox Windows PowerShell' {
        $template = Read-AgentFile (Join-Path $agentDir 'windows-sandbox\az400-agent.wsb.template')
        $template | Should Match '<HostFolder>\{\{HOST_FOLDER\}\}</HostFolder>'
        $template | Should Match '<SandboxFolder>C:\\az400-agent</SandboxFolder>'
        $template | Should Match 'powershell\.exe -ExecutionPolicy Bypass -File C:\\az400-agent\\Register-WindowsSandboxAgent\.ps1'
    }
}
