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
            'docker.io',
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
        $ignoreIndex = $script.IndexOf('export VSO_AGENT_IGNORE="AZP_TOKEN,AZP_TOKEN_FILE,VSTS_AGENT_INPUT_TOKEN"')
        $unsetIndex = $script.IndexOf('unset AZP_TOKEN')
        $configIndex = $script.IndexOf('./config.sh --unattended')
        ($privateIndex -ge 0) | Should Be $true
        ($tokenIndex -gt $privateIndex) | Should Be $true
        ($ignoreIndex -gt $tokenIndex) | Should Be $true
        ($unsetIndex -gt $ignoreIndex) | Should Be $true
        ($configIndex -gt $unsetIndex) | Should Be $true
        @([regex]::Matches($script, 'VSTS_AGENT_INPUT_TOKEN="\$TOKEN"\s+\./config\.sh')).Count | Should Be 2
        $script | Should Not Match '\./config\.sh[^\r\n]*--token'
    }

    It 'exports sandbox capabilities conditionally and unregisters on exit' {
        $script = Read-AgentFile (Join-Path $agentDir 'start.sh')
        $script | Should Match 'export AZ400_SANDBOX=true'
        $script | Should Match 'export OS_CARRIER='
        $script | Should Match '(?s)if .*?command -v docker.*?/var/run/docker\.sock.*?export DOCKER_DAEMON=true'
        $script | Should Match 'trap cleanup EXIT INT TERM'
        $script | Should Match 'VSTS_AGENT_INPUT_TOKEN="\$TOKEN" \./config\.sh remove --unattended --auth pat'
        $script | Should Match './run\.sh &'
        $script | Should Match 'wait "\$RUN_PID"'
        $script | Should Not Match '(?im)^\s*(echo|printf).*?(AZP_TOKEN|\$TOKEN)'
    }
}

