#Requires -Version 7.0

function Assert-AzDoTarget {
    param([Parameter(Mandatory)][string]$Organization, [Parameter(Mandatory)][string]$Project)
    if ([string]::IsNullOrWhiteSpace($Organization) -or [string]::IsNullOrWhiteSpace($Project)) {
        throw 'Organization and Project are required.'
    }
    $uri = $null
    if (-not [uri]::TryCreate($Organization, [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -notin @('https','http') -or $uri.UserInfo -or $uri.Query -or $uri.Fragment) {
        throw 'Organization must be an HTTP(S) URL without credentials, query, or fragment.'
    }
    if ($Project -match '[\x00-\x1f]') { throw 'Project contains a control character.' }
}

function ConvertFrom-AzJson {
    param([Parameter(Mandatory)][string]$Json)
    if ([string]::IsNullOrWhiteSpace($Json)) { throw 'Azure CLI returned empty JSON.' }
    return ($Json | ConvertFrom-Json -Depth 100)
}

function Escape-WiqlLiteral {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Value)
    return $Value.Replace("'", "''")
}

function Protect-AzDoError {
    param([string]$Text)
    $Text = $Text -replace '(?i)(authorization\s*[:=]\s*(?:basic|bearer)\s+)[^\s,;]+', '$1[REDACTED]'
    $Text = $Text -replace '(?i)((?:pat|token|password|secret|access[_-]?token)\s*[:=]\s*["'']?)[^\s,"'';]+', '$1[REDACTED]'
    return $Text
}

function Get-AzDoCommandName {
    param([string[]]$Arguments)
    if ($Arguments.Count -ge 2) {
        if ($Arguments[0] -ceq 'devops' -and $Arguments[1] -cin @('invoke','project','team')) {
            return "devops $($Arguments[1])"
        }
        if ($Arguments[0] -ceq 'boards' -and $Arguments[1] -cin @('work-item','query','iteration','area')) {
            return "boards $($Arguments[1])"
        }
    }
    return 'command'
}

function Invoke-AzDo {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Organization,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Project,
        [Parameter(Mandatory)][string[]]$Arguments,
        [switch]$NoProject,
        [switch]$DryRun,
        [switch]$NoRetry
    )
    Assert-AzDoTarget -Organization $Organization -Project $Project
    foreach ($arg in $Arguments) {
        if ($arg -match '^(--organization|--org|--project|--detect)(=|$)' -or $arg -ceq '-p') {
            throw 'Target options must be supplied through the wrapper, not Arguments.'
        }
    }
    $isInvoke = $Arguments.Count -ge 2 -and $Arguments[0] -eq 'devops' -and $Arguments[1] -eq 'invoke'
    $isPolicyQueue = $Arguments.Count -ge 4 -and $Arguments[0] -ceq 'repos' -and
        $Arguments[1] -ceq 'pr' -and $Arguments[2] -ceq 'policy' -and $Arguments[3] -ceq 'queue'
    if ($isPolicyQueue) {
        if (-not $NoProject) { throw 'PR policy queue requires NoProject after explicit project verification.' }
        $id = 0
        $evaluationId = [guid]::Empty
        if ($Arguments.Count -ne 8 -or $Arguments[4] -cne '--id' -or
            -not [int]::TryParse($Arguments[5], [ref]$id) -or $id -le 0 -or
            $Arguments[6] -cne '--evaluation-id' -or
            -not [guid]::TryParse($Arguments[7], [ref]$evaluationId) -or $evaluationId -eq [guid]::Empty) {
            throw 'Invalid PR policy queue arguments.'
        }
        if (-not $DryRun) {
            # The queue command resolves a PR by ID and has no --project option.
            [long]$skip = 0
            $seenPages = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
            $verified = $false
            do {
                $read = @('repos','pr','list','--status','all','--top','100','--skip',"$skip",'--output','json')
                $page = @(ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -Arguments $read))
                if ($page.Count -gt 100) { throw 'Unexpected pull request page size.' }
                if ($page.Count) {
                    $pageKey = (@($page | ForEach-Object { [string]$_.pullRequestId }) -join ',')
                    if (-not $seenPages.Add($pageKey)) { throw 'Repeated pull request page.' }
                }
                foreach ($pr in $page) {
                    if ([int]$pr.pullRequestId -eq $id) {
                        if ([string]$pr.repository.project.name -cne $Project) {
                            throw 'The pull request does not match the explicitly targeted project.'
                        }
                        $verified = $true
                        break
                    }
                }
                if ($verified -or $page.Count -lt 100) { break }
                $skip += 100
            } while ($true)
            if (-not $verified) { throw 'The pull request was not found in the explicitly targeted project.' }
        }
        $NoRetry = $true
    }
    if ($NoProject) {
        $isProjectCommand = $Arguments.Count -ge 3 -and $Arguments[0] -eq 'devops' -and $Arguments[1] -eq 'project' -and $Arguments[2] -in @('list','create')
        if (-not $isProjectCommand -and -not $isInvoke -and -not $isPolicyQueue) { throw 'This command requires an explicit --project.' }
        if ($isProjectCommand -and $Arguments[2] -eq 'create') {
            $names = @()
            for ($i = 3; $i -lt $Arguments.Count; $i++) {
                if ($Arguments[$i] -in @('--name','-n') -and $i + 1 -lt $Arguments.Count) { $names += $Arguments[++$i] }
                elseif ($Arguments[$i] -match '^--name=(.*)$') { $names += $Matches[1] }
            }
            if ($names.Count -ne 1 -or $names[0] -cne $Project) { throw 'Project create name must match the explicit Project.' }
        }
        if ($isInvoke) {
            $routeIndex = [array]::IndexOf($Arguments, '--route-parameters')
            $projectRoutes = @()
            if ($routeIndex -ge 0) {
                for ($i = $routeIndex + 1; $i -lt $Arguments.Count -and -not $Arguments[$i].StartsWith('--'); $i++) {
                    if ($Arguments[$i] -match '^project=.+$') { $projectRoutes += $Arguments[$i] }
                }
            }
            if ($projectRoutes.Count -ne 1) { throw 'az devops invoke requires exactly one explicit project route.' }
        }
    } elseif ($isInvoke) { throw 'az devops invoke requires a project route, not --project.' }
    $all = [Collections.Generic.List[string]]::new()
    foreach ($arg in $Arguments) { $all.Add($arg) }
    $all.Add('--organization'); $all.Add($Organization)
    $all.Add('--detect'); $all.Add('false')
    if (-not $NoProject) { $all.Add('--project'); $all.Add($Project) }
    if ($DryRun) {
        Write-Information ("Plan: az " + (Get-AzDoCommandName -Arguments $Arguments)) -InformationAction Continue
        return
    }
    $cli = if ($env:AZ400_AZ_PATH) { $env:AZ400_AZ_PATH } else { (Get-Command az -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
    $prefix = @()
    $cmdArguments = $null
    if ($IsWindows -and $cli -match '\.cmd$') {
        # The MSI shim invokes this Python entry point; bypass cmd.exe for exact argv.
        $python = Join-Path (Split-Path (Split-Path $cli -Parent) -Parent) 'python.exe'
        if (Test-Path -LiteralPath $python -PathType Leaf) {
            $cli = $python
            $prefix = @('-IBm', 'azure.cli')
        } else {
            # cmd.exe cannot safely represent arbitrary arguments. Fail closed instead of
            # expanding metacharacters or silently changing the value.
            foreach ($arg in @($cli) + @($all)) {
                if ($arg -match '[%!"\r\n&|<>^]') { throw 'Unsafe argument for a cmd shim; use an executable Azure CLI entry point.' }
            }
            $quoted = @($cli) + @($all) | ForEach-Object { '"' + ($_ -replace '(\\+)$', '$1$1') + '"' }
            $cmdArguments = '/d /v:off /s /c "' + ($quoted -join ' ') + '"'
            $cli = $env:ComSpec
            $all.Clear()
        }
    }
    $attempts = if ($NoRetry) { 1 } else { 4 }
    for ($attempt = 1; $attempt -le $attempts; $attempt++) {
        $start = [Diagnostics.ProcessStartInfo]::new()
        $start.FileName = $cli
        $start.UseShellExecute = $false
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.CreateNoWindow = $true
        if ($cmdArguments) { $start.Arguments = $cmdArguments }
        else {
            foreach ($arg in $prefix) { [void]$start.ArgumentList.Add($arg) }
            foreach ($arg in $all) { [void]$start.ArgumentList.Add($arg) }
        }
        $process = [Diagnostics.Process]::new()
        $process.StartInfo = $start
        try {
            [void]$process.Start()
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            $process.WaitForExit()
            $out = $stdout.GetAwaiter().GetResult()
            $err = $stderr.GetAwaiter().GetResult()
            if ($process.ExitCode -eq 0) { return $out }
            if ($attempt -lt $attempts -and $err -match '(?i)(\b429\b|\b5\d\d\b|too many requests)') {
                Start-Sleep -Milliseconds (200 * [Math]::Pow(2, $attempt - 1))
                continue
            }
            $command = Get-AzDoCommandName -Arguments $Arguments
            throw ("az $command failed: " + (Protect-AzDoError $err))
        } finally { $process.Dispose() }
    }
}

function Invoke-AzDoRest {
    param(
        [Parameter(Mandatory)][string]$Organization,
        [Parameter(Mandatory)][string]$Project,
        [Parameter(Mandatory)][string]$ProjectId,
        [Parameter(Mandatory)][string]$Area,
        [Parameter(Mandatory)][string]$Resource,
        [string]$Method = 'GET',
        [string[]]$Route = @(),
        [string[]]$Query = @(),
        [string]$ApiVersion = '7.1',
        [object]$Body,
        [string]$MediaType = 'application/json',
        [Parameter(Mandatory)][string]$OutputDir,
        [switch]$DryRun,
        [switch]$NoRetry
    )
    $args = @('devops','invoke','--area',$Area,'--resource',$Resource,'--http-method',$Method,
        '--api-version',$ApiVersion,'--route-parameters',("project=$ProjectId")) + $Route + @('--output','json')
    if ($Query.Count) { $args += @('--query-parameters') + $Query }
    $file = $null
    try {
        if ($null -ne $Body) {
            if (-not $DryRun) {
                [void](New-Item -ItemType Directory -Force -Path $OutputDir)
                $file = Join-Path $OutputDir ("azdo-request-{0}.json" -f [guid]::NewGuid().ToString('N'))
                [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject $Body -Depth 100 -Compress), [Text.UTF8Encoding]::new($false))
            } else { $file = '<planned-request.json>' }
            $args += @('--in-file',$file,'--media-type',$MediaType)
        }
        $result = Invoke-AzDo -Organization $Organization -Project $Project -Arguments $args -NoProject -DryRun:$DryRun -NoRetry:$NoRetry
        if (-not $DryRun -and -not [string]::IsNullOrWhiteSpace($result)) { return ConvertFrom-AzJson $result }
    } finally {
        if ($file -and -not $DryRun) { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
    }
}

function Get-AzDoProject {
    param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Organization,
        [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Project, [switch]$DryRun)
    Assert-AzDoTarget -Organization $Organization -Project $Project
    if ($DryRun) { return }
    $found = [Collections.Generic.List[object]]::new()
    $tokens = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $continuation = ''
    do {
        $arguments = @('devops','project','list','--top','1000','--output','json')
        if ($continuation) { $arguments += @('--continuation-token',$continuation) }
        $result = ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -NoProject -Arguments $arguments)
        foreach ($candidate in @($result.value)) {
            if ($candidate.name -ceq $Project) { $found.Add($candidate) }
        }
        $continuation = if ($result.continuationToken) { [string]$result.continuationToken } else { [string]$result.continuation_token }
        if ($continuation -and -not $tokens.Add($continuation)) { throw 'Project listing returned a repeated continuation token.' }
    } while ($continuation)
    if ($found.Count -gt 1) { throw "Ambiguous project name: $Project" }
    if ($found.Count -eq 1) { return $found[0] }
}

