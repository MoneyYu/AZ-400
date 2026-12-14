$ErrorActionPreference = 'Stop'
$appRoot = Split-Path -Parent $PSScriptRoot
$testWorkspace = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$pipelineRoot = Join-Path $appRoot 'azure-pipelines'
$scriptRoot = Join-Path $appRoot 'scripts'
$pipelineNames = @(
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

function Read-Text([string] $Path) {
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        return [string](Get-Content -LiteralPath $Path -Raw)
    }
    return ''
}

function Read-Pipeline([string] $Name) {
    return Read-Text (Join-Path $pipelineRoot $Name)
}

function Start-LocalEshopMock([string] $FailPath = '') {
    $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $probe.Start()
    $port = $probe.LocalEndpoint.Port
    $probe.Stop()
    $job = Start-Job -ArgumentList $port, $FailPath -ScriptBlock {
        param($Port, $FailPath)
        $listener = [Net.HttpListener]::new()
        $listener.Prefixes.Add("http://127.0.0.1:$Port/")
        $listener.Start()
        $seen = [Collections.Generic.List[string]]::new()
        try {
            while ($listener.IsListening) {
                $context = $listener.GetContext()
                $path = $context.Request.Url.AbsolutePath
                $seen.Add($path)
                $context.Response.ContentType = 'application/json'
                $body = switch ($path) {
                    '/api/info' { '{"slotRole":"production","version":"1.1.0","gitSha":"0123456789012345678901234567890123456789"}' }
                    '/api/catalog' { '[]' }
                    '/api/orders' { '[]' }
                    '/health/live' { '"Healthy"' }
                    '/health/ready' { '"Healthy"' }
                    '/mock/observed' { @{ paths = @($seen.ToArray()) } | ConvertTo-Json -Compress }
                    '/mock/stop' { '{}' }
                    default { $context.Response.StatusCode = 404; '{}' }
                }
                if ($path -eq $FailPath) { $context.Response.StatusCode = 503 }
                $bytes = [Text.Encoding]::UTF8.GetBytes($body)
                $context.Response.ContentLength64 = $bytes.Length
                $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
                $context.Response.Close()
                if ($path -eq '/mock/stop') { break }
            }
        }
        finally { $listener.Close() }
    }
    $base = "http://127.0.0.1:$port"
    $ready = $false
    for ($i = 0; $i -lt 100; $i++) {
        try {
            $null = Invoke-RestMethod -Uri "$base/api/info" -TimeoutSec 1
            $ready = $true
            break
        }
        catch { Start-Sleep -Milliseconds 100 }
    }
    if (-not $ready) {
        Stop-Job $job -ErrorAction SilentlyContinue
        Remove-Job $job -Force -ErrorAction SilentlyContinue
        throw 'Local eShop mock did not start.'
    }
    return [pscustomobject]@{ Job = $job; BaseUrl = $base }
}

function Stop-LocalEshopMock($Mock) {
    try { $null = Invoke-RestMethod -Uri "$($Mock.BaseUrl)/mock/stop" -TimeoutSec 2 } catch {}
    if (-not (Wait-Job $Mock.Job -Timeout 5)) { Stop-Job $Mock.Job -ErrorAction SilentlyContinue }
    Remove-Job $Mock.Job -Force -ErrorAction SilentlyContinue
}

