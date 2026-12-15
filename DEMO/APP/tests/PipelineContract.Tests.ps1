$appRoot = Split-Path -Parent $PSScriptRoot
$pipelineRoot = Join-Path $appRoot 'azure-pipelines'
$scriptRoot = Join-Path $appRoot 'scripts'
$pipelines = @(
    '01-ci-build-test.yml'
    '01b-ci-selfhosted-agent-demo.yml'
    '02-ci-container-acr.yml'
    '03-cd-multistage-slots.yml'
    '03b-cd-blue-green-swap.yml'
    '04-cd-canary-progressive.yml'
    '04b-cd-feature-flags-ring.yml'
    '04c-cd-ab-testing-experiment.yml'
    '05-cd-aks-deploy.yml'
    '06-iac-terraform-bicep.yml'
    '07-sec-devsecops.yml'
    '08-pkg-publish-artifacts.yml'
    '09-ci-test-bug-feedback.yml'
)

function Read-PipelineText([string]$Name) {
    $path = Join-Path $pipelineRoot $Name
    if (Test-Path -LiteralPath $path) { return Get-Content -LiteralPath $path -Raw }
    return ''
}

Describe 'Azure Pipelines contracts' {
    foreach ($name in $pipelines) {
        It "$name exists and selects a Linux agent without silently requiring hosted capacity" {
            $text = Read-PipelineText $name
            $text | Should Not BeNullOrEmpty
            $text | Should Match 'name:\s*agentPool'
            $text | Should Match 'AZ400-SelfHosted-Sandbox'
            $text | Should Match "parameters\.agentPool,\s*'Hosted'"
            $text | Should Match 'vmImage:\s*ubuntu-latest'
            $text | Should Match 'Agent\.OS\s+-equals\s+Linux'
        }

    }

    It 'CI produces one versioned ZIP and its source and checksum manifest' {
        $ci = Read-PipelineText '01-ci-build-test.yml'
        $template = Get-Content -Raw (Join-Path $pipelineRoot 'templates\dotnet-build.yml')
        $ci | Should Match '(?m)^trigger:'
        $ci | Should Match '(?m)^pr:'
        $template | Should Match 'Resolve-DemoVersion\.ps1'
        $template | Should Match 'sourceSha'
        $template | Should Match 'sha256'
        $template | Should Match 'artifact:\s*drop'
    }

    foreach ($name in @('03-cd-multistage-slots.yml', '03b-cd-blue-green-swap.yml', '04-cd-canary-progressive.yml')) {
        It "$name binds promotion to the selected CI source without rebuilding" {
            $text = Read-PipelineText $name
            $text | Should Match '(?m)^\s*- pipeline:\s*ciBuild\s*$'
            $text | Should Match '(?m)^\s*source:\s*01-ci-build-test\s*$'
            $text | Should Match 'resources\.pipeline\.ciBuild\.sourceCommit'
            $text | Should Not Match 'templates/dotnet-build\.yml'
            $text | Should Not Match '(?m)^\s*- stage:\s*Build\s*$'
            $text | Should Not Match 'dotnet\s+(build|publish)'
        }
    }

    It 'slot and canary deployment download and validate the selected CI drop' {
        $validation = Get-Content -Raw (Join-Path $pipelineRoot 'templates\verify-ci-artifact.yml') -ErrorAction SilentlyContinue
        $validation | Should Match 'Test-CiArtifact\.ps1'
        foreach ($name in @('03-cd-multistage-slots.yml', '04-cd-canary-progressive.yml')) {
            $text = Read-PipelineText $name
            $text | Should Match '(?m)^\s*- download:\s*ciBuild\s*$'
            $text | Should Match 'templates/verify-ci-artifact\.yml'
        }
    }

    It 'blue-green starts a ready background probe before swapping in the same job' {
        $text = Read-PipelineText '03b-cd-blue-green-swap.yml'
        $text | Should Match 'Invoke-DemoTraffic\.ps1'
        $text | Should Match 'Start-Job'
        $text | Should Match 'ReadyFile'
        $text | Should Match 'Wait-Job'
        $text.IndexOf('Start-Job') | Should BeLessThan $text.IndexOf('az webapp deployment slot swap')
    }

    It 'canary deploys before routing and rolls back without a production gate' {
        $text = Read-PipelineText '04-cd-canary-progressive.yml'
        foreach ($stage in @('DeployCanary', 'Canary10', 'Canary50')) {
            $text | Should Match "(?m)^\s*- stage:\s*$stage\s*$"
        }
        ([regex]::Matches($text, 'environment:\s*canary-rollback')).Count | Should Be 2
        $clear = Get-Content -Raw (Join-Path $pipelineRoot 'templates\clear-traffic-routing.yml')
        $text | Should Match 'templates/clear-traffic-routing\.yml'
        $clear | Should Match 'traffic-routing clear'
        $clear | Should Match 'FailUnderPercent\s+100'
    }

    It 'container modes preserve version and source identity and do not scan through Docker' {
        $text = Read-PipelineText '02-ci-container-acr.yml'
        $text | Should Match 'name:\s*buildMode'
        $text | Should Match 'DOCKER_DAEMON\s+-equals\s+true'
        $pool = $text.Substring($text.IndexOf('demands:'), $text.IndexOf('variables:') - $text.IndexOf('demands:'))
        $pool | Should Match '(?m)^\s+- \$\{\{ if eq\(parameters\.buildMode, ''docker''\) \}\}:'
        $text | Should Match 'SOURCE_REVISION_ID'
        $text | Should Match 'az acr build'
        $text | Should Match 'trivy\s+image'
        $text | Should Not Match 'docker\s+run[^\r\n]*trivy'
        $text | Should Match 'Lock-AcrImage\.ps1'
        $text | Should Match '--no-logs'
        $start = $text.IndexOf('displayName: Push scanned SHA image')
        $end = $text.IndexOf("eq(parameters.buildMode, 'acrBuild')", $start)
        $push = $text.Substring($start, $end - $start)
        $push | Should Match 'DOCKER_CONFIG'
        $push | Should Match 'finally\s*\{'
    }

    It 'Terraform installs only into a job-writable location when missing' {
        $text = Read-PipelineText '06-iac-terraform-bicep.yml'
        $text | Should Match 'command -v terraform'
        $text | Should Match 'Agent\.TempDirectory'
        $text | Should Not Match 'sudo\s+mv'
        $text | Should Not Match 'terraform\s+.*\b(apply|destroy)\b'
        $text | Should Match '(?s)- script:\s*\|\s*set -euo pipefail\s*terraform -chdir=TERRAFORM fmt -check'
    }

    It 'filesystem security scanning uses native Trivy without a Docker socket' {
        $text = Read-PipelineText '07-sec-devsecops.yml'
        $text | Should Match 'trivy\s+fs'
        $text | Should Match '0\.58\.1'
        $text | Should Not Match 'docker\s+run[^\r\n]*trivy'
        $text | Should Match '(?m)\$report = dotnet list[^\r\n]*\r?\n\s*if \(\$LASTEXITCODE -ne 0\)'
    }

    It 'retains a distinct TRX result for each test project' {
        $build = Get-Content -Raw (Join-Path $scriptRoot 'Build-DeployPackage.ps1')
        $template = Get-Content -Raw (Join-Path $pipelineRoot 'templates\dotnet-build.yml')
        $build | Should Match "'--logger', 'trx'"
        $build | Should Not Match 'trx;LogFileName=northwind\.trx'
        $build | Should Match '\[string\]\$TestResultsDirectory'
        $template | Should Match 'TestResultsDirectory = .*BUILD_ARTIFACTSTAGINGDIRECTORY'
        $template | Should Match '\$\(Build\.ArtifactStagingDirectory\)/test-results/\*\*/\*\.trx'
    }

    It 'AKS sets an immutable image before apply and supports verified rollback' {
        $text = Read-PipelineText '05-cd-aks-deploy.yml'
        $text | Should Match 'kustomize\s+edit\s+set\s+image'
        $text | Should Match 'kubectl\s+rollout\s+undo'
        $text | Should Match 'expectedBaselineSha'
        $text | Should Match 'aksBaseUrl'
        $text.IndexOf('kustomize edit set image') | Should BeLessThan $text.IndexOf('kubectl apply -k')
        $text | Should Match 'Get-Command kubectl'
        $text | Should Match '(?s)if \(\$env:ACTION -eq ''deploy''\).*?Get-Command kustomize'
    }

    It 'self-hosted demonstration demands the correct OS and Windows carrier' {
        $text = Read-PipelineText '01b-ci-selfhosted-agent-demo.yml'
        $text | Should Match 'WindowsSandbox'
        $text | Should Match 'Agent\.OS\s+-equals\s+Windows_NT'
        $text | Should Match 'OS_CARRIER\s+-equals\s+WindowsSandbox'
        $text | Should Match 'dotnet\s+--info'
        $text | Should Match 'pwsh\s+-Version'
        $text | Should Match 'az\s+version'
        $text | Should Match 'Get-DemoAgentCapabilities\.ps1'
        $text | Should Match '(?s)catch\s*\{.*?pool.*?permission'
    }

    It 'flag snapshots are published and explicitly supplied again for restoration' {
        $text = Read-PipelineText '04b-cd-feature-flags-ring.yml'
        $text | Should Match 'Manage-DemoFeatureFlags\.ps1'
        $text | Should Match 'snapshotPath'
        $text | Should Match 'PublishPipelineArtifact@1'
        $text | Should Match 'SnapshotPath'
        foreach ($action in @('snapshot', 'toggle-banner', 'promote-ring', 'dark-launch', 'restore')) {
            $text | Should Match ([regex]::Escape($action))
        }
    }

    It 'experiment traffic uses the real summary and names the delayed KQL comparison' {
        $text = Read-PipelineText '04c-cd-ab-testing-experiment.yml'
        $text | Should Match 'Generate-AbExperimentTraffic\.ps1'
        $text | Should Match 'experimentRunId'
        $text | Should Match 'observability[/\\]kql-queries\.kql'
    }

    It 'package publishing authenticates and verifies an isolated Release or Local view' {
        $text = Read-PipelineText '08-pkg-publish-artifacts.yml'
        $text | Should Match 'NuGetAuthenticate@1'
        $text | Should Match '@Release'
        $text | Should Match '@Local'
        $text | Should Match 'NUGET_PACKAGES'
        $text | Should Not Match '--skip-duplicate'
    }

    It 'promotes with the supported PATCH API and pins the pricing package to the selected view' {
        $text = Read-PipelineText '08-pkg-publish-artifacts.yml'
        $text | Should Match "Method Patch"
        $text | Should Match "path\s*=\s*['""]/views/-['""]"
        $text | Should Match 'packageSourceMapping'
        $text | Should Match '\.nupkg\.metadata'
    }

    It 'feedback restores diagnostics in finally and creates a bug only after live evidence' {
        $text = Read-PipelineText '09-ci-test-bug-feedback.yml'
        $helperPath = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        $helper = if (Test-Path $helperPath) { Get-Content -Raw $helperPath } else { '' }
        $text | Should Match 'Invoke-DemoBugFeedback\.ps1'
        $helper | Should Match 'finally\s*\{'
        $helper | Should Match 'Diagnostics__EnableSimulation'
        $helper | Should Match "'monitor', 'log-analytics', 'query'"
        $helper | Should Match "'boards', 'work-item', 'create'"
        $text | Should Match 'AZURE_DEVOPS_EXT_PAT'
        $helper.IndexOf("'monitor', 'log-analytics', 'query'") | Should BeLessThan $helper.IndexOf("'boards', 'work-item', 'create'")
    }

    It 'the named demo scripts and KQL file are present' {
        foreach ($file in @(
            'Build-DeployPackage.ps1', 'Deploy-WebAppSlot.ps1', 'Invoke-DemoTraffic.ps1',
            'Generate-DemoData.ps1', 'Manage-DemoFeatureFlags.ps1',
            'Generate-AbExperimentTraffic.ps1', 'Test-CiArtifact.ps1'
        )) {
            (Test-Path -LiteralPath (Join-Path $scriptRoot $file) -PathType Leaf) | Should Be $true
        }
        (Test-Path -LiteralPath (Join-Path $appRoot 'observability\kql-queries.kql') -PathType Leaf) | Should Be $true
    }

    It 'does not hardcode a PAT or a real Azure DevOps organization URL' {
        foreach ($name in $pipelines) {
            $text = Read-PipelineText $name
            $text | Should Not Match '(?i)(personal.?access.?token|AZURE_DEVOPS_EXT_PAT)\s*[:=]\s*[''"][A-Za-z0-9]{30,}[''"]'
            $text | Should Not Match 'https://dev\.azure\.com/(?!org[/>])[A-Za-z0-9][A-Za-z0-9-]+'
        }
    }
}