function Assert-AzDoProjectAuthorization {
    param([Parameter(Mandatory)][object]$ProjectInfo, [Parameter(Mandatory)][string]$Scenario, [switch]$AllowExistingProject)
    $description = [string]$ProjectInfo.description
    $match = [regex]::Match($description, '\[AZ400-DEMO-MANAGED\] scenario=(NorthwindOrderOps|ContosoEShop|Both) runId=([A-Za-z0-9-]+)(?:\s|$)')
    if ($match.Success -and $match.Groups[1].Value -ceq $Scenario) { return $match.Groups[2].Value }
    if (-not $AllowExistingProject) { throw 'Existing project is not managed for this scenario; specify -AllowExistingProject to use it.' }
    return [guid]::NewGuid().ToString()
}

function New-AzDoProject {
    param([string]$Organization, [string]$Project, [string]$Scenario, [string]$RunId, [switch]$DryRun)
    $description = "[AZ400-DEMO-MANAGED] scenario=$Scenario runId=$RunId"
    $result = Invoke-AzDo -Organization $Organization -Project $Project -NoProject -DryRun:$DryRun -NoRetry -Arguments @('devops','project','create','--name',$Project,'--process','Agile','--description',$description,'--output','json')
    if (-not $DryRun) { return ConvertFrom-AzJson $result }
}

