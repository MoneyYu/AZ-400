[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ResourceGroup,
    [Parameter(Mandatory)] [string] $AppName,
    [Parameter(Mandatory)] [string] $ProductionBaseUrl,
    [Parameter(Mandatory)] [string] $OrganizationUrl,
    [Parameter(Mandatory)] [string] $Project,
    [Parameter(Mandatory)] [string] $AreaPath,
    [Parameter(Mandatory)] [string] $IterationPath,
    [Parameter(Mandatory)] [string] $WorkspaceId,
    [Parameter(Mandatory)] [string] $AppInsightsResourceId,
    [ValidateRange(1, 10)] [int] $FaultCount = 3,
    [ValidateRange(1, 60)] [int] $ReadinessAttempts = 30,
    [ValidateRange(0, 30)] [int] $ReadinessDelaySeconds = 10,
    [ValidateRange(1, 60)] [int] $IngestionAttempts = 30,
    [ValidateRange(0, 30)] [int] $IngestionDelaySeconds = 10,
    [ValidateRange(1, 900)] [int] $WorkflowTimeoutSeconds = 600,
    [ValidateRange(1, 300)] [int] $CleanupTimeoutSeconds = 180,
    [ValidateRange(1, 120)] [int] $CommandTimeoutSeconds = 45,
    [Parameter(DontShow)] [scriptblock] $AzureCliInvoker,
    [Parameter(DontShow)] [scriptblock] $HttpInvoker
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (Test-Path Variable:PSNativeCommandUseErrorActionPreference) {
    $PSNativeCommandUseErrorActionPreference = $false
}

foreach ($value in @($ResourceGroup, $AppName, $ProductionBaseUrl, $OrganizationUrl, $Project, $AreaPath, $IterationPath, $WorkspaceId, $AppInsightsResourceId)) {
    if ([string]::IsNullOrWhiteSpace($value) -or $value -match '[<>\x00-\x1f]') {
        throw 'Replace every placeholder and provide all feedback parameters.'
    }
}
if ($ResourceGroup -notmatch '^[A-Za-z0-9_.()\-]+$' -or $AppName -notmatch '^[A-Za-z0-9][A-Za-z0-9-]*[A-Za-z0-9]$') {
    throw 'Resource group or web app name is invalid.'
}
$productionUri = $null
if (-not [Uri]::TryCreate($ProductionBaseUrl, [UriKind]::Absolute, [ref]$productionUri) -or
    $productionUri.Scheme -ne 'https' -or -not $productionUri.IsDefaultPort -or $productionUri.UserInfo -or
    $productionUri.Query -or $productionUri.Fragment -or $productionUri.AbsolutePath -ne '/') {
    throw 'Production URL must be an HTTPS origin without a path, query, credentials, or non-default port.'
}
$organizationUri = $null
if (-not [Uri]::TryCreate($OrganizationUrl, [UriKind]::Absolute, [ref]$organizationUri) -or
    $organizationUri.Scheme -ne 'https' -or -not $organizationUri.IsDefaultPort -or $organizationUri.UserInfo -or
    $organizationUri.Query -or $organizationUri.Fragment) {
    throw 'Supply a valid Azure DevOps Services organization URL.'
}
$validOrg = ($organizationUri.Host -ieq 'dev.azure.com' -and $organizationUri.AbsolutePath -match '^/[A-Za-z0-9][A-Za-z0-9._-]*/?$') -or
    ($organizationUri.Host -match '^[A-Za-z0-9][A-Za-z0-9-]*\.visualstudio\.com$' -and $organizationUri.AbsolutePath -eq '/')
if (-not $validOrg) { throw 'Organization URL must identify an Azure DevOps Services organization.' }
if (($AreaPath -ine $Project -and -not $AreaPath.StartsWith("$Project\", [StringComparison]::OrdinalIgnoreCase)) -or
    -not $IterationPath.StartsWith("$Project\", [StringComparison]::OrdinalIgnoreCase) -or
    ($IterationPath -split '\\')[-1] -ine 'Sprint 5') {
    throw 'Area and Sprint 5 iteration paths must belong to the supplied project.'
}
$workspaceGuid = [Guid]::Empty
if (-not [Guid]::TryParse($WorkspaceId, [ref]$workspaceGuid)) { throw 'WorkspaceId must be a Log Analytics workspace GUID.' }
$insightsPattern = '^/subscriptions/[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}/resourceGroups/[A-Za-z0-9_.()\-]+/providers/Microsoft\.Insights/components/[A-Za-z0-9_.()\-]+$'
if ($AppInsightsResourceId -notmatch $insightsPattern) { throw 'Supply the full Application Insights resource ID.' }
if ([string]::IsNullOrWhiteSpace($env:AZURE_DEVOPS_EXT_PAT) -or $env:AZURE_DEVOPS_EXT_PAT -match '^\$\(') {
    throw 'System.AccessToken is unavailable; grant the pipeline Build Service permission to create work items.'
}
if ([string]::IsNullOrWhiteSpace($env:AZURE_EXTENSION_DIR) -or
    -not [IO.Path]::IsPathFullyQualified($env:AZURE_EXTENSION_DIR) -or
    -not (Test-Path -LiteralPath $env:AZURE_EXTENSION_DIR -PathType Container)) {
    throw 'AZURE_EXTENSION_DIR must name the existing, trusted absolute extension directory.'
}

$settingName = 'Diagnostics__EnableSimulation'
$base = $productionUri.GetLeftPart([UriPartial]::Authority)
$previousDynamicInstall = [Environment]::GetEnvironmentVariable('AZURE_EXTENSION_USE_DYNAMIC_INSTALL', 'Process')
[Environment]::SetEnvironmentVariable('AZURE_EXTENSION_USE_DYNAMIC_INSTALL', 'no', 'Process')
$workflowClock = [Diagnostics.Stopwatch]::StartNew()
$cleanupClock = $null
$cleanupActive = $false
$azExecutable = $null

function Get-RemainingMilliseconds {
    $remaining = if ($cleanupActive) {
        [long]$CleanupTimeoutSeconds * 1000 - $cleanupClock.ElapsedMilliseconds
    }
    else {
        [long]$WorkflowTimeoutSeconds * 1000 - $workflowClock.ElapsedMilliseconds
    }
    if ($remaining -le 0) {
        $phase = if ($cleanupActive) { 'Cleanup' } else { 'Workflow' }
        throw "$phase deadline exceeded."
    }
    return [int]$remaining
}

function Wait-WithinBudget([int]$Seconds) {
    if ($Seconds -gt 0) {
        $delay = [Math]::Min($Seconds * 1000, (Get-RemainingMilliseconds))
        Start-Sleep -Milliseconds $delay
    }
    $null = Get-RemainingMilliseconds
}

function Invoke-Az([string[]]$Arguments) {
    $timeout = [Math]::Min($CommandTimeoutSeconds * 1000, (Get-RemainingMilliseconds))
    if ($AzureCliInvoker) {
        $commandResult = & $AzureCliInvoker -Arguments $Arguments -TimeoutMilliseconds $timeout
    }
    else {
        $commandResult = & (Join-Path $PSScriptRoot 'Invoke-BoundedProcess.ps1') `
            -FilePath $azExecutable -Arguments $Arguments -TimeoutMilliseconds $timeout
    }
    $null = Get-RemainingMilliseconds
    if ($null -eq $commandResult -or $commandResult.ExitCode -ne 0) {
        throw 'Azure CLI command failed; inspect the operation and permissions before retrying.'
    }
    return [string]$commandResult.StandardOutput
}

function Invoke-FeedbackHttp {
    param(
        [string]$Uri,
        [string]$Method = 'GET',
        [hashtable]$Headers = @{},
        [string]$Body = '',
        [int]$MaximumSeconds
    )
    $timeout = [Math]::Min($MaximumSeconds * 1000, (Get-RemainingMilliseconds))
    if ($HttpInvoker) {
        $httpResult = & $HttpInvoker -Uri $Uri -Method $Method -Headers $Headers -Body $Body -TimeoutMilliseconds $timeout
    }
    else {
        $httpResult = & (Join-Path $PSScriptRoot 'Invoke-BoundedHttp.ps1') `
            -Uri $Uri -Method $Method -Headers $Headers -Body $Body -TimeoutMilliseconds $timeout
    }
    $null = Get-RemainingMilliseconds
    return $httpResult
}

$result = $null
try {
    if (-not $AzureCliInvoker) {
        $azExecutable = (Get-Command az -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    }
    foreach ($extension in @('azure-devops', 'log-analytics')) {
        try {
            Invoke-Az -Arguments @('extension', 'show', '--name', $extension, '--only-show-errors', '--output', 'none') | Out-Null
        }
        catch {
            throw "Required Azure CLI extension '$extension' is unavailable; no setting was changed. $($_.Exception.Message)"
        }
    }

    $siteJson = Invoke-Az -Arguments @('webapp', 'show', '--resource-group', $ResourceGroup, '--name', $AppName,
        '--query', '{id:id,hostNames:hostNames}', '--only-show-errors', '--output', 'json')
    if (-not $siteJson) { throw 'Could not discover the target web app; no setting was changed.' }
    $site = $siteJson | ConvertFrom-Json -AsHashtable
    $sitePattern = '^/subscriptions/[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}/resourceGroups/[A-Za-z0-9_.()\-]+/providers/Microsoft\.Web/sites/[A-Za-z0-9-]+$'
    if ($site['id'] -notmatch $sitePattern -or $productionUri.Host -notin @($site['hostNames'])) {
        throw 'Production URL is not an assigned hostname of the selected web app.'
    }
    $slotConfigUri = "https://management.azure.com$($site['id'])/config/slotConfigNames?api-version=2022-03-01"

    function Get-DiagnosticsSetting {
        $json = Invoke-Az -Arguments @('webapp', 'config', 'appsettings', 'list', '--resource-group', $ResourceGroup,
            '--name', $AppName, '--query', "[?name=='Diagnostics__EnableSimulation'].{name:name,value:value,slotSetting:slotSetting}",
            '--only-show-errors', '--output', 'json')
        if (-not $json) { throw 'Could not read the previous diagnostics setting.' }
        $settings = @($json | ConvertFrom-Json -AsHashtable)
        if ($settings.Count -gt 1) { throw 'Diagnostics setting is duplicated.' }
        if ($settings.Count -eq 0) { return [pscustomobject]@{ Exists = $false; Value = $null; Sticky = $false } }
        $setting = $settings[0]
        if ($setting['name'] -cne $settingName -or $setting['value'] -notmatch '^(true|false)$' -or
            $setting['slotSetting'] -isnot [bool]) {
            throw 'The prior diagnostics setting must be an explicit boolean with a known slot-setting flag.'
        }
        return [pscustomobject]@{ Exists = $true; Value = [string]$setting['value']; Sticky = [bool]$setting['slotSetting'] }
    }

    function Get-SlotConfiguration {
        $json = Invoke-Az -Arguments @('rest', '--method', 'get', '--url', $slotConfigUri, '--only-show-errors', '--output', 'json')
        if (-not $json) { throw 'Could not inspect deployment slot setting names.' }
        $configuration = $json | ConvertFrom-Json -AsHashtable
        if ($configuration['properties'] -isnot [System.Collections.IDictionary]) {
            throw 'Slot configuration names response was invalid.'
        }
        return $configuration
    }

    function Set-DiagnosticsSetting([string] $Value) {
        Invoke-Az -Arguments @('webapp', 'config', 'appsettings', 'set', '--resource-group', $ResourceGroup,
            '--name', $AppName, '--settings', "$settingName=$Value", '--only-show-errors', '--output', 'none') | Out-Null
    }

    function Restore-StickyName([bool] $WasSticky) {
        $current = Get-SlotConfiguration
        $names = @($current['properties']['appSettingNames'] | Where-Object { $_ -is [string] })
        $isSticky = $names -icontains $settingName
        if ($WasSticky -and -not $isSticky) {
            $current['properties']['appSettingNames'] = @($names) + $settingName
            $body = @{ properties = $current['properties'] } | ConvertTo-Json -Depth 30 -Compress
            Invoke-Az -Arguments @('rest', '--method', 'put', '--url', $slotConfigUri, '--headers',
                'Content-Type=application/json', '--body', $body, '--only-show-errors', '--output', 'none') | Out-Null
        }
        elseif (-not $WasSticky -and $isSticky) {
            throw 'The sticky-setting name changed concurrently; manual recovery is required.'
        }
        $verified = Get-SlotConfiguration
        $verifiedNames = @($verified['properties']['appSettingNames'] | Where-Object { $_ -is [string] })
        if (($verifiedNames -icontains $settingName) -ne $WasSticky) { throw 'Sticky-setting restoration could not be verified.' }
    }

    $before = Get-DiagnosticsSetting
    $slotConfiguration = Get-SlotConfiguration
    $stickyBefore = @($slotConfiguration['properties']['appSettingNames'] | Where-Object { $_ -is [string] }) -icontains $settingName
    if ($before.Exists -and $before.Sticky -ne $stickyBefore) {
        throw 'Diagnostics slot-setting metadata is inconsistent; no setting was changed.'
    }
    if ($before.Exists) { Write-Host "Previous diagnostics setting: $($before.Value), slotSetting=$stickyBefore." }
    else { Write-Host "Previous diagnostics setting: absent, shared sticky name=$stickyBefore." }
    Write-Host 'Use an exclusive classroom window; a forced agent termination may require manual restoration.'

    $mutationAttempted = $false
    try {
        $mutationAttempted = $true
        Set-DiagnosticsSetting 'true'
        $ready = $false
        for ($attempt = 1; $attempt -le $ReadinessAttempts; $attempt++) {
            try {
                $health = Invoke-FeedbackHttp -Uri "$base/health/ready?x-ms-routing-name=self" -MaximumSeconds 20
                $infoResponse = Invoke-FeedbackHttp -Uri "$base/api/info?x-ms-routing-name=self" -MaximumSeconds 20
                if ($health.StatusCode -eq 200 -and $infoResponse.StatusCode -eq 200) {
                    $info = $infoResponse.Body | ConvertFrom-Json
                    if ($info.slot -ieq 'production' -and $info.diagnostics.enabled -eq $true) {
                        if ($info.mode.azureMonitor -ne $true) { throw 'Application Insights telemetry is not enabled on production.' }
                        $ready = $true
                        break
                    }
                }
            }
            catch {
                $null = Get-RemainingMilliseconds
                if ($_.Exception.Message -like '*telemetry is not enabled*') { throw }
            }
            if ($attempt -lt $ReadinessAttempts) { Wait-WithinBudget $ReadinessDelaySeconds }
        }
        if (-not $ready) { throw 'Production did not become ready with diagnostics enabled.' }

        $traceId = [Guid]::NewGuid().ToString('N')
        $parentIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        for ($i = 1; $i -le $FaultCount; $i++) {
            do { $parentId = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(8)).ToLowerInvariant() }
            while ($parentId -eq '0000000000000000' -or -not $parentIds.Add($parentId))
            $headers = @{ traceparent = "00-$traceId-$parentId-01"; 'Cache-Control' = 'no-cache' }
            $response = Invoke-FeedbackHttp -Uri "$base/api/diagnostics/simulate?x-ms-routing-name=self" `
                -Method POST -Headers $headers -Body '{"fault":"http500","delayMs":0}' -MaximumSeconds 30
            if ($response.StatusCode -ne 500) { throw "Controlled request $i returned HTTP $($response.StatusCode), not 500." }
        }
        Write-Host "Confirmed $FaultCount HTTP 500 responses; W3C trace ID: $traceId."

        $query = @"
AppRequests
| where TimeGenerated > ago(1h)
| where _ResourceId =~ '$AppInsightsResourceId'
| where OperationId == '$traceId'
| where tostring(ResultCode) == '500' and Url contains '/api/diagnostics/simulate'
| summarize evidenceCount = dcount(Id)
"@
        $evidenceCount = -1
        for ($attempt = 1; $attempt -le $IngestionAttempts; $attempt++) {
            try {
                $queryJson = Invoke-Az -Arguments @('monitor', 'log-analytics', 'query', '--workspace', $WorkspaceId,
                    '--analytics-query', $query, '--timespan', 'PT1H', '--only-show-errors', '--output', 'json')
            }
            catch { throw "Live Log Analytics query failed; no Bug was created. $($_.Exception.Message)" }
            if (-not $queryJson) {
                throw 'Live Log Analytics query failed; no Bug was created.'
            }
            try { $queryResult = ConvertFrom-Json -InputObject $queryJson -AsHashtable -Depth 30 -NoEnumerate }
            catch { throw 'Log Analytics returned invalid JSON; no Bug was created.' }
            if ($queryResult -isnot [array] -or $queryResult.Count -ne 1 -or
                $queryResult[0] -isnot [System.Collections.IDictionary] -or
                -not $queryResult[0].Contains('evidenceCount')) {
                throw 'Log Analytics returned an unexpected evidence result; no Bug was created.'
            }
            $count = $queryResult[0]['evidenceCount']
            if (($count -isnot [int] -and $count -isnot [long]) -or $count -lt 0 -or $count -gt [int]::MaxValue) {
                throw 'Log Analytics returned an invalid evidence count; no Bug was created.'
            }
            $evidenceCount = [int]$count
            if ($evidenceCount -eq $FaultCount) { break }
            if ($evidenceCount -gt $FaultCount) { throw 'Live evidence exceeded the expected unique request count.' }
            if ($attempt -lt $IngestionAttempts) { Wait-WithinBudget $IngestionDelaySeconds }
        }
        if ($evidenceCount -ne $FaultCount) {
            throw "Only $evidenceCount of $FaultCount correlated HTTP 500 requests were ingested; no Bug was created."
        }

        $resourceText = [Net.WebUtility]::HtmlEncode($AppInsightsResourceId)
        $description = "<p>Controlled classroom test: $FaultCount confirmed HTTP 500 requests.</p>" +
            "<p>Live evidence: workspace $WorkspaceId, Application Insights $resourceText, AppRequests OperationId <code>$traceId</code>.</p>"
        $title = "Classroom feedback: $FaultCount correlated checkout diagnostics failures"
        try {
            $bugJson = Invoke-Az -Arguments @('boards', 'work-item', 'create', '--org', $OrganizationUrl,
                '--project', $Project, '--type', 'Bug', '--title', $title, '--description', $description,
                '--area', $AreaPath, '--iteration', $IterationPath, '--only-show-errors', '--output', 'json')
        }
        catch { throw "Bug creation failed or timed out; check Boards before retrying. $($_.Exception.Message)" }
        if (-not $bugJson) {
            throw 'Bug creation failed or returned no result; check Boards before retrying.'
        }
        $bug = $bugJson | ConvertFrom-Json -AsHashtable
        $bugId = 0
        if (-not [int]::TryParse([string]$bug['id'], [ref]$bugId) -or $bugId -le 0) {
            throw 'Bug response had no valid ID; check Boards before retrying.'
        }
        $bugUrl = "$($organizationUri.AbsoluteUri.TrimEnd('/'))/$([Uri]::EscapeDataString($Project))/_workitems/edit/$bugId"
        Write-Host ("Created Bug {0}: {1}" -f $bugId, $bugUrl)
        $result = [pscustomobject]@{ BugId = $bugId; Url = $bugUrl; TraceId = $traceId; EvidenceCount = $evidenceCount }
    }
    catch {
        if ($_.Exception.Message -match '(?i)timed out|deadline') {
            Write-Warning 'A timed-out remote change may still complete; manually recheck diagnostics and Boards before retrying.'
        }
        throw
    }
    finally {
        if ($mutationAttempted) {
            $cleanupClock = [Diagnostics.Stopwatch]::StartNew()
            $cleanupActive = $true
            Write-Host "Restoring diagnostics with a separate $CleanupTimeoutSeconds-second cleanup budget."
            try {
                try {
                    if ($before.Exists) { Set-DiagnosticsSetting $before.Value }
                    else {
                        Invoke-Az -Arguments @('webapp', 'config', 'appsettings', 'delete', '--resource-group',
                            $ResourceGroup, '--name', $AppName, '--setting-names', $settingName,
                            '--only-show-errors', '--output', 'none') | Out-Null
                    }
                }
                finally { Restore-StickyName $stickyBefore }
                $after = Get-DiagnosticsSetting
                if ($after.Exists -ne $before.Exists -or
                    ($before.Exists -and ($after.Value -cne $before.Value -or $after.Sticky -ne $before.Sticky))) {
                    throw 'Diagnostics setting restoration did not verify.'
                }
                Write-Host 'Restored and verified the original diagnostics setting and sticky flag.'
            }
            catch {
                throw "RESTORE FAILED. Use the previously logged setting and sticky state for manual recovery. $($_.Exception.Message)"
            }
        }
    }
}
finally {
    [Environment]::SetEnvironmentVariable('AZURE_EXTENSION_USE_DYNAMIC_INSTALL', $previousDynamicInstall, 'Process')
}
if ($null -ne $result) { $result }