Describe 'Self-hosted agent start dry runs' {
    It 'keeps secret-bearing temp files outside the build context' {
        $source = Read-AgentFile $startScript
        @([regex]::Matches(
            $source,
            'Join-Path \(\[IO\.Path\]::GetTempPath\(\)\) "(?:\.az400-agent-[^"]+\.env|\.az400-aci-[^"]+\.json)"'
        )).Count | Should Be 3
        $source | Should Not Match 'Join-Path \$agentDir "(?:\.az400-agent-[^"]+\.env|\.az400-aci-[^"]+\.json)"'
    }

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

    It 'plans an ACI container group through a secret-bearing temp spec' {
        $result = @(Invoke-WithAgentPat {
            & $startScript -Carrier ACI -Organization 'https://dev.azure.com/example' `
                -ResourceGroup 'az400-agents' -AgentImage 'example.azurecr.io/az400-agent:latest' `
                -AgentName 'AZ400_Agent.UPPER' -AcrName 'example' -DryRun
        })
        $result.Count | Should Be 1
        $result[0].Carrier | Should Be 'ACI'
        $result[0].ContainerName | Should Be 'az400-agent-upper'
        $result[0].AgentName | Should Be 'az400-agent-upper'
        $commands = $result[0].Commands -join ' '
        $commands | Should Match 'az acr build'
        $commands | Should Match 'az container create'
        $commands | Should Match '--file'
        $commands | Should Not Match '--secure-environment-variables'
        $commands | Should Not Match 'AZP_TOKEN='
        ($result | ConvertTo-Json -Compress -Depth 5) | Should Not Match ([regex]::Escape($testPat))

        $source = Read-AgentFile $startScript
        $aciStart = $source.IndexOf("    'ACI' {")
        $windowsStart = $source.IndexOf("    'WindowsSandbox' {", $aciStart)
        $aciSource = $source.Substring($aciStart, $windowsStart - $aciStart)
        $source | Should Match 'secureValue'
        $source | Should Match 'SecurityControl.*Ignore'
        $source | Should Match 'Remove-Item -LiteralPath \$aciSpecFile'
        $source | Should Not Match '--secure-environment-variables'
        $aciSource | Should Not Match 'AZP_TOKEN=\$pat'
    }

    It 'requires private ACR pull auth before a real ACI create' {
        {
            Invoke-WithAgentPat {
                & $startScript -Carrier ACI -Organization 'https://dev.azure.com/example' `
                    -ResourceGroup 'az400-agents' -AgentImage 'example.azurecr.io/az400-agent:latest' `
                    -SkipBuild
            }
        } | Should Throw 'AcrPullIdentityId'
    }

    It 'supports ACR identity and registry credential dry-run plans without leaking credentials' {
        $identity = '/subscriptions/000/resourceGroups/rg/providers/Microsoft.ManagedIdentity/userAssignedIdentities/az400'
        $identityResult = @(Invoke-WithAgentPat {
            & $startScript -Carrier ACI -Organization 'https://dev.azure.com/example' `
                -ResourceGroup 'az400-agents' -AgentImage 'example.azurecr.io/az400-agent:latest' `
                -AcrPullIdentityId $identity -SkipBuild -DryRun
        })
        ($identityResult[0].Commands -join ' ') | Should Not Match 'ACR-pull-auth-required'

        $registryPassword = 'az400-registry-unit-test-secret'
        $previousPassword = [Environment]::GetEnvironmentVariable('AZ400_TEST_REGISTRY_PASSWORD', 'Process')
        try {
            $env:AZ400_TEST_REGISTRY_PASSWORD = $registryPassword
            $credentialResult = @(Invoke-WithAgentPat {
                & $startScript -Carrier ACI -Organization 'https://dev.azure.com/example' `
                    -ResourceGroup 'az400-agents' -AgentImage 'example.azurecr.io/az400-agent:latest' `
                    -RegistryServer 'example.azurecr.io' `
                    -RegistryUsername 'az400-registry' `
                    -RegistryPasswordEnvVar 'AZ400_TEST_REGISTRY_PASSWORD' `
                    -SkipBuild -DryRun
            })
            $json = $credentialResult | ConvertTo-Json -Compress -Depth 5
            $json | Should Not Match ([regex]::Escape($registryPassword))
            ($credentialResult[0].Commands -join ' ') | Should Not Match 'ACR-pull-auth-required'
        }
        finally {
            if ($null -eq $previousPassword) {
                Remove-Item Env:\AZ400_TEST_REGISTRY_PASSWORD -ErrorAction SilentlyContinue
            }
            else {
                $env:AZ400_TEST_REGISTRY_PASSWORD = $previousPassword
            }
        }

        $source = Read-AgentFile $startScript
        $source | Should Match 'imageRegistryCredentials'
        $source | Should Match 'AcrPullIdentityId'
        $source | Should Match 'RegistryPasswordEnvVar'
    }

    It 'plans Windows Sandbox without a real launch' {
        $previousPat = [Environment]::GetEnvironmentVariable('AZP_TOKEN', 'Process')
        try {
            Remove-Item Env:\AZP_TOKEN -ErrorAction SilentlyContinue
            $result = @(
                & $startScript -Carrier WindowsSandbox `
                    -Organization 'https://dev.azure.com/example' `
                    -Pool 'AZ400 Sandbox' `
                    -AgentName 'az400 guest agent' `
                    -DryRun
            )
        }
        finally {
            if ($null -ne $previousPat) {
                $env:AZP_TOKEN = $previousPat
            }
        }
        $result.Count | Should Be 1
        $result[0].Carrier | Should Be 'WindowsSandbox'
        ($result[0].Commands -join ' ') | Should Match 'WindowsSandbox\.exe'
        ($result | ConvertTo-Json -Compress -Depth 5) | Should Not Match ([regex]::Escape($testPat))
        $source = Read-AgentFile $startScript
        $source | Should Match "\.Replace\('\{\{ORGANIZATION\}\}'"
        $source | Should Match "\.Replace\('\{\{POOL\}\}'"
        $source | Should Match "\.Replace\('\{\{AGENT_NAME\}\}'"
    }

    It 'passes PipIndexUrl through a build secret and redacts it from displayed commands' {
        $authIndex = 'https://user:secret-pass@pypi.example.invalid/simple/'
        $previousPat = [Environment]::GetEnvironmentVariable('AZP_TOKEN', 'Process')
        $env:AZP_TOKEN = $testPat
        try {
            foreach ($carrier in @('WSLC', 'Docker')) {
                $result = & $startScript -Carrier $carrier `
                    -Organization 'https://dev.azure.com/example' `
                    -PipIndexUrl $authIndex `
                    -DryRun
                $joined = $result.Commands -join ' '
                $joined | Should Match '--secret id=pip_index_url,src=<temporary-pip-index-file>'
                $joined | Should Not Match '--build-arg'
                $joined | Should Not Match 'secret-pass'
                $joined | Should Not Match 'pypi\.example\.invalid'
            }
        }
        finally {
            if ($null -eq $previousPat) { Remove-Item Env:\AZP_TOKEN -ErrorAction SilentlyContinue }
            else { $env:AZP_TOKEN = $previousPat }
        }
        $dockerfile = Read-AgentFile (Join-Path $agentDir 'Dockerfile')
        $dockerfile | Should Match '--mount=type=secret,id=pip_index_url'
        $dockerfile | Should Not Match 'ARG PIP_INDEX_URL'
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
        $script | Should Match '\$env:VSO_AGENT_IGNORE = .AZP_TOKEN,AZP_TOKEN_FILE,VSTS_AGENT_INPUT_TOKEN.'
        $script | Should Match '\$env:AZ400_SANDBOX = .true.'
        $script | Should Match '\$env:OS_CARRIER = .WindowsSandbox.'
        $script | Should Match '\.\\config\.cmd remove'
        @([regex]::Matches($script, '\$env:VSTS_AGENT_INPUT_TOKEN\s*=\s*\$TOKEN')).Count | Should BeGreaterThan 0
        $script | Should Match 'Remove-Item Env:\\VSTS_AGENT_INPUT_TOKEN'
        $script | Should Not Match '(?im)\.\\config\.cmd[^\r\n]*--token'
        $script | Should Not Match '(?im)& .*?config\.cmd[^\r\n]*--token'
        $script | Should Match '\.\\run\.cmd'
        $script | Should Not Match '(?im)& \$dotnetInstall[^\r\n]*\r?\n\s*if \(\$LASTEXITCODE'
        $script | Should Not Match '(?im)^\s*(Write-Host|Write-Output|Write-Verbose).*?\$TOKEN'
    }

    It 'maps the explicit guest folder and invokes inbox Windows PowerShell' {
        $template = Read-AgentFile (Join-Path $agentDir 'windows-sandbox\az400-agent.wsb.template')
        $template | Should Match '<HostFolder>\{\{HOST_FOLDER\}\}</HostFolder>'
        $template | Should Match '<SandboxFolder>C:\\az400-agent</SandboxFolder>'
        $template | Should Match 'powershell\.exe -ExecutionPolicy Bypass -File C:\\az400-agent\\Register-WindowsSandboxAgent\.ps1'
        $template | Should Match '-Organization &quot;\{\{ORGANIZATION\}\}&quot;'
        $template | Should Match '-Pool &quot;\{\{POOL\}\}&quot;'
        $template | Should Match '-AgentName &quot;\{\{AGENT_NAME\}\}&quot;'
    }
}