function Get-OrCreateIteration {
    param([string]$Organization, [string]$Project, [string]$ProjectId, [string]$Name, [datetime]$Start, [datetime]$Finish, [string]$OutputDir, [switch]$DryRun)
    $args = @{ Organization=$Organization; Project=$Project; ProjectId=$ProjectId; OutputDir=$OutputDir; Area='wit'; Resource='classificationnodes'; DryRun=$DryRun }
    if (-not $DryRun) {
        $root = Invoke-AzDoRest @args -Route @('structureGroup=iterations') -Query @('$depth=1') -ApiVersion '7.1'
        $existing = @($root.children | Where-Object { $_.name -ceq $Name })
        if ($existing.Count) { return $existing[0] }
    }
    return Invoke-AzDoRest @args -Method POST -NoRetry -Route @('structureGroup=iterations') -Body @{ name=$Name; attributes=@{ startDate=$Start.ToString('yyyy-MM-dd'); finishDate=$Finish.ToString('yyyy-MM-dd') } }
}

function Get-OrCreateArea {
    param([string]$Organization, [string]$Project, [string]$ProjectId, [string]$Name, [string]$OutputDir, [switch]$DryRun)
    $args = @{ Organization=$Organization; Project=$Project; ProjectId=$ProjectId; OutputDir=$OutputDir; Area='wit'; Resource='classificationnodes'; DryRun=$DryRun }
    if (-not $DryRun) {
        $root = Invoke-AzDoRest @args -Route @('structureGroup=areas') -Query @('$depth=1')
        $existing = @($root.children | Where-Object { $_.name -ceq $Name })
        if ($existing.Count) { return $existing[0] }
    }
    return Invoke-AzDoRest @args -Method POST -NoRetry -Route @('structureGroup=areas') -Body @{ name=$Name }
}