function Start-LocalEshopFormMock([switch] $ExperimentDisabled, [switch] $RejectOrder) {
    $probe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $probe.Start()
    $port = $probe.LocalEndpoint.Port
    $probe.Stop()
    $job = Start-Job -ArgumentList $port, ([bool]$ExperimentDisabled), ([bool]$RejectOrder) -ScriptBlock {
        param($Port, $Disabled, $RejectOrder)
        $listener = [Net.HttpListener]::new()
        $listener.Prefixes.Add("http://127.0.0.1:$Port/")
        $listener.Start()
        $sessions = @{}
        $counts = @{ baskets = 0; reviews = 0; classicReviews = 0; orders = 0; faults = 0; invalid = 0 }
        try {
            while ($listener.IsListening) {
                $context = $listener.GetContext()
                $request = $context.Request
                $response = $context.Response
                $path = $request.Url.AbsolutePath
                $visitor = if ($request.Cookies['eshop_visitor']) { $request.Cookies['eshop_visitor'].Value } else { '' }
                $form = @{}
                if ($request.HttpMethod -eq 'POST') {
                    $reader = [IO.StreamReader]::new($request.InputStream, $request.ContentEncoding)
                    try { $payload = $reader.ReadToEnd() } finally { $reader.Dispose() }
                    if ($request.ContentType -like 'application/x-www-form-urlencoded*') {
                        foreach ($part in ($payload -split '&')) {
                            $pair = $part -split '=', 2
                            if ($pair.Count -eq 2) {
                                $key = [Uri]::UnescapeDataString($pair[0].Replace('+', ' '))
                                $form[$key] = [Uri]::UnescapeDataString($pair[1].Replace('+', ' '))
                            }
                        }
                    }
                }
                $response.ContentType = 'text/html'
                $body = ''
                $validPost = $true
                if ($request.HttpMethod -eq 'POST' -and $path -ne '/api/diagnostics/simulate') {
                    $validPost = $sessions.ContainsKey($visitor) -and
                        $request.Cookies['af'] -and $request.Cookies['af'].Value -eq "token-$visitor" -and
                        $form['__RequestVerificationToken'] -eq "token-$visitor"
                    if (-not $validPost) {
                        $counts.invalid++
                        $response.StatusCode = 400
                        $body = 'Invalid antiforgery token or visitor cookie.'
                    }
                }
                if ($validPost) {
                    switch ($path) {
                        '/api/catalog' {
                            $response.ContentType = 'application/json'
                            $body = '[{"sku":"ESH-001","stockOnHand":1000}]'
                        }
                        '/api/info' {
                            $response.ContentType = 'application/json'
                            $enabled = if ($Disabled) { 'false' } else { 'true' }
                            $body = "{`"experimentMode`":{`"enabled`":$enabled,`"runId`":`"mock-run`"}}"
                        }
                        '/Catalog/Details/ESH-001' {
                            if (-not $visitor) {
                                $id = $sessions.Count + 1
                                $visitor = "visitor-$id"
                                $sessions[$visitor] = @{
                                    variant = $(if ($id % 2 -eq 1) { 'VariantA' } else { 'VariantB' })
                                    basket = $false; impression = $false; converted = $false
                                }
                                $response.SetCookie([Net.Cookie]::new('eshop_visitor', $visitor, '/'))
                                $response.SetCookie([Net.Cookie]::new('af', "token-$visitor", '/'))
                            }
                            $body = "<input value=`"token-$visitor`" type=`"hidden`" name=`"__RequestVerificationToken`">"
                        }
                        '/Basket/Add' {
                            if ($form.sku -ne 'ESH-001' -or $form.quantity -ne '1') {
                                $counts.invalid++; $response.StatusCode = 400
                            }
                            else {
                                $sessions[$visitor].basket = $true
                                $counts.baskets++
                                $response.StatusCode = 302
                                $response.RedirectLocation = '/Basket'
                            }
                        }
                        '/Catalog/Details/ESH-001/Review' {
                            if (-not $form.ReviewerName -or -not $form.Title -or -not $form.Body -or $form.Rating -ne '5') {
                                $counts.invalid++; $response.StatusCode = 400
                            }
                            else {
                                $counts.reviews++
                                $response.StatusCode = 302
                                $response.RedirectLocation = '/Catalog/Details/ESH-001'
                            }
                        }
                        '/Checkout' {
                            if (-not $sessions.ContainsKey($visitor) -or -not $sessions[$visitor].basket) {
                                $response.StatusCode = 302
                                $response.RedirectLocation = '/Basket'
                            }
                            else {
                                $sessions[$visitor].impression = -not $Disabled
                                $variant = $sessions[$visitor].variant
                                $body = "<section data-preview=`"false`" data-checkout-variant=`"$variant`">" +
                                    "<input name=`"ticket`" value=`"start-$visitor&amp;extra`">" +
                                    "<input value=`"token-$visitor`" name=`"__RequestVerificationToken`"></section>"
                            }
                        }
                        '/Checkout/Review' {
                            if ($sessions[$visitor].variant -ne 'VariantA' -or
                                $form.ticket -ne "start-$visitor&extra" -or -not $form.Email -or -not $form.Line1) {
                                $counts.invalid++; $response.StatusCode = 400
                            }
                            else {
                                $counts.classicReviews++
                                $body = "<section data-checkout-variant=`"VariantA`" data-preview=`"false`">" +
                                    "<input value=`"review-$visitor&amp;extra`" name=`"ticket`">" +
                                    "<input name=`"__RequestVerificationToken`" value=`"token-$visitor`"></section>"
                            }
                        }
                        '/Checkout/Place' {
                            $variant = $sessions[$visitor].variant
                            $expectedTicket = if ($variant -eq 'VariantA') { "review-$visitor&extra" } else { "start-$visitor&extra" }
                            if ($form.ticket -ne $expectedTicket -or
                                ($variant -eq 'VariantB' -and (-not $form.Email -or -not $form.Line1))) {
                                $counts.invalid++; $response.StatusCode = 400
                            }
                            elseif ($RejectOrder) { $response.StatusCode = 409 }
                            else {
                                $sessions[$visitor].converted = $true
                                $counts.orders++
                                $response.StatusCode = 302
                                $response.RedirectLocation = "/Orders/mock-$visitor"
                            }
                        }
                        '/api/diagnostics/simulate' {
                            if ($request.HttpMethod -ne 'POST' -or $payload -notmatch 'http500') {
                                $counts.invalid++; $response.StatusCode = 400
                            }
                            else { $counts.faults++; $response.StatusCode = 500 }
                        }
                        '/api/experiments/summary' {
                            $response.ContentType = 'application/json'
                            $variants = foreach ($variant in @('VariantA', 'VariantB')) {
                                @{
                                    variant = $variant
                                    impressions = @($sessions.Values | Where-Object { $_.variant -eq $variant -and $_.impression }).Count
                                    conversions = @($sessions.Values | Where-Object { $_.variant -eq $variant -and $_.converted }).Count
                                }
                            }
                            $body = @{ enabled = (-not $Disabled); runId = 'mock-run'; variants = @($variants) } |
                                ConvertTo-Json -Compress -Depth 5
                        }
                        '/mock/observed' {
                            $response.ContentType = 'application/json'
                            $body = @{ sessions = $sessions.Count; counts = $counts } | ConvertTo-Json -Compress -Depth 5
                        }
                        '/mock/stop' { $body = '{}' }
                        default { $response.StatusCode = 404; $body = 'Not found.' }
                    }
                }
                $bytes = [Text.Encoding]::UTF8.GetBytes($body)
                $response.ContentLength64 = $bytes.Length
                $response.OutputStream.Write($bytes, 0, $bytes.Length)
                $response.Close()
                if ($path -eq '/mock/stop') { break }
            }
        }
        finally { $listener.Close() }
    }
    $base = "http://127.0.0.1:$port"
    $ready = $false
    for ($i = 0; $i -lt 100; $i++) {
        try { $null = Invoke-RestMethod -Uri "$base/api/info" -TimeoutSec 1; $ready = $true; break }
        catch { Start-Sleep -Milliseconds 100 }
    }
    if (-not $ready) {
        Stop-Job $job -ErrorAction SilentlyContinue
        Remove-Job $job -Force -ErrorAction SilentlyContinue
        throw 'Local eShop form mock did not start.'
    }
    return [pscustomobject]@{ Job = $job; BaseUrl = $base }
}