Describe 'Self-hosted carrier capabilities' {
    It 'reads only the selected agent and exposes only safe capability values' {
        $helper = Join-Path $scriptRoot 'Get-DemoAgentCapabilities.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        Mock Invoke-RestMethod {
            if ($Uri -match '/pools\?') {
                [pscustomobject]@{ value = @([pscustomobject]@{ id = 7; name = 'sandbox' }) }
            }
            elseif ($Uri -match '/pools/7/agents/42\?includeCapabilities=true') {
                [pscustomobject]@{
                    systemCapabilities = [pscustomobject]@{ 'Agent.OS' = 'Windows_NT'; OS_CARRIER = 'Linux' }
                    userCapabilities = [pscustomobject]@{ OS_CARRIER = 'WindowsSandbox'; DOCKER_DAEMON = 'true'; SECRET = 'do-not-print' }
                }
            }
            else { throw "Unexpected request: $Uri" }
        }
        $oldToken = $env:SYSTEM_ACCESSTOKEN
        try {
            $env:SYSTEM_ACCESSTOKEN = 'test-job-token'
            $caps = & $helper -CollectionUrl 'https://dev.azure.com/org/' -PoolName 'sandbox' -AgentId '42'
            $caps.AgentOS | Should Be 'Windows_NT'
            $caps.Carrier | Should Be 'WindowsSandbox'
            $caps.DockerDaemon | Should Be 'true'
            ($caps.PSObject.Properties.Name -contains 'SECRET') | Should Be $false
        }
        finally { $env:SYSTEM_ACCESSTOKEN = $oldToken }
    }

    It 'masks unexpected user-defined capability values before printing' {
        $helper = Join-Path $scriptRoot 'Get-DemoAgentCapabilities.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        Mock Invoke-RestMethod {
            if ($Uri -match '/pools\?') {
                [pscustomobject]@{ value = @([pscustomobject]@{ id = 7; name = 'sandbox' }) }
            }
            else {
                [pscustomobject]@{
                    systemCapabilities = [pscustomobject]@{ 'Agent.OS' = 'Linux' }
                    userCapabilities = [pscustomobject]@{ OS_CARRIER = 'sensitive'; DOCKER_DAEMON = 'sensitive' }
                }
            }
        }
        $oldToken = $env:SYSTEM_ACCESSTOKEN
        try {
            $env:SYSTEM_ACCESSTOKEN = 'test-job-token'
            $caps = & $helper -CollectionUrl 'https://dev.azure.com/org/' -PoolName 'sandbox' -AgentId '42'
            $caps.Carrier | Should Be '<unavailable>'
            $caps.DockerDaemon | Should Be '<unavailable>'
        }
        finally { $env:SYSTEM_ACCESSTOKEN = $oldToken }
    }
}

Describe 'Shared application and package version contract' {
    It 'resolves auto and accepts explicit normalized prerelease versions' {
        $helper = Join-Path $scriptRoot 'Resolve-DemoVersion.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        (& $helper -Version 'auto' -BuildId '42').Version | Should Be '1.1.42'
        (& $helper -Version '2.3.4-rc.2' -BuildId '42').Version | Should Be '2.3.4-rc.2'
    }

    It 'rejects build metadata and versions that NuGet would normalize or reject' {
        $helper = Join-Path $scriptRoot 'Resolve-DemoVersion.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        foreach ($version in @('01.2.3', '1.02.3', '1.2.03', '1.2.3-rc.01',
            '1.2.3-alpha..1', '1.2.3+', '1.2.3+build.5', '1.2.3-rc+meta',
            '1.2.3-', '1.2.2147483648')) {
            $rejected = $false
            try { & $helper -Version $version -BuildId '42' | Out-Null }
            catch { $rejected = $true }
            if (-not $rejected) { throw "Accepted unsafe version: $version" }
        }
    }

    It 'supports large build IDs without exceeding assembly version component limits' {
        $helper = Join-Path $scriptRoot 'Resolve-DemoVersion.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $normal = & $helper -Version 'auto' -BuildId '42'
        $large = & $helper -Version 'auto' -BuildId '100000'
        $normal.RequiresAssemblyVersionOverride | Should Be $false
        $large.Version | Should Be '1.1.100000'
        $large.RequiresAssemblyVersionOverride | Should Be $true
        $image = Read-PipelineText '02-ci-container-acr.yml'
        $image | Should Match 'SourceRevisionArgument'
        $image | Should Match 'AssemblyVersion=0\.0\.0\.0'
        $package = Get-Content -Raw (Join-Path $scriptRoot 'Build-DeployPackage.ps1')
        $package | Should Match 'RequiresAssemblyVersionOverride'
    }

    It 'rejects invalid automatic build identifiers' {
        $helper = Join-Path $scriptRoot 'Resolve-DemoVersion.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        foreach ($buildId in @('', '01', '-1', 'not-a-number')) {
            $rejected = $false
            try { & $helper -Version 'auto' -BuildId $buildId | Out-Null }
            catch { $rejected = $true }
            if (-not $rejected) { throw "Accepted invalid build ID: '$buildId'" }
        }
    }

    It 'uses the same version resolver for CI, images, packages and artifact verification' {
        foreach ($file in @(
            (Join-Path $pipelineRoot 'templates\dotnet-build.yml'),
            (Join-Path $pipelineRoot '02-ci-container-acr.yml'),
            (Join-Path $pipelineRoot '08-pkg-publish-artifacts.yml'),
            (Join-Path $scriptRoot 'Build-DeployPackage.ps1'),
            (Join-Path $scriptRoot 'Test-CiArtifact.ps1')
        )) {
            (Get-Content -LiteralPath $file -Raw).Contains('Resolve-DemoVersion.ps1') | Should Be $true
        }
    }
}

Describe 'CI artifact identity' {
    function New-CiFixture {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $zip = Join-Path $directory 'northwind-orderops-1.1.42.zip'
        [IO.File]::WriteAllText($zip, 'hello', [Text.UTF8Encoding]::new($false))
        @{
            version = '1.1.42'
            sourceSha = '0123456789abcdef0123456789abcdef01234567'
            package = 'northwind-orderops-1.1.42.zip'
            sha256 = '2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824'
        } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $directory 'manifest.json') -Encoding utf8
        return $directory
    }

    It 'accepts the exact source SHA and unchanged package' {
        $helper = Join-Path $scriptRoot 'Test-CiArtifact.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $directory = New-CiFixture
        try {
            $artifact = & $helper -ArtifactPath $directory -ExpectedSha '0123456789abcdef0123456789abcdef01234567'
            $artifact.Version | Should Be '1.1.42'
            $artifact.PackagePath | Should Be (Join-Path $directory 'northwind-orderops-1.1.42.zip')
        }
        finally { Remove-Item -LiteralPath $directory -Recurse -Force }
    }

    It 'rejects a package selected from a different source commit' {
        $helper = Join-Path $scriptRoot 'Test-CiArtifact.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $directory = New-CiFixture
        try {
            $rejected = $false
            try { & $helper -ArtifactPath $directory -ExpectedSha '1111111111111111111111111111111111111111' }
            catch { $rejected = $true }
            $rejected | Should Be $true
        }
        finally { Remove-Item -LiteralPath $directory -Recurse -Force }
    }

    It 'rejects changed package bytes even when metadata is unchanged' {
        $helper = Join-Path $scriptRoot 'Test-CiArtifact.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $directory = New-CiFixture
        try {
            [IO.File]::WriteAllText((Join-Path $directory 'northwind-orderops-1.1.42.zip'), 'tampered')
            $rejected = $false
            try { & $helper -ArtifactPath $directory -ExpectedSha '0123456789abcdef0123456789abcdef01234567' }
            catch { $rejected = $true }
            $rejected | Should Be $true
        }
        finally { Remove-Item -LiteralPath $directory -Recurse -Force }
    }
}