function Get-OrCreateTeam {
    param([string]$Organization, [string]$Project, [string]$Name, [switch]$DryRun)
    if (-not $DryRun) {
        $teams = ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -Arguments @('devops','team','list','--output','json'))
        $existing = @($teams | Where-Object { $_.name -ceq $Name })
        if ($existing.Count) { return $existing[0] }
    }
    $result = Invoke-AzDo -Organization $Organization -Project $Project -DryRun:$DryRun -NoRetry -Arguments @('devops','team','create','--name',$Name,'--output','json')
    if (-not $DryRun) { return ConvertFrom-AzJson $result }
}

function Get-AzDoStateTransitions {
    param([Parameter(Mandatory)][ValidateSet('Epic','Feature','Story','Task','Bug')][string]$Type,
        [Parameter(Mandatory)][ValidateSet('New','Active','Resolved','Closed')][string]$State)
    if ($State -eq 'New') { return }
    if ($State -eq 'Resolved' -and $Type -in @('Task','Epic','Feature')) { throw "Invalid $Type state: $State" }
    'Active'
    if ($State -in @('Resolved','Closed') -and $Type -in @('Story','Bug')) { 'Resolved' }
    if ($State -eq 'Closed') { 'Closed' }
}

function Save-WorkItemMap {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][object]$Map)
    [void](New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force)
    [IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $Map -Depth 100), [Text.UTF8Encoding]::new($false))
}