Describe 'eShop Azure Pipelines delivery contracts' {
    foreach ($name in $pipelineNames) {
        It "$name selects the sandbox Linux pool by default" {
            $text = Read-Pipeline $name
            $text | Should Not BeNullOrEmpty
            $text | Should Match 'name:\s*agentPool'
            $text | Should Match 'AZ400-SelfHosted-Sandbox'
            $text | Should Match 'Agent\.OS\s+-equals\s+Linux'
        }
    }

    foreach ($name in @('03-cd-multistage-slots.yml', '03b-cd-blue-green-swap.yml', '04-cd-canary-progressive.yml')) {
        It "$name promotes the selected CI artifact without rebuilding" {
            $text = Read-Pipeline $name
            $text | Should Match '(?m)^\s*- pipeline:\s*ciBuild\s*$'
            $text | Should Match 'source:\s*01-ci-build-test'
            $text | Should Match 'resources\.pipeline\.ciBuild\.sourceCommit'
            $text | Should Match 'verify-ci-artifact\.yml'
            $text | Should Not Match 'dotnet\s+(build|publish|pack)'
            $text | Should Not Match 'dotnet-build\.yml'
        }
    }

    It 'CI emits one versioned ZIP with source and checksum evidence' {
        $ci = Read-Pipeline '01-ci-build-test.yml'
        $build = Read-Text (Join-Path $pipelineRoot 'templates\dotnet-build.yml')
        $ci | Should Match 'dotnet-build\.yml'
        $build | Should Match 'Build-DeployPackage\.ps1'
        $build | Should Match 'sourceSha'
        $build | Should Match 'sha256'
        $build | Should Match 'artifact:\s*drop'
    }

    It 'routes the carrier demo to the requested Linux or Windows sandbox' {
        $text = Read-Pipeline '01b-ci-selfhosted-agent-demo.yml'
        $text | Should Match 'targetCarrier'
        $text | Should Match 'WindowsSandbox'
        $text | Should Match 'Agent\.OS\s+-equals\s+Windows_NT'
        $text | Should Match 'OS_CARRIER\s+-equals\s+WindowsSandbox'
    }

    It 'supports Docker daemon and ACR builds with a native scanner' {
        $text = Read-Pipeline '02-ci-container-acr.yml'
        $text | Should Match 'DOCKER_DAEMON\s+-equals\s+true'
        $text | Should Match 'docker\s+build'
        $text | Should Match 'az\s+acr\s+build'
        $text | Should Match 'trivy\s+image'
        $text | Should Not Match 'docker\s+run[^\r\n]*trivy'
    }

    It 'passes an approved NuGet source to either container builder' {
        $text = Read-Pipeline '02-ci-container-acr.yml'
        $dockerfile = Read-Text (Join-Path $appRoot 'Dockerfile')
        $text | Should Match 'name:\s*restoreSource'
        $text | Should Match 'RESTORE_SOURCE:\s*\$\{\{\s*parameters\.restoreSource\s*\}\}'
        @([regex]::Matches($text, '--build-arg\s+"RESTORE_SOURCE=\$env:RESTORE_SOURCE"')).Count | Should Be 2
        $dockerfile | Should Match 'ARG RESTORE_SOURCE'
        $dockerfile | Should Match '--source\s+"[$]RESTORE_SOURCE"'
    }

    It 'rejects credentials and tokens in container-build source URLs' {
        $text = Read-Pipeline '02-ci-container-acr.yml'
        $match = [regex]::Match($text, '(?s)script: \|\r?\n(.*?)(?=\r?\n\s*- template: templates/install-trivy\.yml)')
        $match.Success | Should Be $true
        $validate = [scriptblock]::Create($match.Groups[1].Value)
        $names = @('SERVICE_CONNECTION', 'ACR_NAME', 'ACR_SERVER', 'APP_VERSION', 'RESTORE_SOURCE', 'BUILD_SOURCEVERSION', 'BUILD_BUILDID')
        $original = @{}
        foreach ($name in $names) { $original[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
        Push-Location $appRoot
        try {
            $env:SERVICE_CONNECTION = 'test'
            $env:ACR_NAME = 'test'
            $env:ACR_SERVER = 'test.azurecr.io'
            $env:APP_VERSION = '1.1.0'
            $env:BUILD_SOURCEVERSION = '0123456789012345678901234567890123456789'
            $env:BUILD_BUILDID = '1'
            foreach ($value in @('auto', 'https://nuget.example.invalid/v3/index.json')) {
                $env:RESTORE_SOURCE = $value
                $succeeded = $true
                try { & $validate 6>$null | Out-Null } catch { $succeeded = $false }
                $succeeded | Should Be $true
            }
            foreach ($value in @('https://user:password@example.invalid/feed', 'https://example.invalid/feed?token=secret',
                                  'https://example.invalid/feed#token', 'not-a-source', '')) {
                $env:RESTORE_SOURCE = $value
                $message = ''
                try { & $validate 6>$null | Out-Null } catch { $message = $_.Exception.Message }
                $message | Should Match 'restoreSource must be'
            }
        }
        finally {
            Pop-Location
            foreach ($name in $names) { [Environment]::SetEnvironmentVariable($name, $original[$name], 'Process') }
        }
    }

    It 'starts an in-job ready probe before a blue-green swap' {
        $text = Read-Pipeline '03b-cd-blue-green-swap.yml'
        $text | Should Match 'Start-Job'
        $text | Should Match 'ReadyFile'
        $text | Should Match 'Wait-Job'
        $text.IndexOf('Start-Job') | Should BeGreaterThan -1
        $text.IndexOf('Start-Job') | Should BeLessThan $text.IndexOf('az webapp deployment slot swap')
    }

    It 'checks baseline identity before 10 and 50 percent canary routing and has an ungated rollback' {
        $text = Read-Pipeline '04-cd-canary-progressive.yml'
        $text | Should Match 'expectedBaselineVersion'
        $text | Should Match 'expectedBaselineSha'
        $text | Should Match 'percentage:\s*10'
        $text | Should Match 'percentage:\s*50'
        $text | Should Match 'environment:\s*canary-rollback'
        $text | Should Match 'Assert-DemoProductionBaseline\.ps1'
    }

    It 'sets an immutable image before applying and verifies rollout or rollback' {
        $text = Read-Pipeline '05-cd-aks-deploy.yml'
        $text | Should Match 'sha256:'
        $text | Should Match 'rollout\s+undo'
        $text | Should Match 'rollout\s+status'
        $text.IndexOf('set image') | Should BeGreaterThan -1
        $text.IndexOf('set image') | Should BeLessThan $text.IndexOf('kubectl apply')
    }

    It 'does not require an Azure service connection for Bicep-only validation' {
        $text = Read-Pipeline '06-iac-terraform-bicep.yml'
        $text | Should Match 'az\s+bicep\s+build'
        $text | Should Match "if eq\(parameters\.action,\s*'plan'\)"
        $text | Should Match 'what-if'
        $text | Should Not Match 'az\s+deployment\s+\S+\s+(create|delete)'
    }

    It 'scans the filesystem with native Trivy without privileged installation' {
        $text = Read-Pipeline '07-sec-devsecops.yml'
        $text | Should Match 'trivy\s+fs'
        $text | Should Match 'vulnerable'
        $text | Should Match 'license'
        $text | Should Not Match 'sudo\s+mv'
        $text | Should Not Match 'docker\s+run[^\r\n]*trivy'
    }

    It 'publishes Core and verifies the selected feed in package mode' {
        $text = Read-Pipeline '08-pkg-publish-artifacts.yml'
        $text | Should Match 'Contoso\.eShop\.Core'
        $text | Should Match 'UseNuGetCorePackage'
        $text | Should Match 'NUGET_PACKAGES'
        $text | Should Match '@Release'
    }

    It 'drives live experiments and restores diagnostic simulation after feedback' {
        $experiment = Read-Pipeline '04c-cd-ab-testing-experiment.yml'
        $feedback = Read-Text (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1')
        $experiment | Should Match 'Generate-TrafficAndExperiments\.ps1'
        $experiment | Should Match '-ExpectedRunId'
        $experiment | Should Match '/api/experiments/summary'
        $feedback | Should Match 'finally\s*\{'
        $feedback | Should Match 'Diagnostics__EnableSimulation'
        $feedback | Should Match 'work-item'
    }

    It 'publishes a flag snapshot before changing the shared store' {
        $flags = Read-Pipeline '04b-cd-feature-flags-ring.yml'
        $flags | Should Match "['""]Off['""]"
        $flags | Should Match 'DownloadPipelineArtifact@2'
        $flags | Should Match 'Select the prior snapshot run ID'
        $flags | Should Match '-Action restore'
        $flags.IndexOf('PublishPipelineArtifact@1') | Should BeGreaterThan -1
        $flags.IndexOf('PublishPipelineArtifact@1') | Should BeLessThan $flags.IndexOf('Change flags and refresh')
    }
}

Describe 'eShop infrastructure contracts' {
    It 'builds a stamped non-root container while excluding mutable and secret state' {
        $dockerfile = Read-Text (Join-Path $appRoot 'Dockerfile')
        $ignore = Read-Text (Join-Path $appRoot '.dockerignore')
        $dockerfile | Should Match 'mcr\.microsoft\.com/dotnet/sdk:10\.0'
        $dockerfile | Should Match 'mcr\.microsoft\.com/dotnet/aspnet:10\.0'
        $dockerfile | Should Match 'ARG VERSION'
        $dockerfile | Should Match 'ARG SOURCE_REVISION_ID'
        $dockerfile | Should Match 'ASPNETCORE_HTTP_PORTS=8080'
        $dockerfile | Should Match 'TMPDIR=/app/App_Data'
        $dockerfile | Should Match 'USER\s+\$APP_UID'
        foreach ($name in @('bin', 'obj', 'dist', 'App_Data', '.git', 'tfstate')) {
            $ignore | Should Match ([regex]::Escape($name))
        }
    }

    It 'declares shared mandatory tags and an ACR independent of AKS' {
        $main = Read-Text (Join-Path $appRoot 'infra\bicep\main.bicep')
        $modules = @(Get-ChildItem (Join-Path $appRoot 'infra\bicep') -Filter '*.bicep' -File -ErrorAction SilentlyContinue)
        $text = ($modules | ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join "`n"
        $main | Should Match 'SecurityControl'
        $main | Should Match "'Ignore'"
        $text | Should Match "Microsoft\.ContainerRegistry/registries@"
        $text | Should Match "Microsoft\.ContainerService/managedClusters@"
        $text | Should Not Match "(?m)resource\s+\w+\s+'Microsoft\.ContainerRegistry/registries@[^']+'\s*=\s*if\s*\("
        $text | Should Match 'enableAks'
    }

    It 'keeps experiment enablement and run identity attached to their slots' {
        $resources = Read-Text (Join-Path $appRoot 'infra\bicep\resources.bicep')
        $resources | Should Match "CheckoutExperiment__Enabled:\s*'false'"
        $resources | Should Match "CheckoutExperiment__RunId:\s*'checkout-q4-demo'"
        $resources | Should Match "(?s)slotConfigNames.*'CheckoutExperiment__Enabled'.*'CheckoutExperiment__RunId'"
    }

    It 'applies tags to every taggable resource in the compiled Bicep deployment' {
        $main = Join-Path $appRoot 'infra\bicep\main.bicep'
        Test-Path -LiteralPath $main -PathType Leaf | Should Be $true
        $json = & az bicep build --file $main --stdout 2>$null
        $LASTEXITCODE | Should Be 0
        $template = $json -join "`n" | ConvertFrom-Json -AsHashtable
        function Get-TemplateResources($Template) {
            $entries = if ($Template.resources -is [Collections.IDictionary]) {
                $Template.resources.Values
            } else {
                $Template.resources
            }
            foreach ($resource in $entries) {
                $resource
                if ($resource.type -eq 'Microsoft.Resources/deployments' -and $resource.properties.template) {
                    Get-TemplateResources $resource.properties.template
                }
            }
        }
        $resources = @(Get-TemplateResources $template)
        $taggable = @(
            'Microsoft.Resources/resourceGroups',
            'Microsoft.OperationalInsights/workspaces',
            'Microsoft.Insights/components',
            'Microsoft.Web/serverfarms',
            'Microsoft.Web/sites',
            'Microsoft.Web/sites/slots',
            'Microsoft.Storage/storageAccounts',
            'Microsoft.AppConfiguration/configurationStores',
            'Microsoft.ContainerRegistry/registries',
            'Microsoft.ContainerService/managedClusters'
        )
        foreach ($type in $taggable) {
            $typedResources = @($resources | Where-Object type -eq $type)
            $typedResources.Count | Should BeGreaterThan 0
            foreach ($resource in $typedResources) { $resource.ContainsKey('tags') | Should Be $true }
        }
        $registry = @($resources | Where-Object type -eq 'Microsoft.ContainerRegistry/registries')
        $registry.Count | Should Be 1
        $registry[0].ContainsKey('condition') | Should Be $false
    }

    It 'uses two secure rolling pods with readiness, liveness and startup checks' {
        $deployment = Read-Text (Join-Path $appRoot 'infra\k8s\deployment.yaml')
        $service = Read-Text (Join-Path $appRoot 'infra\k8s\service.yaml')
        $kustomization = Read-Text (Join-Path $appRoot 'infra\k8s\kustomization.yaml')
        $deployment | Should Match 'replicas:\s*2'
        $deployment | Should Match 'maxSurge:\s*1'
        $deployment | Should Match 'maxUnavailable:\s*0'
        $deployment | Should Match 'startupProbe:'
        $deployment | Should Match 'readinessProbe:'
        $deployment | Should Match 'livenessProbe:'
        $deployment | Should Match '/health/live'
        $deployment | Should Match '/health/ready'
        $deployment | Should Match 'runAsNonRoot:\s*true'
        $deployment | Should Match 'readOnlyRootFilesystem:\s*true'
        $deployment | Should Match 'seccompProfile:'
        $deployment | Should Match 'drop:\s*\[\s*ALL\s*\]'
        $deployment | Should Match 'emptyDir:'
        $service | Should Match 'kind:\s*Service'
        $kustomization | Should Match 'images:'
    }
}

Describe 'eShop export and package contracts' {
    foreach ($project in @('Contoso.eShop.Web', 'Contoso.eShop.Infrastructure')) {
        It "$project actually switches its Core dependency to the requested package" {
            $projectPath = Join-Path $appRoot "src\$project\$project.csproj"
            $json = & dotnet msbuild $projectPath '-getItem:ProjectReference,PackageReference' '-p:UseNuGetCorePackage=true' '-p:CorePackageVersion=7.8.9'
            $LASTEXITCODE | Should Be 0
            $items = ($json -join "`n" | ConvertFrom-Json).Items
            @($items.ProjectReference | Where-Object Identity -Match 'Contoso\.eShop\.Core').Count | Should Be 0
            $packages = @($items.PackageReference | Where-Object Identity -eq 'Contoso.eShop.Core')
            $packages.Count | Should Be 1
            $packages[0].Version | Should Be '7.8.9'
        }

    }

    It 'offers the requested deployment package parameters' {
        $path = Join-Path $scriptRoot 'Build-DeployPackage.ps1'
        Test-Path -LiteralPath $path -PathType Leaf | Should Be $true
        $tokens = $null
        $errors = $null
        $ast = [Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
        @($errors).Count | Should Be 0
        $names = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
        foreach ($name in @('Version', 'CommitSha', 'Configuration', 'RestoreSource', 'UseNuGetCorePackage', 'CorePackageVersion', 'CorePackageFeed', 'SkipTests')) {
            ($names -contains $name) | Should Be $true
        }
    }

    It 'rejects package mode without a version before restoring anything' {
        $script = Join-Path $scriptRoot 'Build-DeployPackage.ps1'
        Test-Path -LiteralPath $script -PathType Leaf | Should Be $true
        $message = ''
        try { & $script -Version '1.1.0' -UseNuGetCorePackage -SkipTests }
        catch { $message = $_.Exception.Message }
        $message | Should Match 'CorePackageVersion'
    }

    It 'rejects a package feed URL containing credentials' {
        $script = Join-Path $scriptRoot 'Build-DeployPackage.ps1'
        Test-Path -LiteralPath $script -PathType Leaf | Should Be $true
        $message = ''
        try {
            & $script -Version '1.1.0' -UseNuGetCorePackage -CorePackageVersion '1.1.0' `
                -CorePackageFeed 'https://user:password@example.invalid/feed' -SkipTests
        }
        catch { $message = $_.Exception.Message }
        $message | Should Match 'credential'
    }

    It 'exports an independent flat tree with seed data and no ignored build output' {
        $script = Join-Path $scriptRoot 'Export-EShopDemoRepo.ps1'
        Test-Path -LiteralPath $script -PathType Leaf | Should Be $true
        $destination = Join-Path $testWorkspace ('eshop-contract-' + [guid]::NewGuid().ToString('N'))
        try {
            & $script -Destination $destination
            foreach ($path in @('Contoso.eShop.sln', 'sample-data\catalog.json', 'sample-data\orders.json', 'sample-data\reviews.json', 'scripts\Build-DeployPackage.ps1', 'azure-pipelines\01-ci-build-test.yml')) {
                Test-Path -LiteralPath (Join-Path $destination $path) -PathType Leaf | Should Be $true
            }
            foreach ($readme in @('README.md', 'README.zh-TW.md')) {
                (Get-Content -LiteralPath (Join-Path $destination $readme) -Raw) | Should Not Match '\.\\DEMO\\ESHOP(?![A-Za-z0-9._-])'
            }
            $excluded = @(Get-ChildItem -LiteralPath $destination -Recurse -Directory -Force | Where-Object { $_.Name -in @('bin', 'obj', 'dist', 'App_Data') })
            $excluded.Count | Should Be 0
        }
        finally {
            if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
        }
    }

    It 'rejects a nonempty export destination without changing its contents' {
        $script = Join-Path $scriptRoot 'Export-EShopDemoRepo.ps1'
        Test-Path -LiteralPath $script -PathType Leaf | Should Be $true
        $destination = Join-Path $testWorkspace ('eshop-nonempty-' + [guid]::NewGuid().ToString('N'))
        try {
            New-Item -ItemType Directory -Path $destination -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $destination 'keep.txt') -Value 'untouched'
            $message = ''
            try { & $script -Destination $destination } catch { $message = $_.Exception.Message }
            $message | Should Match 'Destination must be empty'
            (Get-Content -LiteralPath (Join-Path $destination 'keep.txt') -Raw).Trim() | Should Be 'untouched'
            @(Get-ChildItem -LiteralPath $destination -Force).Count | Should Be 1
        }
        finally {
            if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
        }
    }

    It 'rejects a destination reached through a link into the source tree' {
        $script = Join-Path $scriptRoot 'Export-EShopDemoRepo.ps1'
        $link = Join-Path $testWorkspace ('eshop-link-' + [guid]::NewGuid().ToString('N'))
        try {
            $type = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
            New-Item -ItemType $type -Path $link -Target $appRoot | Out-Null
            $message = ''
            try { & $script -Destination (Join-Path $link 'sample-data') } catch { $message = $_.Exception.Message }
            $message | Should Match 'reparse|symbolic'
        }
        finally {
            if (Test-Path -LiteralPath $link) { Remove-Item -LiteralPath $link -Force }
        }
    }
}

Describe 'eShop traffic against a local HTTP mock' {
    It 'samples every read endpoint and validates the slot, version and SHA' {
        $mock = Start-LocalEshopMock
        try {
            $script = Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1'
            & $script -BaseUrl $mock.BaseUrl -MaxRequests 10 -IntervalMilliseconds 0 -FailUnderPercent 100 `
                -ExpectedSlots production -ExpectedVersions '1.1.0' `
                -ExpectedShas '0123456789012345678901234567890123456789' -RequireExactSha
            $seen = (Invoke-RestMethod -Uri "$($mock.BaseUrl)/mock/observed" -TimeoutSec 3).paths
            foreach ($path in @('/health/live', '/health/ready', '/api/info', '/api/catalog', '/api/orders')) {
                ($seen -contains $path) | Should Be $true
            }
        }
        finally { Stop-LocalEshopMock $mock }
    }

    It 'fails the requested success threshold when an endpoint returns 503' {
        $mock = Start-LocalEshopMock '/health/ready'
        try {
            $script = Join-Path $scriptRoot 'Invoke-DemoTraffic.ps1'
            Test-Path -LiteralPath $script -PathType Leaf | Should Be $true
            $message = ''
            try {
                & $script -BaseUrl $mock.BaseUrl -MaxRequests 5 -IntervalMilliseconds 0 -FailUnderPercent 100
            }
            catch { $message = $_.Exception.Message }
            $message | Should Match 'below'
        }
        finally { Stop-LocalEshopMock $mock }
    }
}

Describe 'eShop form traffic against a local HTTP mock' {
    It 'submits real antiforgery-protected basket, review, and both checkout forms' {
        $mock = Start-LocalEshopFormMock
        try {
            $result = & (Join-Path $scriptRoot 'Generate-DemoData.ps1') -BaseUrl $mock.BaseUrl -Rounds 2 -SimulateFault
            $observed = Invoke-RestMethod -Uri "$($mock.BaseUrl)/mock/observed"
            $result.Sessions | Should Be 2
            $observed.sessions | Should Be 2
            $observed.counts.baskets | Should Be 2
            $observed.counts.reviews | Should Be 2
            $observed.counts.classicReviews | Should Be 1
            $observed.counts.orders | Should Be 2
            $observed.counts.faults | Should Be 1
            $observed.counts.invalid | Should Be 0
        }
        finally { Stop-LocalEshopMock $mock }
    }

    It 'uses 200 distinct sessions and prints the actual measured experiment summary' {
        $mock = Start-LocalEshopFormMock
        try {
            $result = & (Join-Path $scriptRoot 'Generate-TrafficAndExperiments.ps1') -BaseUrl $mock.BaseUrl `
                -Sessions 200 -CompleteEvery 2
            $observed = Invoke-RestMethod -Uri "$($mock.BaseUrl)/mock/observed"
            $observed.sessions | Should Be 200
            $observed.counts.baskets | Should Be 200
            $observed.counts.orders | Should Be 100
            $observed.counts.invalid | Should Be 0
            $result.Summary.runId | Should Be 'mock-run'
            ($result.Summary.variants | Where-Object { $_.variant -eq 'VariantA' }).impressions | Should Be 100
            ($result.Summary.variants | Where-Object { $_.variant -eq 'VariantB' }).impressions | Should Be 100
        }
        finally { Stop-LocalEshopMock $mock }
    }

    It 'refuses to create sessions if the measured experiment is disabled' {
        $mock = Start-LocalEshopFormMock -ExperimentDisabled
        try {
            $message = ''
            try { & (Join-Path $scriptRoot 'Generate-TrafficAndExperiments.ps1') -BaseUrl $mock.BaseUrl -Sessions 200 }
            catch { $message = $_.Exception.Message }
            $message | Should Match 'experiment.*enabled'
            (Invoke-RestMethod -Uri "$($mock.BaseUrl)/mock/observed").sessions | Should Be 0
        }
        finally { Stop-LocalEshopMock $mock }
    }

    It 'refuses to create sessions for an unexpected experiment run' {
        $mock = Start-LocalEshopFormMock
        try {
            $message = ''
            try {
                & (Join-Path $scriptRoot 'Generate-TrafficAndExperiments.ps1') -BaseUrl $mock.BaseUrl `
                    -Sessions 200 -ExpectedRunId 'wrong-run'
            }
            catch { $message = $_.Exception.Message }
            $message | Should Match 'does not match'
            (Invoke-RestMethod -Uri "$($mock.BaseUrl)/mock/observed").sessions | Should Be 0
        }
        finally { Stop-LocalEshopMock $mock }
    }

    It 'fails instead of claiming an order after a rejected checkout' {
        $mock = Start-LocalEshopFormMock -RejectOrder
        try {
            $message = ''
            try { & (Join-Path $scriptRoot 'Generate-DemoData.ps1') -BaseUrl $mock.BaseUrl -Rounds 1 }
            catch { $message = $_.Exception.Message }
            $message | Should Match 'Checkout/Place.*409'
            (Invoke-RestMethod -Uri "$($mock.BaseUrl)/mock/observed").counts.orders | Should Be 0
        }
        finally { Stop-LocalEshopMock $mock }
    }
}

Describe 'eShop App Configuration flag management with local doubles' {
    It 'snapshots, toggles, selects each persona ring, restores metadata, and restarts the selected slot' {
        $keys = @(
            'FeatureFlags:FreeShippingBanner', 'FeatureFlags:FlashSaleDiscount',
            'FeatureFlags:CheckoutV2Experiment', 'FeatureFlags:DarkLaunchSimilarItems',
            'FeatureTargets:CheckoutV2Experiment:0'
        )
        $state = @{ entries = @{}; restarts = 0 }
        foreach ($key in $keys) {
            $state.entries[$key] = @{
                key = $key; label = $null; locked = $false; content_type = 'text/plain'
                value = $(if ($key -like 'FeatureTargets:*') { 'vip' } else { 'false' })
                tags = @{ SecurityControl = 'Ignore' }; description = 'Demo flag'
            }
        }
        $azure = {
            param($Arguments)
            if (($Arguments -join ' ') -match '^appconfig kv show') {
                $key = $Arguments[[array]::IndexOf($Arguments, '--key') + 1]
                return [pscustomobject]@{ ExitCode = 0; StandardOutput = ($state.entries[$key] | ConvertTo-Json -Compress) }
            }
            if (($Arguments -join ' ') -match '^appconfig kv set') {
                $key = $Arguments[[array]::IndexOf($Arguments, '--key') + 1]
                $state.entries[$key].value = $Arguments[[array]::IndexOf($Arguments, '--value') + 1]
                if ($Arguments -notcontains 'SecurityControl=Ignore' -or $Arguments -notcontains 'Demo flag') {
                    throw 'Flag metadata was not preserved.'
                }
                return [pscustomobject]@{ ExitCode = 0; StandardOutput = '' }
            }
            if (($Arguments -join ' ') -match '^webapp restart') {
                if ($Arguments -notcontains 'staging') { throw 'Wrong slot restarted.' }
                $state.restarts++
                return [pscustomobject]@{ ExitCode = 0; StandardOutput = '' }
            }
            throw "Unexpected mocked Azure command: $($Arguments -join ' ')"
        }.GetNewClosure()
        $snapshot = Join-Path $testWorkspace ('eshop-flags-' + [guid]::NewGuid().ToString('N') + '.json')
        $script = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
        $common = @{
            StoreName = 'eshop-demo'; SnapshotPath = $snapshot; ResourceGroup = 'demo-rg'
            AppName = 'eshop-demo'; Slot = 'staging'; AzureCliInvoker = $azure
        }
        try {
            & $script -Action snapshot @common
            ((Get-Content -LiteralPath $snapshot -Raw | ConvertFrom-Json).flags).Count | Should Be 5
            foreach ($case in @(
                @{ action = 'toggle-banner'; key = 'FeatureFlags:FreeShippingBanner'; value = 'true' }
                @{ action = 'dark-launch'; key = 'FeatureFlags:DarkLaunchSimilarItems'; value = 'true' }
                @{ action = 'promote-ring'; ring = 'Beta'; key = 'FeatureTargets:CheckoutV2Experiment:0'; value = 'beta' }
                @{ action = 'promote-ring'; ring = 'All'; key = 'FeatureFlags:CheckoutV2Experiment'; value = 'true' }
                @{ action = 'promote-ring'; ring = 'Off'; key = 'FeatureTargets:CheckoutV2Experiment:0'; value = '__disabled__' }
            )) {
                if ($case.ring) { & $script -Action $case.action -Ring $case.ring @common }
                else { & $script -Action $case.action -TargetState enabled @common }
                $state.entries[$case.key].value | Should Be $case.value
                & $script -Action restore @common
                $state.entries['FeatureTargets:CheckoutV2Experiment:0'].value | Should Be 'vip'
                $state.entries['FeatureFlags:CheckoutV2Experiment'].value | Should Be 'false'
                $state.entries['FeatureFlags:FreeShippingBanner'].value | Should Be 'false'
                $state.entries['FeatureFlags:DarkLaunchSimilarItems'].value | Should Be 'false'
            }
            $state.restarts | Should Be 10
        }
        finally { if (Test-Path -LiteralPath $snapshot) { Remove-Item -LiteralPath $snapshot -Force } }
    }

    It 'does not mutate flags when the saved snapshot is stale' {
        $keys = @(
            'FeatureFlags:FreeShippingBanner', 'FeatureFlags:FlashSaleDiscount',
            'FeatureFlags:CheckoutV2Experiment', 'FeatureFlags:DarkLaunchSimilarItems',
            'FeatureTargets:CheckoutV2Experiment:0'
        )
        $state = @{ entries = @{}; writes = 0 }
        foreach ($key in $keys) {
            $state.entries[$key] = @{
                key = $key; label = $null; locked = $false; content_type = 'text/plain'
                value = $(if ($key -like 'FeatureTargets:*') { 'beta' } else { 'false' })
                tags = @{}; description = $null
            }
        }
        $azure = {
            param($Arguments)
            if (($Arguments -join ' ') -match '^appconfig kv show') {
                $key = $Arguments[[array]::IndexOf($Arguments, '--key') + 1]
                return [pscustomobject]@{ ExitCode = 0; StandardOutput = ($state.entries[$key] | ConvertTo-Json -Compress) }
            }
            $state.writes++
            return [pscustomobject]@{ ExitCode = 0; StandardOutput = '' }
        }.GetNewClosure()
        $snapshot = Join-Path $testWorkspace ('eshop-stale-' + [guid]::NewGuid().ToString('N') + '.json')
        $script = Join-Path $scriptRoot 'Manage-DemoFeatureFlags.ps1'
        $common = @{
            StoreName = 'eshop-demo'; SnapshotPath = $snapshot; ResourceGroup = 'demo-rg'
            AppName = 'eshop-demo'; Slot = 'production'; AzureCliInvoker = $azure
        }
        try {
            & $script -Action snapshot @common
            $state.entries['FeatureFlags:FlashSaleDiscount'].value = 'true'
            $message = ''
            try { & $script -Action toggle-banner @common } catch { $message = $_.Exception.Message }
            $message | Should Match 'changed since'
            $state.writes | Should Be 0
        }
        finally { if (Test-Path -LiteralPath $snapshot) { Remove-Item -LiteralPath $snapshot -Force } }
    }
}

Describe 'eShop diagnostics feedback with local doubles' {
            It 'uses the actual eShop info shape, verifies evidence, and restores diagnostics' {
                $state = @{ diagnostics = 'false'; requests = [Collections.Generic.List[string]]::new() }
                $azure = {
                    param($Arguments, $TimeoutMilliseconds)
                    $output = ''
                    if ($Arguments[0] -eq 'extension') {
                        $output = '{}'
                    }
                    elseif ($Arguments[0] -eq 'webapp' -and $Arguments[1] -eq 'show') {
                        $output = '{"id":"/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/demo/providers/Microsoft.Web/sites/eshop-demo","hostNames":["eshop.example.invalid"]}'
                    }
                    elseif (($Arguments -join ' ') -match '^webapp config appsettings list') {
                        $output = "[{`"name`":`"Diagnostics__EnableSimulation`",`"value`":`"$($state.diagnostics)`",`"slotSetting`":true}]"
                    }
                    elseif (($Arguments -join ' ') -match '^webapp config appsettings set') {
                        $entry = @($Arguments | Where-Object { $_ -like 'Diagnostics__EnableSimulation=*' })[0]
                        $state.diagnostics = ($entry -split '=', 2)[1]
                        $output = '{}'
                    }
                    elseif ($Arguments[0] -eq 'rest') {
                        $output = '{"properties":{"appSettingNames":["Diagnostics__EnableSimulation"]}}'
                    }
                    elseif ($Arguments[0] -eq 'monitor') {
                        $output = '[{"evidenceCount":1}]'
                    }
                    elseif ($Arguments[0] -eq 'boards') {
                        $output = '{"id":123}'
                    }
                    else { throw "Unexpected mocked Azure command: $($Arguments -join ' ')" }
                    [pscustomobject]@{ ExitCode = 0; StandardOutput = $output }
                }.GetNewClosure()
                $http = {
                    param($Uri, $Method, $Headers, $Body, $TimeoutMilliseconds)
                    $state.requests.Add("$Method $Uri")
                    if ($Uri -match '/health/ready') { return [pscustomobject]@{ StatusCode = 200; Body = 'Healthy' } }
                    if ($Uri -match '/api/info') {
                        return [pscustomobject]@{ StatusCode = 200; Body = '{"slotRole":"production","version":"1.1.0","gitSha":"0123456789012345678901234567890123456789"}' }
                    }
                    if ($Uri -match '/api/diagnostics/simulate' -and $Method -eq 'GET') {
                        return [pscustomobject]@{ StatusCode = $(if ($state.diagnostics -eq 'true') { 200 } else { 404 }); Body = '{}' }
                    }
                    if ($Uri -match '/api/diagnostics/simulate' -and $Method -eq 'POST') {
                        return [pscustomobject]@{ StatusCode = 500; Body = '' }
                    }
                    throw "Unexpected mocked HTTP request: $Method $Uri"
                }.GetNewClosure()
                $oldToken = $env:AZURE_DEVOPS_EXT_PAT
                $oldExtensions = $env:AZURE_EXTENSION_DIR
                try {
                    $env:AZURE_DEVOPS_EXT_PAT = 'test-only'
                    $env:AZURE_EXTENSION_DIR = $testWorkspace
                    $result = & (Join-Path $scriptRoot 'Invoke-DemoBugFeedback.ps1') `
                        -ResourceGroup 'demo' -AppName 'eshop-demo' -ProductionBaseUrl 'https://eshop.example.invalid' `
                        -OrganizationUrl 'https://dev.azure.com/contoso' -Project 'demo' -AreaPath 'demo' `
                        -IterationPath 'demo\Sprint 5' -WorkspaceId '22222222-2222-2222-2222-222222222222' `
                        -AppInsightsResourceId '/subscriptions/11111111-1111-1111-1111-111111111111/resourceGroups/demo/providers/Microsoft.Insights/components/eshop-ai' `
                        -FaultCount 1 -ReadinessAttempts 1 -ReadinessDelaySeconds 0 -IngestionAttempts 1 -IngestionDelaySeconds 0 `
                        -AzureCliInvoker $azure -HttpInvoker $http
                    $result.BugId | Should Be 123
                    $result.EvidenceCount | Should Be 1
                    $state.diagnostics | Should Be 'false'
                    @($state.requests | Where-Object { $_ -match '^GET .*api/diagnostics/simulate' }).Count | Should Be 1
                    @($state.requests | Where-Object { $_ -match '^POST .*api/diagnostics/simulate' }).Count | Should Be 1
                }
                finally {
                    $env:AZURE_DEVOPS_EXT_PAT = $oldToken
                    $env:AZURE_EXTENSION_DIR = $oldExtensions
                }
            }
        }