Describe 'Deployment identity checks' {
    It 'accepts the exact application version and full source SHA' {
        $helper = Join-Path $scriptRoot 'Assert-DemoInfo.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        Mock Invoke-RestMethod {
            [pscustomobject]@{ version = '1.1.42'; gitSha = '0123456789abcdef0123456789abcdef01234567' }
        }
        $actual = & $helper -BaseUrl 'https://example.invalid' -ExpectedVersion '1.1.42' `
            -ExpectedSha '0123456789abcdef0123456789abcdef01234567' -RetryCount 1
        $actual.version | Should Be '1.1.42'
    }

    It 'rejects a shortened SHA rather than accepting a prefix' {
        $helper = Join-Path $scriptRoot 'Assert-DemoInfo.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        Mock Invoke-RestMethod { [pscustomobject]@{ version = '1.1.42'; gitSha = '0123456' } }
        $rejected = $false
        try {
            & $helper -BaseUrl 'https://example.invalid' -ExpectedVersion '1.1.42' `
                -ExpectedSha '0123456789abcdef0123456789abcdef01234567' -RetryCount 1
        }
        catch { $rejected = $true }
        $rejected | Should Be $true
    }

    It 'rejects a different semantic version even when it has the same prefix' {
        $helper = Join-Path $scriptRoot 'Assert-DemoInfo.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        Mock Invoke-RestMethod {
            [pscustomobject]@{ version = '1.1.420'; gitSha = '0123456789abcdef0123456789abcdef01234567' }
        }
        $rejected = $false
        try {
            & $helper -BaseUrl 'https://example.invalid' -ExpectedVersion '1.1.42' `
                -ExpectedSha '0123456789abcdef0123456789abcdef01234567' -RetryCount 1
        }
        catch { $rejected = $true }
        $rejected | Should Be $true
    }
}

Describe 'Live swap probe' -Tags 'FixRound1' {
    function Start-InfoServer([string]$Directory, [string]$Sha) {
        $portFile = Join-Path $Directory 'port'
        $stopFile = Join-Path $Directory 'stop-server'
        $job = Start-Job -ArgumentList $portFile, $stopFile, $Sha -ScriptBlock {
            param($portFile, $stopFile, $sha)
            $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
            $listener.Start()
            [IO.File]::WriteAllText($portFile, [string]$listener.LocalEndpoint.Port)
            try {
                while (-not (Test-Path -LiteralPath $stopFile)) {
                    if (-not $listener.Pending()) { Start-Sleep -Milliseconds 20; continue }
                    $client = $listener.AcceptTcpClient()
                    try {
                        $stream = $client.GetStream()
                        $stream.ReadTimeout = 3000
                        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::ASCII, $false, 1024, $true)
                        do { $line = $reader.ReadLine() } while ($line)
                        $body = '{"slot":"production","version":"1.1.42","gitSha":"' + $sha + '"}'
                        $bodyBytes = [Text.Encoding]::UTF8.GetBytes($body)
                        $header = "HTTP/1.1 200 OK`r`nContent-Type: application/json`r`nContent-Length: $($bodyBytes.Length)`r`nConnection: close`r`n`r`n"
                        $headerBytes = [Text.Encoding]::ASCII.GetBytes($header)
                        $stream.Write($headerBytes, 0, $headerBytes.Length)
                        $stream.Write($bodyBytes, 0, $bodyBytes.Length)
                        $stream.Flush()
                    }
                    finally { $client.Dispose() }
                }
            }
            finally { $listener.Stop() }
        }
        $deadline = (Get-Date).AddSeconds(10)
        while (-not (Test-Path -LiteralPath $portFile) -and (Get-Date) -lt $deadline) {
            if ($job.State -ne 'Running') { break }
            Start-Sleep -Milliseconds 50
        }
        if (-not (Test-Path -LiteralPath $portFile)) {
            Stop-Job $job -ErrorAction SilentlyContinue
            Remove-Job $job -Force
            throw 'Local test server did not start.'
        }
        [pscustomobject]@{ Job = $job; StopFile = $stopFile; Port = [int](Get-Content $portFile -Raw) }
    }

    It 'signals readiness and stops after the swap without losing probe failures' {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $server = $null
        $probe = $null
        try {
            $sha = '0123456789abcdef0123456789abcdef01234567'
            $server = Start-InfoServer $directory $sha
            $ready = Join-Path $directory 'ready'
            $stop = Join-Path $directory 'stop-probe'
            $path = Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1'
            $probe = Start-Job -ArgumentList $path, $server.Port, $ready, $stop, $sha -ScriptBlock {
                param($path, $port, $ready, $stop, $sha)
                & $path -BaseUrl "http://127.0.0.1:$port" -DurationSeconds 20 -IntervalMilliseconds 30 `
                    -FailUnderPercent 100 -ExpectedShas @($sha) -RequireExactSha -ReadyFile $ready -StopFile $stop
            }
            $deadline = (Get-Date).AddSeconds(10)
            while (-not (Test-Path $ready) -and (Get-Date) -lt $deadline -and $probe.State -eq 'Running') {
                Start-Sleep -Milliseconds 50
            }
            (Test-Path -LiteralPath $ready) | Should Be $true
            $probe.State | Should Be 'Running'
            [IO.File]::WriteAllText($stop, '')
            $null = Wait-Job $probe -Timeout 10
            $probe.State | Should Be 'Completed'
        }
        finally {
            if ($probe) { Stop-Job $probe -ErrorAction SilentlyContinue; Remove-Job $probe -Force }
            if ($server) {
                [IO.File]::WriteAllText($server.StopFile, '')
                $null = Wait-Job $server.Job -Timeout 3
                Stop-Job $server.Job -ErrorAction SilentlyContinue
                Remove-Job $server.Job -Force
            }
            Remove-Item -LiteralPath $directory -Recurse -Force
        }
    }

    It 'does not treat a shortened SHA as an exact expected production SHA' {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $server = $null
        try {
            $server = Start-InfoServer $directory '0123456'
            $rejected = $false
            try {
                & (Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1') -BaseUrl "http://127.0.0.1:$($server.Port)" `
                    -MaxRequests 1 -IntervalMilliseconds 0 -FailUnderPercent 100 `
                    -ExpectedShas @('0123456789abcdef0123456789abcdef01234567') -RequireExactSha
            }
            catch { $rejected = $_.Exception.Message -like '*below 100%*' }
            $rejected | Should Be $true
        }
        finally {
            if ($server) {
                [IO.File]::WriteAllText($server.StopFile, '')
                $null = Wait-Job $server.Job -Timeout 3
                Stop-Job $server.Job -ErrorAction SilentlyContinue
                Remove-Job $server.Job -Force
            }
            Remove-Item -LiteralPath $directory -Recurse -Force
        }
    }

    It 'fails a canary histogram when the candidate SHA never receives traffic' {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $server = $null
        try {
            $baseline = '0123456789abcdef0123456789abcdef01234567'
            $candidate = '1111111111111111111111111111111111111111'
            $server = Start-InfoServer $directory $baseline
            $rejected = $false
            try {
                & (Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1') -BaseUrl "http://127.0.0.1:$($server.Port)" `
                    -MaxRequests 2 -IntervalMilliseconds 0 -FailUnderPercent 100 `
                    -ExpectedShas @($baseline, $candidate) -RequireExactSha -RequireSha $candidate
            }
            catch { $rejected = $_.Exception.Message -like '*Required SHA*' }
            $rejected | Should Be $true
        }
        finally {
            if ($server) {
                [IO.File]::WriteAllText($server.StopFile, '')
                $null = Wait-Job $server.Job -Timeout 3
                Stop-Job $server.Job -ErrorAction SilentlyContinue
                Remove-Job $server.Job -Force
            }
            Remove-Item -LiteralPath $directory -Recurse -Force
        }
    }

    It 'rejects a crossed version and SHA pair even when both are individually allowed' {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $server = $null
        try {
            $baseline = '0123456789abcdef0123456789abcdef01234567'
            $candidate = '1111111111111111111111111111111111111111'
            $server = Start-InfoServer $directory $baseline
            $common = @{
                BaseUrl = "http://127.0.0.1:$($server.Port)"
                MaxRequests = 1
                IntervalMilliseconds = 0
                FailUnderPercent = 100
                ExpectedShas = @($baseline, $candidate)
                RequireExactSha = $true
            }
            & (Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1') @common `
                -ExpectedVersionBySha @{ $baseline = '1.1.42'; $candidate = '1.1.43' } | Out-Null
            $rejected = $false
            $common.FailUnderPercent = 0
            try {
                & (Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1') @common `
                    -ExpectedVersionBySha @{ $baseline = '1.1.43'; $candidate = '1.1.42' }
            }
            catch { $rejected = $_.Exception.Message -like '*version/SHA identity*' }
            $rejected | Should Be $true
        }
        finally {
            if ($server) {
                [IO.File]::WriteAllText($server.StopFile, '')
                $null = Wait-Job $server.Job -Timeout 3
                Stop-Job $server.Job -ErrorAction SilentlyContinue
                Remove-Job $server.Job -Force
            }
            Remove-Item -LiteralPath $directory -Recurse -Force
        }
    }

}

Describe 'Feature flag snapshot and targeting' {
        function global:az {
            $arguments = @($args)
            if ($arguments[0..2] -join ' ' -notin @('appconfig kv show', 'appconfig kv set')) {
                throw "Unexpected Azure CLI call in feature flag test: $($arguments[0..2] -join ' ')"
            }
            if ($arguments -contains '--label') { throw 'The demo must target only the null label.' }
            $key = $arguments[[array]::IndexOf($arguments, '--key') + 1]
            if ($arguments[2] -eq 'show') {
                if (-not $global:FlagFixture.ContainsKey($key)) { $global:LASTEXITCODE = 1; return }
                $global:LASTEXITCODE = 0
                return $global:FlagFixture[$key] | ConvertTo-Json -Depth 30 -Compress
            }
            $global:FlagWrites++
            $entry = $global:FlagFixture[$key]
            $entry.value = $arguments[[array]::IndexOf($arguments, '--value') + 1]
            $entry.content_type = $arguments[[array]::IndexOf($arguments, '--content-type') + 1]
            $descriptionIndex = [array]::IndexOf($arguments, '--description')
            $entry.description = if ($descriptionIndex -ge 0) { $arguments[$descriptionIndex + 1] } else { $null }
            $tagsIndex = [array]::IndexOf($arguments, '--tags')
            if ($tagsIndex -lt 0) { throw 'A write must explicitly preserve or clear tags.' }
            $entry.tags = @{}
            for ($i = $tagsIndex + 1; $i -lt $arguments.Count -and $arguments[$i] -notlike '--*'; $i++) {
                if ($arguments[$i] -ne '') {
                    $parts = $arguments[$i] -split '=', 2
                    $entry.tags[$parts[0]] = if ($parts.Count -eq 1) { '' } else { $parts[1] }
                }
            }
            $global:LASTEXITCODE = 0
        }

        function New-FlagFixture {
            $flags = @{}
            foreach ($name in @('BulkDiscountCalculator', 'ExpressCheckoutUI', 'DarkLaunchRecommendations')) {
                $value = [ordered]@{ id = $name; description = 'Keep this description'; enabled = $true }
                if ($name -eq 'ExpressCheckoutUI') {
                    $value.conditions = @{
                        client_filters = @(
                            @{
                                name = 'Microsoft.Targeting'
                                parameters = @{
                                    Audience = @{
                                        Users = @('alice')
                                        Groups = @(@{ Name = 'Staff'; RolloutPercentage = 75 })
                                        DefaultRolloutPercentage = 25
                                    }
                                }
                            }
                            @{ name = 'Contoso.Custom'; parameters = @{ untouched = 'yes' } }
                        )
                    }
                }
                $key = ".appconfig.featureflag/$name"
                $flags[$key] = @{
                    key = $key; label = $null; locked = $false
                    value = ($value | ConvertTo-Json -Depth 30 -Compress)
                    content_type = 'application/vnd.microsoft.appconfig.ff+json;charset=utf-8'
                    description = 'Keep metadata description'
                    tags = @{ training = 'ring'; owner = 'team=one' }
                }
            }
            return $flags
        }

        BeforeEach {
            $global:FlagFixture = New-FlagFixture
            $global:FlagWrites = 0
            $global:FlagTestDirectory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path $global:FlagTestDirectory | Out-Null
        }
        AfterEach {
            Remove-Item -LiteralPath $global:FlagTestDirectory -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Variable FlagFixture, FlagWrites, FlagTestDirectory -Scope Global -ErrorAction SilentlyContinue
        }
        AfterAll { Remove-Item Function:\az -Force -ErrorAction SilentlyContinue }

        It 'restores exact null-label values, content types and tags for all three flags' {
            $helper = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
            if (-not (Test-Path $helper)) { $false | Should Be $true; return }
            $path = Join-Path $global:FlagTestDirectory 'flags.json'
            $original = $global:FlagFixture | ConvertTo-Json -Depth 30 | ConvertFrom-Json -AsHashtable
            & $helper -Action snapshot -StoreName classroom -SnapshotPath $path
            & $helper -Action toggle-banner -StoreName classroom -TargetState disabled
            & $helper -Action promote-ring -StoreName classroom -Ring 100
            & $helper -Action dark-launch -StoreName classroom -TargetState disabled
            & $helper -Action restore -StoreName classroom -SnapshotPath $path
            foreach ($key in $original.Keys) {
                $global:FlagFixture[$key].value | Should Be $original[$key].value
                $global:FlagFixture[$key].content_type | Should Be $original[$key].content_type
                $global:FlagFixture[$key].description | Should Be $original[$key].description
                $global:FlagFixture[$key].tags.training | Should Be 'ring'
                $global:FlagFixture[$key].tags.owner | Should Be 'team=one'
            }
        }

        It 'sets Beta, 50 and 100 rings without discarding unrelated users, groups or filters' {
            $helper = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
            if (-not (Test-Path $helper)) { $false | Should Be $true; return }
            $key = '.appconfig.featureflag/ExpressCheckoutUI'
            foreach ($ring in @('Beta', '50', '100')) {
                $global:FlagFixture = New-FlagFixture
                & $helper -Action promote-ring -StoreName classroom -Ring $ring
                $value = $global:FlagFixture[$key].value | ConvertFrom-Json -AsHashtable
                $filters = @($value.conditions.client_filters)
                $audience = $filters[0].parameters.Audience
                $expected = if ($ring -eq 'Beta') { 0 } else { [int]$ring }
                $audience.DefaultRolloutPercentage | Should Be $expected
                ($audience.Users -contains 'alice') | Should Be $true
                ($audience.Users -contains 'beta') | Should Be $true
                (@($audience.Groups | Where-Object Name -eq 'Staff')).Count | Should Be 1
                (@($audience.Groups | Where-Object { $_.Name -eq 'Beta' -and $_.RolloutPercentage -eq 100 })).Count | Should Be 1
                $filters[1].parameters.untouched | Should Be 'yes'
                $global:FlagFixture[$key].tags.owner | Should Be 'team=one'
            }
        }

        It 'checks every flag for locks before restoring any of them' {
            $helper = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
            if (-not (Test-Path $helper)) { $false | Should Be $true; return }
            $path = Join-Path $global:FlagTestDirectory 'flags.json'
            & $helper -Action snapshot -StoreName classroom -SnapshotPath $path
            $global:FlagFixture['.appconfig.featureflag/ExpressCheckoutUI'].locked = $true
            $global:FlagWrites = 0
            $rejected = $false
            try { & $helper -Action restore -StoreName classroom -SnapshotPath $path }
            catch { $rejected = $true }
            $rejected | Should Be $true
            $global:FlagWrites | Should Be 0
        }

        It 'rejects a snapshot from another store before making changes' {
            $helper = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
            if (-not (Test-Path $helper)) { $false | Should Be $true; return }
            $path = Join-Path $global:FlagTestDirectory 'flags.json'
            & $helper -Action snapshot -StoreName classroom -SnapshotPath $path
            $global:FlagWrites = 0
            $rejected = $false
            try { & $helper -Action restore -StoreName 'another-store' -SnapshotPath $path }
            catch { $rejected = $true }
            $rejected | Should Be $true
            $global:FlagWrites | Should Be 0
        }

        It 'handles flags with null or empty tag collections' {
            $helper = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
            if (-not (Test-Path $helper)) { $false | Should Be $true; return }
            $path = Join-Path $global:FlagTestDirectory 'flags.json'
            $global:FlagFixture['.appconfig.featureflag/BulkDiscountCalculator'].tags = $null
            $global:FlagFixture['.appconfig.featureflag/DarkLaunchRecommendations'].tags = @{}
            & $helper -Action snapshot -StoreName classroom -SnapshotPath $path
            & $helper -Action toggle-banner -StoreName classroom -TargetState disabled
            & $helper -Action restore -StoreName classroom -SnapshotPath $path
            $global:FlagFixture['.appconfig.featureflag/BulkDiscountCalculator'].tags.Count | Should Be 0
            $global:FlagFixture['.appconfig.featureflag/DarkLaunchRecommendations'].tags.Count | Should Be 0
        }
    }

Describe 'A/B experiment traffic' {
    function Start-ExperimentServer([string]$Directory, [string]$Mode) {
        $portFile = Join-Path $Directory 'experiment-port'
        $stopFile = Join-Path $Directory 'experiment-stop'
        $job = Start-Job -ArgumentList $portFile, $stopFile, $Mode -ScriptBlock {
            param($portFile, $stopFile, $mode)
            $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
            $listener.Start()
            [IO.File]::WriteAllText($portFile, [string]$listener.LocalEndpoint.Port)
            $sessions = @{}
            $orderRequests = 0
            $infoRequests = 0
            $previewRequests = 0
            try {
                while (-not (Test-Path -LiteralPath $stopFile)) {
                    if (-not $listener.Pending()) { Start-Sleep -Milliseconds 5; continue }
                    $client = $listener.AcceptTcpClient()
                    try {
                        $stream = $client.GetStream()
                        $stream.ReadTimeout = 3000
                        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::ASCII, $false, 1024, $true)
                        $request = $reader.ReadLine()
                        if (-not $request) { continue }
                        $path = $request.Split(' ')[1]
                        $cookie = ''
                        while ($line = $reader.ReadLine()) {
                            if ($line -match '^Cookie:\s*(.*)$') { $cookie = $Matches[1] }
                        }
                        $setCookie = ''
                        if ($path -like '/api/info*') {
                            $infoRequests++
                            $sha = if ($mode -eq 'drift' -and $infoRequests -ge 3) { 'a' * 40 } else { '0' * 40 }
                            $body = @{
                                gitSha = $sha; version = '1.1.42'; slot = 'production'
                                features = @{ BulkDiscountCalculator = $false; ExpressCheckoutUI = $true; DarkLaunchRecommendations = $true }
                            } | ConvertTo-Json -Compress
                        }
                        elseif ($path -like '/api/experiments/summary*') {
                            $classic = @($sessions.Values | Where-Object Variant -eq 'classic').Count
                            $express = @($sessions.Values | Where-Object Variant -eq 'express').Count
                            $body = @{
                                enabled = $mode -ne 'disabled'; runId = 'q4-demo-01'
                                variants = @(
                                    @{ variant = 'Classic'; impressions = $classic; conversions = 0 }
                                    @{ variant = 'Express'; impressions = $express; conversions = 0 }
                                )
                            } | ConvertTo-Json -Depth 10 -Compress
                        }
                        elseif ($path -like '/orders/new*') {
                            $orderRequests++
                            if ($path -match '[?&]variant=') { $previewRequests++ }
                            $sessionId = if ($cookie -match '(?:^|;\s*)nw_checkout_session=([^;]+)') { $Matches[1] } else { '' }
                            if (-not $sessionId) {
                                $next = if ($mode -eq 'duplicate') { 1 } else { $sessions.Count + 1 }
                                $sessionId = '{0:x32}' -f $next
                                $setCookie = "Set-Cookie: nw_checkout_session=$sessionId; Path=/; HttpOnly`r`n"
                            }
                            if (-not $sessions.ContainsKey($sessionId)) {
                                $sessions[$sessionId] = @{
                                    Variant = if ($sessions.Count % 2 -eq 0) { 'classic' } else { 'express' }
                                    Visits = 0
                                }
                            }
                            $session = $sessions[$sessionId]
                            $session.Visits++
                            $variant = $session.Variant
                            if ($mode -eq 'flip' -and $session.Visits -gt 1) {
                                $variant = if ($variant -eq 'classic') { 'express' } else { 'classic' }
                            }
                            $body = "<p data-experiment-assignment>Experiment</p><form data-order-form=`"$variant`"></form>"
                        }
                        else { throw "Unexpected test request: $path" }
                        $bodyBytes = [Text.Encoding]::UTF8.GetBytes($body)
                        $header = "HTTP/1.1 200 OK`r`nContent-Type: text/html; charset=utf-8`r`n${setCookie}Content-Length: $($bodyBytes.Length)`r`nConnection: close`r`n`r`n"
                        if ($path -like '/api/*') { $header = $header.Replace('text/html', 'application/json') }
                        $headerBytes = [Text.Encoding]::ASCII.GetBytes($header)
                        $stream.Write($headerBytes, 0, $headerBytes.Length)
                        $stream.Write($bodyBytes, 0, $bodyBytes.Length)
                        $stream.Flush()
                    }
                    finally { $client.Dispose() }
                }
                [pscustomobject]@{
                    OrderRequests = $orderRequests
                    InfoRequests = $infoRequests
                    PreviewRequests = $previewRequests
                    DistinctSessions = $sessions.Count
                }
            }
            finally { $listener.Stop() }
        }
        $deadline = (Get-Date).AddSeconds(10)
        while (-not (Test-Path -LiteralPath $portFile) -and (Get-Date) -lt $deadline) {
            if ($job.State -ne 'Running') { break }
            Start-Sleep -Milliseconds 50
        }
        if (-not (Test-Path -LiteralPath $portFile)) {
            Stop-Job $job -ErrorAction SilentlyContinue
            Remove-Job $job -Force
            throw 'Local experiment server did not start.'
        }
        [pscustomobject]@{ Job = $job; StopFile = $stopFile; Port = [int](Get-Content $portFile -Raw) }
    }

    function Stop-ExperimentServer($Server) {
        [IO.File]::WriteAllText($Server.StopFile, '')
        $finished = Wait-Job $Server.Job -Timeout 10
        if (-not $finished) { Stop-Job $Server.Job }
        try {
            if ($Server.Job.State -ne 'Completed') { throw 'Local experiment server failed or timed out.' }
            return Receive-Job $Server.Job -ErrorAction Stop
        }
        finally { Remove-Job $Server.Job -Force }
    }

    BeforeEach {
        $global:ExperimentTestDirectory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $global:ExperimentTestDirectory | Out-Null
        $global:ExperimentServer = $null
    }
    AfterEach {
        if ($global:ExperimentServer) { $null = Stop-ExperimentServer $global:ExperimentServer }
        Remove-Item -LiteralPath $global:ExperimentTestDirectory -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Variable ExperimentServer, ExperimentTestDirectory -Scope Global -ErrorAction SilentlyContinue
    }

    It 'drives 200 distinct stable cookie sessions and reads the real summary' {
        $helper = Join-Path $scriptRoot 'Generate-AbExperimentTraffic.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:ExperimentServer = Start-ExperimentServer $global:ExperimentTestDirectory 'normal'
        $report = & $helper -ProductionBaseUrl "http://127.0.0.1:$($global:ExperimentServer.Port)" `
            -Sessions 200 -ExperimentRunId 'q4-demo-01'
        $report.Sessions | Should Be 200
        $report.Classic | Should Be 100
        $report.Express | Should Be 100
        $report.Summary.variants[0].impressions | Should Be 100
        $stats = Stop-ExperimentServer $global:ExperimentServer
        $global:ExperimentServer = $null
        $stats.DistinctSessions | Should Be 200
        $stats.OrderRequests | Should Be 400
        $stats.PreviewRequests | Should Be 0
        ($stats.InfoRequests -ge 400) | Should Be $true
    }

    It 'refuses a disabled experiment before sending shopper traffic' {
        $helper = Join-Path $scriptRoot 'Generate-AbExperimentTraffic.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:ExperimentServer = Start-ExperimentServer $global:ExperimentTestDirectory 'disabled'
        $rejected = $false
        try { & $helper -ProductionBaseUrl "http://127.0.0.1:$($global:ExperimentServer.Port)" -Sessions 200 -ExperimentRunId 'q4-demo-01' }
        catch { $rejected = $_.Exception.Message -like '*enabled*' }
        $rejected | Should Be $true
        $stats = Stop-ExperimentServer $global:ExperimentServer
        $global:ExperimentServer = $null
        $stats.OrderRequests | Should Be 0
    }

    It 'rejects a session whose assigned variant changes on the second request' {
        $helper = Join-Path $scriptRoot 'Generate-AbExperimentTraffic.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:ExperimentServer = Start-ExperimentServer $global:ExperimentTestDirectory 'flip'
        $rejected = $false
        try { & $helper -ProductionBaseUrl "http://127.0.0.1:$($global:ExperimentServer.Port)" -Sessions 200 -ExperimentRunId 'q4-demo-01' }
        catch { $rejected = $_.Exception.Message -like '*variant*' }
        $rejected | Should Be $true
    }

    It 'rejects a change in production SHA during the experiment' {
        $helper = Join-Path $scriptRoot 'Generate-AbExperimentTraffic.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:ExperimentServer = Start-ExperimentServer $global:ExperimentTestDirectory 'drift'
        $rejected = $false
        try { & $helper -ProductionBaseUrl "http://127.0.0.1:$($global:ExperimentServer.Port)" -Sessions 200 -ExperimentRunId 'q4-demo-01' }
        catch { $rejected = $_.Exception.Message -like '*SHA*' }
        $rejected | Should Be $true
    }

    It 'rejects a duplicate session cookie across simulated shoppers' {
        $helper = Join-Path $scriptRoot 'Generate-AbExperimentTraffic.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:ExperimentServer = Start-ExperimentServer $global:ExperimentTestDirectory 'duplicate'
        $rejected = $false
        try { & $helper -ProductionBaseUrl "http://127.0.0.1:$($global:ExperimentServer.Port)" -Sessions 200 -ExperimentRunId 'q4-demo-01' }
        catch { $rejected = $_.Exception.Message -like '*session*' }
        $rejected | Should Be $true
    }
}

function Start-DelayedBodyServer([string]$Directory, [int]$DelayMilliseconds, [int]$StatusCode) {
    $portFile = Join-Path $Directory 'port'
    $headerFile = Join-Path $Directory 'headers-sent'
    $methodFile = Join-Path $Directory 'method'
    $stopFile = Join-Path $Directory 'stop'
    $job = Start-Job -ArgumentList $portFile, $headerFile, $methodFile, $stopFile, $DelayMilliseconds, $StatusCode -ScriptBlock {
        param($portFile, $headerFile, $methodFile, $stopFile, $delay, $status)
        $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
        $listener.Start()
        [IO.File]::WriteAllText($portFile, [string]$listener.LocalEndpoint.Port)
        try {
            while (-not $listener.Pending()) {
                if (Test-Path -LiteralPath $stopFile) { return }
                Start-Sleep -Milliseconds 20
            }
            $client = $listener.AcceptTcpClient()
            try {
                $stream = $client.GetStream()
                $stream.ReadTimeout = 5000
                $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::ASCII, $false, 1024, $true)
                $request = $reader.ReadLine()
                [IO.File]::WriteAllText($methodFile, $request.Split(' ')[0])
                do { $line = $reader.ReadLine() } while ($line)
                $body = [Text.Encoding]::UTF8.GetBytes('{"ok":true}')
                $header = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $status Test`r`nContent-Type: application/json`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n")
                $stream.Write($header, 0, $header.Length)
                $stream.Flush()
                [IO.File]::WriteAllText($headerFile, 'sent')
                $clock = [Diagnostics.Stopwatch]::StartNew()
                while ($clock.ElapsedMilliseconds -lt $delay -and -not (Test-Path -LiteralPath $stopFile)) {
                    Start-Sleep -Milliseconds 20
                }
                if (-not (Test-Path -LiteralPath $stopFile)) {
                    try { $stream.Write($body, 0, $body.Length); $stream.Flush() } catch { }
                }
            }
            finally { $client.Dispose() }
        }
        finally { $listener.Stop() }
    }
    $deadline = (Get-Date).AddSeconds(10)
    while (-not (Test-Path -LiteralPath $portFile) -and (Get-Date) -lt $deadline) {
        if ($job.State -ne 'Running') { break }
        Start-Sleep -Milliseconds 50
    }
    if (-not (Test-Path -LiteralPath $portFile)) {
        [IO.File]::WriteAllText($stopFile, '')
        if (-not (Wait-Job $job -Timeout 5)) { Stop-Job $job -ErrorAction SilentlyContinue }
        Remove-Job $job -Force
        throw 'Delayed-body test server did not start.'
    }
    [pscustomobject]@{
        Job = $job
        Port = [int](Get-Content -LiteralPath $portFile -Raw)
        HeaderFile = $headerFile
        MethodFile = $methodFile
        StopFile = $stopFile
    }
}

function Stop-DelayedBodyServer($Server) {
    [IO.File]::WriteAllText($Server.StopFile, '')
    if (-not (Wait-Job $Server.Job -Timeout 5)) { Stop-Job $Server.Job -ErrorAction SilentlyContinue }
    Remove-Job $Server.Job -Force
}

Describe 'Test-to-Bug feedback safety' -Tags 'FixRound1', 'FixRound2' {
    function global:az {
        $arguments = @($args)
        $global:LASTEXITCODE = 0
        $operation = $arguments[0..([Math]::Min(3, $arguments.Count - 1))] -join ' '
        $global:FeedbackFixture.Calls.Add($operation)
        if ($arguments[0] -eq 'extension' -and $arguments[1] -eq 'show') {
            if ($env:AZURE_EXTENSION_USE_DYNAMIC_INSTALL -ne 'no') { throw 'Dynamic extension installation must remain disabled.' }
            $extension = $arguments[[array]::IndexOf($arguments, '--name') + 1]
            if ($extension -eq $global:FeedbackFixture.MissingExtension) { $global:LASTEXITCODE = 1 }
            return
        }
        if ($arguments[0] -eq 'webapp' -and $arguments[1] -eq 'show') {
            return @{
                id = '/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/classroom/providers/Microsoft.Web/sites/classroomapp'
                hostNames = @($global:FeedbackFixture.Host)
            } | ConvertTo-Json -Compress
        }
        if ($arguments[0..3] -join ' ' -eq 'webapp config appsettings list') {
            $items = if ($global:FeedbackFixture.Exists) {
                @(@{
                    name = 'Diagnostics__EnableSimulation'
                    value = $global:FeedbackFixture.Value
                    slotSetting = $global:FeedbackFixture.StickyNames -contains 'Diagnostics__EnableSimulation'
                })
            }
            else { @() }
            return ConvertTo-Json -InputObject @($items) -Depth 10 -Compress
        }
        if ($arguments[0..3] -join ' ' -eq 'webapp config appsettings set') {
            $global:FeedbackFixture.Writes++
            $index = [array]::IndexOf($arguments, '--slot-settings')
            if ($index -ge 0) {
                if (-not $global:FeedbackFixture.StickyNames.Contains('Diagnostics__EnableSimulation')) {
                    $null = $global:FeedbackFixture.StickyNames.Add('Diagnostics__EnableSimulation')
                }
            }
            else { $index = [array]::IndexOf($arguments, '--settings') }
            if ($index -lt 0) { throw 'Missing app-setting option.' }
            $global:FeedbackFixture.Exists = $true
            $global:FeedbackFixture.Value = ($arguments[$index + 1] -split '=', 2)[1]
            return
        }
        if ($arguments[0..3] -join ' ' -eq 'webapp config appsettings delete') {
            $global:FeedbackFixture.Writes++
            $global:FeedbackFixture.Exists = $false
            $global:FeedbackFixture.Value = $null
            $global:FeedbackFixture.StickyNames.Remove('Diagnostics__EnableSimulation')
            return
        }
        if ($arguments[0] -eq 'rest') {
            $method = $arguments[[array]::IndexOf($arguments, '--method') + 1]
            if ($method -eq 'get') {
                return @{
                    properties = @{
                        appSettingNames = @($global:FeedbackFixture.StickyNames)
                        connectionStringNames = @('KeepConnection')
                        azureStorageConfigNames = @('KeepStorage')
                    }
                } | ConvertTo-Json -Depth 10 -Compress
            }
            if ($method -eq 'put') {
                $body = $arguments[[array]::IndexOf($arguments, '--body') + 1] | ConvertFrom-Json -AsHashtable
                $global:FeedbackFixture.RestoredSlotProperties = $body.properties
                $global:FeedbackFixture.StickyNames = [Collections.ArrayList]@($body.properties.appSettingNames)
                return
            }
        }
        if ($arguments[0..2] -join ' ' -eq 'monitor log-analytics query') {
            $global:FeedbackFixture.Query = $arguments[[array]::IndexOf($arguments, '--analytics-query') + 1]
            if ($global:FeedbackFixture.QueryCount -lt 0) { $global:LASTEXITCODE = 1; return }
            if ($null -ne $global:FeedbackFixture.QueryJson) { return $global:FeedbackFixture.QueryJson }
            $count = if ($global:FeedbackFixture.QuerySequence.Count -gt 0) {
                $global:FeedbackFixture.QuerySequence.Dequeue()
            }
            else { $global:FeedbackFixture.QueryCount }
            return ConvertTo-Json -InputObject @(@{ evidenceCount = $count }) -Compress
        }
        if ($arguments[0..2] -join ' ' -eq 'boards work-item create') {
            $global:FeedbackFixture.Bugs++
            $global:FeedbackFixture.BugArguments = $arguments
            return @{ id = 42; url = 'https://example.invalid/workitems/42' } | ConvertTo-Json -Compress
        }
        throw "Unexpected Azure CLI call in feedback test: $operation"
    }

    function New-FeedbackParameters {
        @{
            ResourceGroup = 'classroom'
            AppName = 'classroomapp'
            ProductionBaseUrl = 'https://app.example.invalid'
            OrganizationUrl = ('https://dev.azure.com/' + 'example')
            Project = 'Course'
            AreaPath = 'Course\Orders'
            IterationPath = 'Course\Sprint 5'
            WorkspaceId = '11111111-1111-1111-1111-111111111111'
            AppInsightsResourceId = '/subscriptions/00000000-0000-0000-0000-000000000001/resourceGroups/classroom/providers/Microsoft.Insights/components/classroom-ai'
            FaultCount = 3
            ReadinessAttempts = 1
            ReadinessDelaySeconds = 0
            IngestionAttempts = 1
            IngestionDelaySeconds = 0
            AzureCliInvoker = {
                param([string[]]$Arguments, [int]$TimeoutMilliseconds)
                $global:FeedbackFixture.Timeouts.Add($TimeoutMilliseconds)
                $output = @(& az @Arguments)
                [pscustomobject]@{ ExitCode = $global:LASTEXITCODE; StandardOutput = ($output -join "`n") }
            }
            HttpInvoker = {
                param([string]$Uri, [string]$Method, [hashtable]$Headers, [string]$Body, [int]$TimeoutMilliseconds)
                $global:FeedbackFixture.HttpTimeouts.Add($TimeoutMilliseconds)
                if ($Uri -like '*/health/ready*') {
                    if ($global:FeedbackFixture.ReadinessDelayMilliseconds -gt 0) {
                        Start-Sleep -Milliseconds $global:FeedbackFixture.ReadinessDelayMilliseconds
                    }
                    return [pscustomobject]@{ StatusCode = 200; Body = '{"status":"healthy"}' }
                }
                if ($Uri -like '*/api/info*') {
                    $info = @{
                        slot = 'production'
                        diagnostics = @{ enabled = $global:FeedbackFixture.DiagnosticsEnabled }
                        mode = @{ azureMonitor = $true }
                    } | ConvertTo-Json -Depth 10 -Compress
                    return [pscustomobject]@{ StatusCode = 200; Body = $info }
                }
                if ($Uri -like '*/api/diagnostics/simulate*') {
                    $global:FeedbackFixture.TraceParents.Add([string]$Headers['traceparent'])
                    return [pscustomobject]@{ StatusCode = $global:FeedbackFixture.FaultStatus; Body = '{}' }
                }
                throw "Unexpected HTTP request in feedback test: $Uri"
            }
        }
    }

    function Test-StalledFeedback([string]$Method) {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $server = $null
        try {
            $status = if ($Method -eq 'GET') { 200 } else { 500 }
            $server = Start-DelayedBodyServer $directory 12000 $status
            $parameters = New-FeedbackParameters
            $parameters.WorkflowTimeoutSeconds = 3
            $parameters.CleanupTimeoutSeconds = 10
            $defaultHttpInvoker = $parameters.HttpInvoker
            $boundedHttp = Join-Path $scriptRoot 'Invoke-BoundedHttp.ps1'
            $loopbackUri = "http://127.0.0.1:$($server.Port)/test"
            $target = if ($Method -eq 'GET') { '*/health/ready*' } else { '*/api/diagnostics/simulate*' }
            $global:FeedbackLoopbackFailure = ''
            $parameters.HttpInvoker = {
                param([string]$Uri, [string]$Method, [hashtable]$Headers, [string]$Body, [int]$TimeoutMilliseconds)
                if ($Uri -like $target) {
                    try {
                        & $boundedHttp -Uri $loopbackUri -Method $Method -Headers $Headers -Body $Body `
                            -TimeoutMilliseconds $TimeoutMilliseconds
                    }
                    catch {
                        $global:FeedbackLoopbackFailure = $_.Exception.Message
                        throw
                    }
                }
                else {
                    & $defaultHttpInvoker -Uri $Uri -Method $Method -Headers $Headers -Body $Body `
                        -TimeoutMilliseconds $TimeoutMilliseconds
                }
            }.GetNewClosure()
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $rejected = $false
            try { & (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1') @parameters | Out-Null }
            catch { $rejected = $true }
            $clock.Stop()
            $rejected | Should Be $true
            (Test-Path -LiteralPath $server.HeaderFile) | Should Be $true
            (Get-Content -LiteralPath $server.MethodFile -Raw) | Should Be $Method
            $global:FeedbackLoopbackFailure | Should Match '(?i)timed out'
            ($clock.Elapsed.TotalSeconds -lt 10) | Should Be $true
            ($global:FeedbackFixture.Writes -ge 2) | Should Be $true
            $global:FeedbackFixture.Value | Should Be 'false'
            ($global:FeedbackFixture.StickyNames -contains 'Diagnostics__EnableSimulation') | Should Be $true
            $global:FeedbackFixture.Bugs | Should Be 0
        }
        finally {
            if ($server) { Stop-DelayedBodyServer $server }
            Remove-Item -LiteralPath $directory -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Variable FeedbackLoopbackFailure -Scope Global -ErrorAction SilentlyContinue
        }
    }

    BeforeEach {
        $global:PreviousFeedbackToken = [Environment]::GetEnvironmentVariable('AZURE_DEVOPS_EXT_PAT', 'Process')
        $global:PreviousExtensionDirectory = [Environment]::GetEnvironmentVariable('AZURE_EXTENSION_DIR', 'Process')
        $env:AZURE_DEVOPS_EXT_PAT = 'unit-test-token'
        $env:AZURE_EXTENSION_DIR = $PSScriptRoot
        $global:FeedbackFixture = @{
            Calls = [Collections.Generic.List[string]]::new()
            Timeouts = [Collections.Generic.List[int]]::new()
            HttpTimeouts = [Collections.Generic.List[int]]::new()
            QuerySequence = [Collections.Generic.Queue[int]]::new()
            StickyNames = [Collections.ArrayList]@('KeepSticky', 'Diagnostics__EnableSimulation')
            TraceParents = [Collections.Generic.List[string]]::new()
            Exists = $true; Value = 'false'; Writes = 0; Bugs = 0; QueryCount = 3
            Host = 'app.example.invalid'; MissingExtension = ''; FaultStatus = 500
            DiagnosticsEnabled = $true; Query = ''; QueryJson = $null; BugArguments = @(); RestoredSlotProperties = $null
            ReadinessDelayMilliseconds = 0
        }
    }
    AfterEach {
        [Environment]::SetEnvironmentVariable('AZURE_DEVOPS_EXT_PAT', $global:PreviousFeedbackToken, 'Process')
        [Environment]::SetEnvironmentVariable('AZURE_EXTENSION_DIR', $global:PreviousExtensionDirectory, 'Process')
        Remove-Variable FeedbackFixture, PreviousFeedbackToken, PreviousExtensionDirectory -Scope Global -ErrorAction SilentlyContinue
    }
    AfterAll { Remove-Item Function:\az -Force -ErrorAction SilentlyContinue }

    It 'creates a Bug only after correlated 500 evidence and restores a sticky setting' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $parameters = New-FeedbackParameters
        & $helper @parameters | Out-Null
        $global:FeedbackFixture.Bugs | Should Be 1
        ($global:FeedbackFixture.Timeouts | Where-Object { $_ -le 0 -or $_ -gt 45000 }).Count | Should Be 0
        ($global:FeedbackFixture.HttpTimeouts | Where-Object { $_ -le 0 -or $_ -gt 30000 }).Count | Should Be 0
        $global:FeedbackFixture.Value | Should Be 'false'
        ($global:FeedbackFixture.StickyNames -contains 'Diagnostics__EnableSimulation') | Should Be $true
        $global:FeedbackFixture.TraceParents.Count | Should Be 3
        foreach ($traceParent in $global:FeedbackFixture.TraceParents) {
            $traceParent | Should Match '^00-[0-9a-f]{32}-[0-9a-f]{16}-01$'
        }
        $traces = @($global:FeedbackFixture.TraceParents | ForEach-Object { $_.Split('-')[1] } | Select-Object -Unique)
        $traces.Count | Should Be 1
        $parents = @($global:FeedbackFixture.TraceParents | ForEach-Object { $_.Split('-')[2] } | Select-Object -Unique)
        $parents.Count | Should Be 3
        $global:FeedbackFixture.Query | Should Match $traces[0]
        $global:FeedbackFixture.Query | Should Match 'OperationId'
        $global:FeedbackFixture.Query | Should Match ([regex]::Escape($parameters.AppInsightsResourceId))
        ($global:FeedbackFixture.BugArguments -contains 'Course\Orders') | Should Be $true
        ($global:FeedbackFixture.BugArguments -contains 'Course\Sprint 5') | Should Be $true
        $calls = $global:FeedbackFixture.Calls -join "`n"
        $calls.IndexOf('monitor log-analytics query') | Should BeLessThan $calls.IndexOf('boards work-item create')
        $calls | Should Not Match 'unit-test-token'
    }

    It 'restores diagnostics and creates no Bug if live evidence is unavailable' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:FeedbackFixture.StickyNames.Remove('Diagnostics__EnableSimulation')
        $global:FeedbackFixture.QueryCount = -1
        $parameters = New-FeedbackParameters
        $rejected = $false
        try { & $helper @parameters } catch { $rejected = $true }
        $rejected | Should Be $true
        $global:FeedbackFixture.Bugs | Should Be 0
        $global:FeedbackFixture.Value | Should Be 'false'
        ($global:FeedbackFixture.StickyNames -contains 'Diagnostics__EnableSimulation') | Should Be $false
    }

    It 'does not create a Bug when the live query contains no matching requests' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:FeedbackFixture.QueryCount = 0
        $parameters = New-FeedbackParameters
        $rejected = $false
        try { & $helper @parameters } catch { $rejected = $true }
        $rejected | Should Be $true
        $global:FeedbackFixture.Bugs | Should Be 0
        $global:FeedbackFixture.Value | Should Be 'false'
    }

    It 'waits for the complete matching evidence count before creating a Bug' {
        $global:FeedbackFixture.QuerySequence.Enqueue(2)
        $global:FeedbackFixture.QuerySequence.Enqueue(3)
        $parameters = New-FeedbackParameters
        $parameters.IngestionAttempts = 2
        & (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1') @parameters | Out-Null
        @($global:FeedbackFixture.Calls | Where-Object { $_ -like 'monitor log-analytics query*' }).Count | Should Be 2
        $global:FeedbackFixture.Bugs | Should Be 1
        $global:FeedbackFixture.Value | Should Be 'false'
    }

    It 'rejects malformed, missing, duplicate or excessive evidence rows and restores diagnostics' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        foreach ($json in @(
            '[]',
            '[{}]',
            'not-json',
            '[{"evidenceCount":"not-a-number"}]',
            '[{"evidenceCount":"3"}]',
            '[{"evidenceCount":null}]',
            '[{"evidenceCount":3.0}]',
            '[{"evidenceCount":-1}]',
            '[{"evidenceCount":2}]',
            '[{"evidenceCount":4}]',
            '[{"evidenceCount":3},{"evidenceCount":3}]',
            '{"evidenceCount":3}'
        )) {
            $global:FeedbackFixture.QueryJson = $json
            $parameters = New-FeedbackParameters
            $rejected = $false
            try { & $helper @parameters | Out-Null } catch { $rejected = $true }
            $rejected | Should Be $true
            $global:FeedbackFixture.Bugs | Should Be 0
            $global:FeedbackFixture.Value | Should Be 'false'
        }
    }

    It 'uses a separate cleanup budget after the workflow deadline and creates no Bug' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        $global:FeedbackFixture.ReadinessDelayMilliseconds = 1200
        $parameters = New-FeedbackParameters
        $parameters.WorkflowTimeoutSeconds = 1
        $parameters.CleanupTimeoutSeconds = 10
        $rejected = $false
        try { & $helper @parameters | Out-Null }
        catch { $rejected = $_.Exception.Message -match '(?i)deadline|timeout' }
        $rejected | Should Be $true
        ($global:FeedbackFixture.Writes -ge 2) | Should Be $true
        $global:FeedbackFixture.Value | Should Be 'false'
        $global:FeedbackFixture.Bugs | Should Be 0
    }

    It 'restores diagnostics after a readiness GET stalls in the response body' {
        Test-StalledFeedback 'GET'
    }

    It 'restores diagnostics after a diagnostic POST stalls in the response body' {
        Test-StalledFeedback 'POST'
    }

    It 'restores an absent production setting without un-sticking another slot' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:FeedbackFixture.Exists = $false
        $global:FeedbackFixture.Value = $null
        $parameters = New-FeedbackParameters
        & $helper @parameters | Out-Null
        $global:FeedbackFixture.Exists | Should Be $false
        ($global:FeedbackFixture.StickyNames -contains 'Diagnostics__EnableSimulation') | Should Be $true
        ($global:FeedbackFixture.StickyNames -contains 'KeepSticky') | Should Be $true
        $global:FeedbackFixture.RestoredSlotProperties.connectionStringNames[0] | Should Be 'KeepConnection'
        $global:FeedbackFixture.RestoredSlotProperties.azureStorageConfigNames[0] | Should Be 'KeepStorage'
    }

    It 'rejects a production URL not assigned to the selected web app before changing settings' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:FeedbackFixture.Host = 'different.example.invalid'
        $parameters = New-FeedbackParameters
        $rejected = $false
        try { & $helper @parameters } catch { $rejected = $true }
        $rejected | Should Be $true
        $global:FeedbackFixture.Writes | Should Be 0
        $global:FeedbackFixture.Bugs | Should Be 0
    }

    It 'restores diagnostics and creates no Bug if a controlled request is not HTTP 500' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:FeedbackFixture.FaultStatus = 200
        $parameters = New-FeedbackParameters
        $rejected = $false
        try { & $helper @parameters } catch { $rejected = $true }
        $rejected | Should Be $true
        $global:FeedbackFixture.Bugs | Should Be 0
        $global:FeedbackFixture.Value | Should Be 'false'
        $global:FeedbackFixture.Query | Should BeNullOrEmpty
    }

    It 'rejects missing CLI extensions before changing settings' {
        $helper = Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:FeedbackFixture.MissingExtension = 'log-analytics'
        $parameters = New-FeedbackParameters
        $rejected = $false
        try { & $helper @parameters } catch { $rejected = $true }
        $rejected | Should Be $true
        $global:FeedbackFixture.Writes | Should Be 0
    }

    It 'rejects an untrusted relative extension path before changing settings' {
        $env:AZURE_EXTENSION_DIR = 'relative-extension-directory'
        $parameters = New-FeedbackParameters
        $rejected = $false
        try { & (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1') @parameters }
        catch { $rejected = $_.Exception.Message -like '*AZURE_EXTENSION_DIR*' }
        $rejected | Should Be $true
        $global:FeedbackFixture.Writes | Should Be 0
    }
}

Describe 'Fix round 1 pipeline contracts' -Tags 'FixRound1' {
    It 'cleans exactly the selected CI drop immediately before every download' {
        $total = 0
        foreach ($file in Get-ChildItem -LiteralPath $pipelineRoot -Filter '*.yml' -Recurse -File) {
            $text = Get-Content -LiteralPath $file.FullName -Raw
            foreach ($match in [regex]::Matches($text, '(?m)^\s*- download:\s*ciBuild\s*$')) {
                $total++
                $before = $text.Substring(0, $match.Index)
                $before | Should Match '(?m)- template:\s*templates/clean-ci-artifact\.yml\s*$'
            }
        }
        ($total -ge 6) | Should Be $true
        $template = Get-Content -Raw (Join-Path $pipelineRoot 'templates\clean-ci-artifact.yml') -ErrorAction SilentlyContinue
        $template | Should Match 'Clear-CiArtifact\.ps1'
    }

    It 'removes the old drop without touching other CI workspace files' {
        $workspace = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        try {
            $drop = Join-Path $workspace 'ciBuild\drop'
            New-Item -ItemType Directory -Path $drop -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $drop 'old.zip') -Value 'old'
            $keep = Join-Path $workspace 'ciBuild\keep.txt'
            Set-Content -LiteralPath $keep -Value 'keep'
            & (Join-Path $scriptRoot 'Clear-CiArtifact.ps1') -Workspace $workspace
            (Test-Path -LiteralPath $drop) | Should Be $false
            (Test-Path -LiteralPath $keep) | Should Be $true
            & (Join-Path $scriptRoot 'Clear-CiArtifact.ps1') -Workspace $workspace
        }
        finally { Remove-Item -LiteralPath $workspace -Recurse -Force -ErrorAction SilentlyContinue }
    }

    It 'compiles the Plan stage only when plan was explicitly selected' {
        $text = Read-PipelineText '06-iac-terraform-bicep.yml'
        $text | Should Match '(?m)^  - \$\{\{ if eq\(parameters\.action, ''plan''\) \}\}:\r?\n    - stage: Plan\s*$'
        $text | Should Match "ne\(variables\['Build.Reason'\], 'PullRequest'\)"
    }

    It 'propagates the selected manifest version into every swap and canary route check' {
        $blueGreen = Read-PipelineText '03b-cd-blue-green-swap.yml'
        $canary = Read-PipelineText '04-cd-canary-progressive.yml'
        $route = Get-Content -Raw (Join-Path $pipelineRoot 'templates\canary-route.yml')
        $blueGreen | Should Match 'CI_VERSION:\s*\$\(CiVersion\)'
        $blueGreen | Should Match 'BASELINE_VERSION:'
        ([regex]::Matches($blueGreen, 'Assert-DemoInfo\.ps1[^\r\n]*-ExpectedVersion')).Count | Should Be 4
        $blueGreen | Should Match '-ExpectedVersionBySha'
        foreach ($stage in @('Canary10', 'Canary50')) {
            $start = $canary.IndexOf("- stage: $stage")
            $end = $canary.IndexOf("`n  - stage:", $start + 1)
            if ($end -lt 0) { $end = $canary.Length }
            $section = $canary.Substring($start, $end - $start)
            $section | Should Match 'templates/verify-ci-artifact\.yml'
            $section | Should Match 'candidateVersion:\s*\$\(CiVersion\)'
        }
        $route | Should Match 'CANDIDATE_VERSION:\s*\$\{\{\s*parameters\.candidateVersion\s*\}\}'
        $route | Should Match '-ExpectedVersion \$env:CANDIDATE_VERSION'
        $route | Should Match '-ExpectedVersionBySha'
        $route | Should Not Match 'canaryInfo\.version'
    }

    It 'reserves a bounded workflow and cleanup window well inside the job timeout' {
        $pipeline = Read-PipelineText '09-ci-test-bug-feedback.yml'
        $helper = Get-Content -Raw (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1')
        $helper | Should Match '\[ValidateRange\(1,\s*900\)\]\s*\[int\]\s*\$WorkflowTimeoutSeconds\s*=\s*600'
        $helper | Should Match '\[ValidateRange\(1,\s*300\)\]\s*\[int\]\s*\$CleanupTimeoutSeconds\s*=\s*180'
        $pipeline | Should Match 'timeoutInMinutes:\s*(\d+)'
        $minutes = [int]([regex]::Match($pipeline, 'timeoutInMinutes:\s*(\d+)').Groups[1].Value)
        ($minutes * 60 -ge 900 + 300 + 300) | Should Be $true
        $helper | Should Match 'Invoke-BoundedProcess\.ps1'
    }

    It 'terminates a genuinely slow native process at its operation deadline' {
        $bounded = Join-Path $scriptRoot 'Invoke-BoundedProcess.ps1'
        $rejected = $false
        $clock = [Diagnostics.Stopwatch]::StartNew()
        try {
            & $bounded -FilePath (Get-Process -Id $PID).Path `
                -Arguments @('-NoProfile', '-Command', 'Start-Sleep -Seconds 30') -TimeoutMilliseconds 1000
        }
        catch { $rejected = $_.Exception.Message -match '(?i)timed out' }
        $clock.Stop()
        $rejected | Should Be $true
        ($clock.Elapsed.TotalSeconds -lt 10) | Should Be $true
    }

    It 'preserves native stdout and exit status without exposing stderr' {
        $bounded = Join-Path $scriptRoot 'Invoke-BoundedProcess.ps1'
        $result = & $bounded -FilePath (Get-Process -Id $PID).Path `
            -Arguments @('-NoProfile', '-Command', '[Console]::Out.Write("row output"); [Console]::Error.Write("private error"); exit 7') `
            -TimeoutMilliseconds 10000
        $result.ExitCode | Should Be 7
        $result.StandardOutput | Should Be 'row output'
        ($result.PSObject.Properties.Name -contains 'StandardError') | Should Be $false
    }

    It 'points AzureCLI at an explicit trusted extension directory with dynamic install disabled' {
        $pipeline = Read-PipelineText '09-ci-test-bug-feedback.yml'
        $pipeline | Should Not Match 'azureExtensionDirectory'
        ([regex]::Matches($pipeline, '(?m)^\s*AZURE_EXTENSION_DIR:\s*/opt/az400/azure-cli-extensions\s*$')).Count | Should Be 2
        $pipeline | Should Match 'Test-TrustedExtensionDirectory\.ps1'
        $pipeline | Should Match "AZURE_EXTENSION_USE_DYNAMIC_INSTALL:\s*'no'"
    }
}

Describe 'Fix round 2 HTTP deadlines' -Tags 'FixRound2' {
    It 'cancels GET and POST when headers arrive but the response body stalls' {
        foreach ($method in @('GET', 'POST')) {
            $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Path $directory | Out-Null
            $server = $null
            try {
                $server = Start-DelayedBodyServer $directory 5000 200
                $clock = [Diagnostics.Stopwatch]::StartNew()
                $timedOut = $false
                try {
                    & (Join-Path $scriptRoot 'Invoke-BoundedHttp.ps1') `
                        -Uri "http://127.0.0.1:$($server.Port)/test" -Method $method `
                        -Body '{"fault":"http500"}' -TimeoutMilliseconds 1000 | Out-Null
                }
                catch { $timedOut = $_.Exception.Message -match '(?i)timed out' }
                $clock.Stop()
                (Test-Path -LiteralPath $server.HeaderFile) | Should Be $true
                (Get-Content -LiteralPath $server.MethodFile -Raw) | Should Be $method
                $timedOut | Should Be $true
                ($clock.Elapsed.TotalSeconds -lt 4) | Should Be $true
            }
            finally {
                if ($server) { Stop-DelayedBodyServer $server }
                Remove-Item -LiteralPath $directory -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }

    It 'returns a completed HTTP 500 response body for the controlled POST' {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $directory | Out-Null
        $server = $null
        try {
            $server = Start-DelayedBodyServer $directory 0 500
            $response = & (Join-Path $scriptRoot 'Invoke-BoundedHttp.ps1') `
                -Uri "http://127.0.0.1:$($server.Port)/test" -Method POST `
                -Body '{"fault":"http500"}' -TimeoutMilliseconds 5000
            $response.StatusCode | Should Be 500
            $response.Body | Should Be '{"ok":true}'
            (Get-Content -LiteralPath $server.MethodFile -Raw) | Should Be 'POST'
        }
        finally {
            if ($server) { Stop-DelayedBodyServer $server }
            Remove-Item -LiteralPath $directory -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'uses the body-bounded HTTP helper for every feedback request' {
        $helper = Get-Content -Raw (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1')
        $helper | Should Match 'Invoke-BoundedHttp\.ps1'
        $helper | Should Not Match '\bInvoke-(WebRequest|RestMethod)\b'
        $helper | Should Match 'Get-RemainingMilliseconds'
    }
}

Describe 'Fix round 2 trusted extension path' -Tags 'FixRound2' {
    It 'uses a fixed extension path and checks it before AzureCLI starts' {
        $pipeline = Read-PipelineText '09-ci-test-bug-feedback.yml'
        $pipeline | Should Not Match 'azureExtensionDirectory'
        ([regex]::Matches($pipeline, '(?m)^\s*AZURE_EXTENSION_DIR:\s*/opt/az400/azure-cli-extensions\s*$')).Count | Should Be 2
        $guard = $pipeline.IndexOf('Test-TrustedExtensionDirectory.ps1')
        ($guard -ge 0) | Should Be $true
        $guard | Should BeLessThan $pipeline.IndexOf('- task: AzureCLI@2')
        $pipeline | Should Match "AZURE_EXTENSION_USE_DYNAMIC_INSTALL:\s*'no'"
    }

    It 'pins system extension discovery and disables development extension sources' {
        $pipeline = Read-PipelineText '09-ci-test-bug-feedback.yml'
        ([regex]::Matches($pipeline, '(?m)^\s*AZURE_EXTENSION_SYS_DIR:\s*/opt/az400/azure-cli-extensions\s*$')).Count | Should Be 1
        ([regex]::Matches($pipeline, '(?m)^\s*AZURE_EXTENSION_DEV_SOURCES:\s*/opt/az400/azure-cli-extensions/\.disabled-dev-sources\s*$')).Count | Should Be 1
    }

    It 'rejects an existing reserved development extension source' {
        $directory = Join-Path $PSScriptRoot ('.pipeline-contract-' + [guid]::NewGuid().ToString('N'))
        try {
            New-Item -ItemType Directory -Path (Join-Path $directory '.disabled-dev-sources') -Force | Out-Null
            $rejected = $false
            try {
                & (Join-Path $scriptRoot 'Test-TrustedExtensionDirectory.ps1') -Path $directory `
                    -WritableProbe { param($Path) $false } -OwnerProbe { param($Path) $false } `
                    -TreeProbe { param($Path) $null }
            }
            catch { $rejected = $_.Exception.Message -match '(?i)development.*exist' }
            $rejected | Should Be $true
        }
        finally { Remove-Item -LiteralPath $directory -Recurse -Force -ErrorAction SilentlyContinue }
    }

    It 'rejects writable ancestors and writable or linked extension contents' {
        $helper = Join-Path $scriptRoot 'Test-TrustedExtensionDirectory.ps1'
        $writable = $false
        try {
            & $helper -Path $PSScriptRoot -WritableProbe { param($Path) $true } `
                -OwnerProbe { param($Path) $false } -TreeProbe { param($Path) $null }
        }
        catch { $writable = $_.Exception.Message -match '(?i)writ' }
        $writable | Should Be $true
        $unsafeTree = $false
        try {
            & $helper -Path $PSScriptRoot -WritableProbe { param($Path) $false } `
                -OwnerProbe { param($Path) $false } -TreeProbe { param($Path) Join-Path $Path 'unsafe.py' }
        }
        catch { $unsafeTree = $_.Exception.Message -match '(?i)writ|link|trust' }
        $unsafeTree | Should Be $true
    }

    It 'rejects agent-owned read-only paths and checks ownership throughout the tree' {
        $helper = Join-Path $scriptRoot 'Test-TrustedExtensionDirectory.ps1'
        $owned = $false
        try {
            & $helper -Path $PSScriptRoot -WritableProbe { param($Path) $false } `
                -OwnerProbe { param($Path) $true } -TreeProbe { param($Path) $null }
        }
        catch { $owned = $_.Exception.Message -match '(?i)owned by the agent' }
        $owned | Should Be $true
        $source = Get-Content -LiteralPath $helper -Raw
        $source | Should Match '(?m)\$unsafe = & /usr/bin/find[^\r\n]*-uid \$agentUid'
    }

    It 'accepts only a fully qualified directory with safe ancestors and contents' {
        $helper = Join-Path $scriptRoot 'Test-TrustedExtensionDirectory.ps1'
        $relativeRejected = $false
        try {
            & $helper -Path 'relative-extension-directory' -WritableProbe { param($Path) $false } `
                -OwnerProbe { param($Path) $false } -TreeProbe { param($Path) $null }
        }
        catch { $relativeRejected = $_.Exception.Message -match '(?i)absolute' }
        $relativeRejected | Should Be $true
        $missingRejected = $false
        try {
            $missing = Join-Path $PSScriptRoot ('.missing-extension-' + [guid]::NewGuid().ToString('N'))
            & $helper -Path $missing -WritableProbe { param($Path) $false } `
                -OwnerProbe { param($Path) $false } -TreeProbe { param($Path) $null }
        }
        catch { $missingRejected = $_.Exception.Message -match '(?i)exist' }
        $missingRejected | Should Be $true
        $global:CheckedExtensionPaths = [Collections.Generic.List[string]]::new()
        try {
            & $helper -Path $PSScriptRoot -WritableProbe {
                param($Path) $global:CheckedExtensionPaths.Add($Path); $false
            } -OwnerProbe { param($Path) $false } -TreeProbe { param($Path) $null }
            ($global:CheckedExtensionPaths.Count -ge 2) | Should Be $true
        }
        finally { Remove-Variable CheckedExtensionPaths -Scope Global -ErrorAction SilentlyContinue }
    }
}

Describe 'Fix round 2 canary baseline preflight' -Tags 'FixRound2' {
    function global:az {
        $global:CanaryBaselineFixture.Calls++
        $global:LASTEXITCODE = 0
        ConvertTo-Json -InputObject @($global:CanaryBaselineFixture.AssignedHost) -Compress
    }

    BeforeEach {
        $global:CanaryBaselineFixture = @{
            Calls = 0
            AssignedHost = 'app.example.invalid'
            Version = '1.1.42'
            Sha = '0123456789abcdef0123456789abcdef01234567'
        }
        Mock Invoke-RestMethod {
            [pscustomobject]@{
                version = $global:CanaryBaselineFixture.Version
                gitSha = $global:CanaryBaselineFixture.Sha
                slot = 'production'
            }
        }
    }
    AfterEach { Remove-Variable CanaryBaselineFixture -Scope Global -ErrorAction SilentlyContinue }
    AfterAll { Remove-Item Function:\az -Force -ErrorAction SilentlyContinue }

    It 'requires production baseline verification before the canary ZIP deployment' {
        $text = Read-PipelineText '04-cd-canary-progressive.yml'
        $start = $text.IndexOf('- stage: DeployCanary')
        $end = $text.IndexOf('- stage: Canary10')
        $section = $text.Substring($start, $end - $start)
        $section | Should Match 'BASELINE_VERSION:\s*\$\{\{\s*parameters\.expectedBaselineVersion\s*\}\}'
        $preflight = $section.IndexOf('Assert-DemoProductionBaseline.ps1')
        ($preflight -ge 0) | Should Be $true
        $preflight | Should BeLessThan $section.IndexOf('templates/deploy-webapp-slot.yml')
        $section | Should Match '-ExpectedVersion \$env:BASELINE_VERSION'
    }

    It 'rejects missing and placeholder baseline versions before looking up the app' {
        $helper = Join-Path $scriptRoot 'Assert-DemoProductionBaseline.ps1'
        foreach ($version in @('', ' ', '<baseline-version>', 'auto')) {
            $rejected = $false
            try {
                & $helper -ResourceGroup classroom -AppName classroomapp -BaseUrl 'https://app.example.invalid' `
                    -ExpectedSha $global:CanaryBaselineFixture.Sha -ExpectedVersion $version -RetryCount 1 -RetrySeconds 0
            }
            catch { $rejected = $_.Exception.Message -match '(?i)version' }
            $rejected | Should Be $true
        }
        $global:CanaryBaselineFixture.Calls | Should Be 0
    }

    It 'accepts the exact baseline pair and rejects another version for the same SHA' {
        $helper = Join-Path $scriptRoot 'Assert-DemoProductionBaseline.ps1'
        $parameters = @{
            ResourceGroup = 'classroom'; AppName = 'classroomapp'; BaseUrl = 'https://app.example.invalid'
            ExpectedSha = $global:CanaryBaselineFixture.Sha; ExpectedVersion = '1.1.42'
            RetryCount = 1; RetrySeconds = 0
        }
        & $helper @parameters | Out-Null
        $global:CanaryBaselineFixture.Version = '1.1.43'
        $rejected = $false
        try { & $helper @parameters | Out-Null }
        catch { $rejected = $_.Exception.Message -match '(?i)version' }
        $rejected | Should Be $true
    }

    It 'rejects another full SHA for the specified baseline version' {
        $helper = Join-Path $scriptRoot 'Assert-DemoProductionBaseline.ps1'
        $global:CanaryBaselineFixture.Sha = '1' * 40
        $rejected = $false
        try {
            & $helper -ResourceGroup classroom -AppName classroomapp -BaseUrl 'https://app.example.invalid' `
                -ExpectedSha ('2' * 40) -ExpectedVersion '1.1.42' -RetryCount 1 -RetrySeconds 0
        }
        catch { $rejected = $_.Exception.Message -match '(?i)SHA' }
        $rejected | Should Be $true
    }

    It 'rejects a production URL not assigned to the selected app' {
        $helper = Join-Path $scriptRoot 'Assert-DemoProductionBaseline.ps1'
        $global:CanaryBaselineFixture.AssignedHost = 'another.example.invalid'
        $rejected = $false
        try {
            & $helper -ResourceGroup classroom -AppName classroomapp -BaseUrl 'https://app.example.invalid' `
                -ExpectedSha $global:CanaryBaselineFixture.Sha -ExpectedVersion '1.1.42' -RetryCount 1 -RetrySeconds 0
        }
        catch { $rejected = $_.Exception.Message -match '(?i)hostname' }
        $rejected | Should Be $true
    }
}

Describe 'Immutable ACR image identity' {
    function global:az {
        $arguments = @($args)
        $global:LASTEXITCODE = 0
        $image = $arguments[[array]::IndexOf($arguments, '--image') + 1]
        $operation = $arguments[2]
        $global:AcrFixture.Calls.Add("${operation}:$image")
        if ($arguments[0..1] -join ' ' -ne 'acr repository') { throw 'Unexpected ACR command.' }
        if ($operation -eq 'update') {
            if ($arguments -notcontains '--write-enabled' -or $arguments -notcontains '--delete-enabled') {
                throw 'Expected both image protections.'
            }
            if ($image -like '*@sha256:*') { $global:AcrFixture.ManifestLocked = $true }
            else { $global:AcrFixture.TagLocked = $true }
            return
        }
        if ($operation -eq 'show') {
            $locked = if ($image -like '*@sha256:*') { $global:AcrFixture.ManifestLocked } else { $global:AcrFixture.TagLocked }
            $digest = if ($global:AcrFixture.DigestChanged -and $image -notlike '*@sha256:*') {
                'sha256:' + ('b' * 64)
            }
            else { 'sha256:' + ('a' * 64) }
            return @{
                digest = $digest
                changeableAttributes = @{ writeEnabled = -not $locked; deleteEnabled = -not $locked }
            } | ConvertTo-Json -Compress
        }
        throw "Unexpected ACR operation: $operation"
    }

    BeforeEach {
        $global:AcrFixture = @{
            Calls = [Collections.Generic.List[string]]::new()
            TagLocked = $false
            ManifestLocked = $false
            DigestChanged = $false
        }
    }
    AfterEach { Remove-Variable AcrFixture -Scope Global -ErrorAction SilentlyContinue }
    AfterAll { Remove-Item Function:\az -Force -ErrorAction SilentlyContinue }

    It 'locks and verifies both the SHA tag and its exact manifest digest' {
        $helper = Join-Path $scriptRoot 'Lock-AcrImage.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $sha = '1' * 40
        $digest = 'sha256:' + ('a' * 64)
        & $helper -RegistryName classroomacr -Repository northwind-orderops -SourceSha $sha -ExpectedDigest $digest
        $global:AcrFixture.TagLocked | Should Be $true
        $global:AcrFixture.ManifestLocked | Should Be $true
        $global:AcrFixture.Calls[0] | Should Be "update:northwind-orderops:$sha"
        $global:AcrFixture.Calls[1] | Should Be "show:northwind-orderops:$sha"
        $global:AcrFixture.Calls[2] | Should Be "update:northwind-orderops@$digest"
        $global:AcrFixture.Calls[3] | Should Be "show:northwind-orderops@$digest"
    }

    It 'rejects a tag that moved before locking any manifest' {
        $helper = Join-Path $scriptRoot 'Lock-AcrImage.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $global:AcrFixture.DigestChanged = $true
        $rejected = $false
        try {
            & $helper -RegistryName classroomacr -Repository northwind-orderops -SourceSha ('1' * 40) `
                -ExpectedDigest ('sha256:' + ('a' * 64))
        }
        catch { $rejected = $true }
        $rejected | Should Be $true
        $global:AcrFixture.ManifestLocked | Should Be $false
    }

    It 'rejects invalid digest identity before changing registry metadata' {
        $helper = Join-Path $scriptRoot 'Lock-AcrImage.ps1'
        if (-not (Test-Path $helper)) { $false | Should Be $true; return }
        $rejected = $false
        try { & $helper -RegistryName classroomacr -Repository northwind-orderops -SourceSha ('1' * 40) -ExpectedDigest '<digest>' }
        catch { $rejected = $true }
        $rejected | Should Be $true
        $global:AcrFixture.Calls.Count | Should Be 0
    }
}