function Get-WorkItemMap {
    param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $null }
    return ConvertFrom-AzJson ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8))
}

function New-AzDoSeedWiql {
    param([Parameter(Mandatory)][string]$Project)
    $name = Escape-WiqlLiteral $Project
    return "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = '$name' AND [System.Tags] CONTAINS 'az400-demo'"
}

function Find-AzDoSeedItem {
    param([object[]]$Items, [string]$Scenario, [string]$SeedId)
    $tag = "az400-seed:${Scenario}:$SeedId"
    $found = @($Items | Where-Object {
        $tags = @($_.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() })
        $tags -ccontains $tag
    })
    if ($found.Count -gt 1) { throw "Duplicate seed tag: $tag" }
    if ($found.Count) { return $found[0] }
}

function Get-AzDoSeedWaves {
    param([Parameter(Mandatory)][object[]]$Items)
    foreach ($types in @(@('Epic'), @('Feature'), @('Story'), @('Task','Bug'))) {
        $wave = @($Items | Where-Object { $_.type -in $types })
        [pscustomobject]@{ Items = $wave }
    }
}

function New-AzDoWorkItemPatch {
    param([Parameter(Mandatory)][object]$Item, [Parameter(Mandatory)][string]$Project,
        [Parameter(Mandatory)][string]$Organization, [int]$ParentId = 0)
    $values = [ordered]@{
        'System.Title' = [string]$Item.title
        'System.Description' = [System.Net.WebUtility]::HtmlEncode([string]$Item.description)
        'System.Tags' = ($Item.labels -join '; ')
        'System.AreaPath' = "$Project\$($Item.areaPath)"
        'System.IterationPath' = "$Project\$($Item.iterationPath)"
        'Microsoft.VSTS.Common.Priority' = [int]$Item.priority
    }
    if ($Item.type -eq 'Story') {
        $values['Microsoft.VSTS.Scheduling.StoryPoints'] = $Item.storyPoints
        $values['Microsoft.VSTS.Common.AcceptanceCriteria'] = (($Item.acceptanceCriteria | ForEach-Object { [System.Net.WebUtility]::HtmlEncode($_) }) -join '<br/>')
    }
    if ($Item.type -eq 'Task' -and $Item.state -eq 'Active') {
        $values['Microsoft.VSTS.Scheduling.RemainingWork'] = 8
    }
    foreach ($field in $values.Keys) {
        [pscustomobject]@{ op='add'; path="/fields/$field"; value=$values[$field] }
    }
    if ($ParentId -gt 0) {
        [pscustomobject]@{ op='add'; path='/relations/-'; value=@{
            rel='System.LinkTypes.Hierarchy-Reverse'
            url="$($Organization.TrimEnd('/'))/_apis/wit/workItems/$ParentId"
        } }
    }
}
