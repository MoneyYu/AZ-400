#Requires -Version 7.0
function Assert-AzDoTarget {
    param([Parameter(Mandatory)][string]$Organization,[Parameter(Mandatory)][string]$Project)
    $uri = $null
    if ([string]::IsNullOrWhiteSpace($Organization) -or [string]::IsNullOrWhiteSpace($Project)) { throw 'Organization and Project are required.' }
    if (-not [uri]::TryCreate($Organization,[UriKind]::Absolute,[ref]$uri) -or
        $uri.Scheme -notin @('http','https') -or $uri.UserInfo -or $uri.Query -or $uri.Fragment) {
        throw 'Organization must be an HTTP(S) URL without credentials, query, or fragment.'
    }
    if ($Project -match '[\x00-\x1f]') { throw 'Project contains a control character.' }
}
function ConvertFrom-AzJson {
    param([Parameter(Mandatory)][string]$Json)
    if ([string]::IsNullOrWhiteSpace($Json)) { throw 'Azure CLI returned empty JSON.' }
    $Json | ConvertFrom-Json -Depth 100
}
function Escape-WiqlLiteral { param([AllowEmptyString()][string]$Value) $Value.Replace("'", "''") }
function Get-AzDoAccessToken { $token = & az account get-access-token --resource '499b84ac-1321-427f-aa17-267ca6975798' --query accessToken -o tsv 2>$null
    if($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace([string]$token)){throw 'Azure DevOps REST requires AZURE_DEVOPS_EXT_PAT or a working Entra token.'}
    [string]$token
}
function Get-AzDoRestAuthHeader {
    param([string]$AuthHeader)
    if($AuthHeader){return $AuthHeader}
    if($env:AZ400_REST_AUTH_HEADER){return $env:AZ400_REST_AUTH_HEADER}
    if($env:AZURE_DEVOPS_EXT_PAT){return 'Basic '+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(":$($env:AZURE_DEVOPS_EXT_PAT)"))}
    if(-not $script:AzDoRestAuthHeader){$script:AzDoRestAuthHeader='Bearer '+(Get-AzDoAccessToken).Trim()}
    $script:AzDoRestAuthHeader
}
function Invoke-AzDoHttp {
    param([Parameter(Mandatory)][string]$Uri,[string]$Method='GET',[string]$ContentType='application/json',[Parameter(Mandatory)][string]$AuthHeader,[object]$Body,[switch]$NoRetry)
    [byte[]]$payload = $null
    if ($null -ne $Body) { $payload = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $Body -Depth 100 -Compress)) }
    for($attempt=1;$attempt-le $(if($NoRetry){1}else{3});$attempt++){
        try{
            $args=@{Uri=$Uri;Method=$Method;Headers=@{Authorization=$AuthHeader};ContentType=$ContentType}
            if($null-ne$payload){$args.Body=$payload}
            Invoke-RestMethod @args; return
        }catch{
            $status=0; try{$status=[int]$_.Exception.Response.StatusCode}catch{}
            if($attempt-lt3-and-not$NoRetry-and($status-eq429-or$status-ge500-and$status-le599)){Start-Sleep -Milliseconds (200*[Math]::Pow(2,$attempt-1));continue}
            $message=if($_.ErrorDetails.Message){$_.ErrorDetails.Message}else{$_.Exception.Message}
            $message=$message-replace'(?i)(authorization\s*[:=]\s*(?:basic|bearer)\s+)[^\s,;]+','$1[REDACTED]'
            $message=$message-replace'(?i)((?:pat|token|password|secret|access[_-]?token)\s*[:=]\s*["'']?)[^\s,"'';]+','$1[REDACTED]'
            throw "Azure DevOps REST $Method failed: $message"
        }
    }
}
function Invoke-AzDoProcess {
    param([Parameter(Mandatory)][string]$FilePath,[string[]]$Prefix=@(),[Parameter(Mandatory)][string[]]$Arguments)
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $FilePath; $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true; $start.CreateNoWindow = $true
    $start.Environment['AZURE_DEVOPS_EXT_CONFIG_DIR'] = ''
    foreach ($value in @($Prefix) + @($Arguments)) { [void]$start.ArgumentList.Add($value) }
    $process = [Diagnostics.Process]::new(); $process.StartInfo = $start
    try {
        [void]$process.Start()
        $out = $process.StandardOutput.ReadToEndAsync(); $err = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        [pscustomobject]@{ ExitCode=$process.ExitCode; StdOut=$out.GetAwaiter().GetResult()
            StdErr=$err.GetAwaiter().GetResult() }
    } finally { $process.Dispose() }
}
function Invoke-AzDo {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Organization,[Parameter(Mandatory)][string]$Project,
        [Parameter(Mandatory)][string[]]$Arguments,[switch]$NoProject,[switch]$DryRun,[switch]$NoRetry)
    Assert-AzDoTarget -Organization $Organization -Project $Project
    if (@($Arguments | Where-Object { $_ -match '^(--organization|--org|--project|--detect)(=|$)' -or $_ -ceq '-p' }).Count) {
        throw 'Target options must be supplied through the wrapper, not Arguments.'
    }
    $isProject = $Arguments.Count -ge 3 -and $Arguments[0] -eq 'devops' -and
        $Arguments[1] -eq 'project' -and $Arguments[2] -in @('list','create')
    $isInvoke = $Arguments.Count -ge 2 -and $Arguments[0] -eq 'devops' -and $Arguments[1] -eq 'invoke'
    $isQueue = $Arguments.Count -ge 4 -and $Arguments[0] -eq 'repos' -and $Arguments[1] -eq 'pr' -and
        $Arguments[2] -eq 'policy' -and $Arguments[3] -eq 'queue'
    $isPoolAgent = $Arguments.Count -ge 2 -and $Arguments[0] -eq 'pipelines' -and $Arguments[1] -in @('pool','agent')
    if ($NoProject -and -not ($isProject -or $isInvoke -or $isQueue -or $isPoolAgent)) {
        throw 'This command requires an explicit --project.'
    }
    if ($isProject -and $Arguments[2] -eq 'create') {
        $index = [array]::IndexOf($Arguments,'--name')
        if ($index -lt 0 -or $Arguments[$index + 1] -cne $Project) { throw 'Project create name must match the explicit Project.' }
    }
    $all = @($Arguments) + @('--organization',$Organization,'--detect','false')
    if (-not $NoProject) { $all += @('--project',$Project) }
    if ($DryRun) { Write-Information "Plan: az $($Arguments[0]) $($Arguments[1])" -InformationAction Continue; return }
    $cli = if ($env:AZ400_AZ_PATH) { $env:AZ400_AZ_PATH } else {
        (Get-Command az -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
    $prefix = @()
    if ($IsWindows -and $cli -match '\.cmd$') {
        $python = Join-Path (Split-Path (Split-Path $cli -Parent) -Parent) 'python.exe'
        if (Test-Path -LiteralPath $python -PathType Leaf) { $cli=$python; $prefix=@('-IBm','azure.cli') }
    }
    for ($attempt=1; $attempt -le $(if($NoRetry){1}else{3}); $attempt++) {
        $run = Invoke-AzDoProcess -FilePath $cli -Prefix $prefix -Arguments $all
        if ($run.ExitCode -eq 0) { return $run.StdOut }
        if ($attempt -lt 3 -and -not $NoRetry -and $run.StdErr -match '(?im)(?:^|\s)(?:429|5\d{2})(?=\s|[;:,.]|$)') {
            Start-Sleep -Milliseconds (200 * [Math]::Pow(2,$attempt-1)); continue
        }
        $error = $run.StdErr -replace '(?i)(authorization\s*[:=]\s*(?:basic|bearer)\s+)[^\s,;]+','$1[REDACTED]'
        $error = $error -replace '(?i)((?:pat|token|password|secret|access[_-]?token)\s*[:=]\s*["'']?)[^\s,"'';]+','$1[REDACTED]'
        throw "az command failed: $error"
    }
}
function Invoke-AzDoRest {
    param([Parameter(Mandatory)][string]$Organization,[Parameter(Mandatory)][string]$Project,[string]$ProjectId,
        [Parameter(Mandatory)][string]$Area,[Parameter(Mandatory)][string]$Resource,[string]$Method='GET',
        [string[]]$Route=@(),[string[]]$Query=@(),[string]$ApiVersion='7.1',[object]$Body,
        [string]$MediaType='application/json',[string]$AuthHeader,[Parameter(Mandatory)][string]$OutputDir,
        [switch]$OrgLevel,[switch]$DryRun,[switch]$NoRetry)
    Assert-AzDoTarget -Organization $Organization -Project $Project
    $ApiVersion=$ApiVersion-replace'-preview\.\d+$','-preview'
    $Route=@($Route|Where-Object{-not [string]::IsNullOrWhiteSpace($_)})
    $Query=@($Query|Where-Object{-not [string]::IsNullOrWhiteSpace($_)})
    if ($OrgLevel -and $Route -match '^project=') { throw 'Org-level REST calls must not contain a project route.' }
    if (-not $OrgLevel -and -not $ProjectId) { throw 'ProjectId is required for project-scoped REST calls.' }
    $directWit=$Area-ieq'wit'-and$Resource-ieq'workitems'
    $directGit=$Area-ieq'git'-and$Resource-ieq'pullrequests'
    if($directWit-or$directGit){
        if($OrgLevel){throw 'Work items and pull requests require a project-scoped route.'}
        $url="$($Organization.TrimEnd('/'))/$ProjectId/_apis/"
        if($directWit){
            $id=@($Route|Where-Object{$_-like'id=*'}|ForEach-Object{$_.Substring(3)})[0]
            $url+="wit/workitems$(if($id){"/$id"})"
        }else{
            $repo=@($Route|Where-Object{$_-like'repositoryId=*'}|ForEach-Object{$_.Substring(13)})[0]
            if(-not $repo){throw 'Git pull-request REST calls require repositoryId.'}
            $pr=@($Route|Where-Object{$_-like'pullRequestId=*'}|ForEach-Object{$_.Substring(14)})[0]
            $url+="git/repositories/$repo/pullrequests$(if($pr){"/$pr"})"
        }
        $url+="?$((@("api-version=$ApiVersion")+$Query)-join'&')"
        if($DryRun){Write-Information "Plan: REST $Method $url" -InformationAction Continue;return}
        $header=Get-AzDoRestAuthHeader -AuthHeader $AuthHeader
        return Invoke-AzDoHttp -Uri $url -Method $Method -ContentType $MediaType -AuthHeader $header `
            -Body $Body -NoRetry:$NoRetry
    }
    $routes = @()
    if (-not $OrgLevel) { $routes += "project=$ProjectId" }
    $routes += @($Route)
    $args = @('devops','invoke','--area',$Area,'--resource',$Resource,'--http-method',$Method,
        '--api-version',$ApiVersion)
    if ($routes.Count) { $args += @('--route-parameters') + $routes }
    if ($Query.Count) { $args += @('--query-parameters') + $Query }
    $args += @('--output','json')
    $file = $null
    try {
        if ($null -ne $Body) {
            if ($DryRun) { $file='<planned-request.json>' }
            else {
                [void](New-Item -ItemType Directory -Force -Path $OutputDir)
                $file = Join-Path $OutputDir "azdo-$([guid]::NewGuid().ToString('N')).json"
                [IO.File]::WriteAllText($file,(ConvertTo-Json $Body -Depth 100 -Compress),[Text.UTF8Encoding]::new($false))
            }
            $args += @('--in-file',$file,'--media-type',$MediaType)
        }
        $raw = Invoke-AzDo -Organization $Organization -Project $Project -Arguments $args -NoProject `
            -DryRun:$DryRun -NoRetry:$NoRetry
        if (-not $DryRun -and $raw) { ConvertFrom-AzJson $raw }
    } finally { if ($file -and -not $DryRun) { Remove-Item $file -Force -ErrorAction SilentlyContinue } }
}
function Get-AzDoProject {
    param([Parameter(Mandatory)][string]$Organization,[Parameter(Mandatory)][string]$Project,[switch]$DryRun)
    $matches = @(); $token = ''
    if ($DryRun) { Invoke-AzDo -Organization $Organization -Project $Project -NoProject `
        -Arguments @('devops','project','list','--output','json') -DryRun; return }
    do {
        $args = @('devops','project','list','--top','1000','--output','json')
        if ($token) { $args += @('--continuation-token',$token) }
        $page = ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -NoProject -Arguments $args)
        $matches += @($page.value | Where-Object name -ceq $Project)
        $token = if ($page.continuationToken) { [string]$page.continuationToken } else { [string]$page.continuation_token }
    } while ($token)
    if ($matches.Count -gt 1) { throw "Ambiguous project name: $Project" }
    $matches | Select-Object -First 1
}
function New-AzDoProject {
    param([string]$Organization,[string]$Project,[string]$Scenario,[string]$RunId,[switch]$DryRun)
    $raw = Invoke-AzDo -Organization $Organization -Project $Project -NoProject -DryRun:$DryRun -NoRetry `
        -Arguments @('devops','project','create','--name',$Project,'--process','Agile','--description',
            "[AZ400-DEMO-MANAGED] scenario=$Scenario runId=$RunId",'--output','json')
    if (-not $DryRun) { ConvertFrom-AzJson $raw }
}
function Assert-AzDoProjectAuthorization {
    param([object]$ProjectInfo,[string]$Scenario,[switch]$AllowExistingProject)
    $match = [regex]::Match([string]$ProjectInfo.description,
        '\[AZ400-DEMO-MANAGED\] scenario=(NorthwindOrderOps|ContosoEShop|Both) runId=([A-Za-z0-9-]+)(?:\s|$)')
    if ($match.Success -and $match.Groups[1].Value -ceq $Scenario) { return $match.Groups[2].Value }
    if (-not $AllowExistingProject) { throw 'Existing project is not managed for this scenario; specify -AllowExistingProject to use it.' }
    [guid]::NewGuid().ToString()
}
function Get-OrCreateIteration {
    param([string]$Organization,[string]$Project,[string]$ProjectId,[string]$Name,[datetime]$Start,[datetime]$Finish,[string]$OutputDir,[switch]$DryRun)
    $target=@{ Organization=$Organization;Project=$Project;ProjectId=$ProjectId;OutputDir=$OutputDir
        Area='wit';Resource='classificationnodes';DryRun=$DryRun }
    if (-not $DryRun) {
        $root=Invoke-AzDoRest @target -Route @('structureGroup=iterations') -Query @('$depth=1')
        $found=@($root.children|Where-Object name -ceq $Name); if($found.Count){return $found[0]}
    }
    Invoke-AzDoRest @target -Method POST -NoRetry -Route @('structureGroup=iterations') `
        -Body @{name=$Name;attributes=@{startDate=$Start.ToString('yyyy-MM-dd');finishDate=$Finish.ToString('yyyy-MM-dd')}}
}
function Get-OrCreateArea {
    param([string]$Organization,[string]$Project,[string]$ProjectId,[string]$Name,[string]$OutputDir,[switch]$DryRun)
    $target=@{ Organization=$Organization;Project=$Project;ProjectId=$ProjectId;OutputDir=$OutputDir
        Area='wit';Resource='classificationnodes';DryRun=$DryRun }
    if(-not $DryRun){
        $root=Invoke-AzDoRest @target -Route @('structureGroup=areas') -Query @('$depth=1')
        $found=@($root.children|Where-Object name -ceq $Name); if($found.Count){return $found[0]}
    }
    Invoke-AzDoRest @target -Method POST -NoRetry -Route @('structureGroup=areas') -Body @{name=$Name}
}
function Get-OrCreateTeam {
    param([string]$Organization,[string]$Project,[string]$Name,[switch]$DryRun)
    if(-not $DryRun){
        $teams=ConvertFrom-AzJson (Invoke-AzDo -Organization $Organization -Project $Project -Arguments @('devops','team','list','--output','json'))
        $found=@($teams|Where-Object name -ceq $Name); if($found.Count){return $found[0]}
    }
    $raw=Invoke-AzDo -Organization $Organization -Project $Project -DryRun:$DryRun -NoRetry `
        -Arguments @('devops','team','create','--name',$Name,'--output','json')
    if(-not $DryRun){ConvertFrom-AzJson $raw}
}
function Get-AzDoStateTransitions {
    param([ValidateSet('Epic','Feature','Story','Task','Bug')][string]$Type,[ValidateSet('New','Active','Resolved','Closed')][string]$State)
    if($State -eq 'New'){return}
    if($State -eq 'Resolved' -and $Type -in @('Epic','Feature','Task')){throw "Invalid $Type state: $State"}
    'Active'; if($State -in @('Resolved','Closed') -and $Type -in @('Story','Bug')){'Resolved'}
    if($State -eq 'Closed'){'Closed'}
}
function Save-WorkItemMap {
    param([Parameter(Mandatory)][string]$Path,[Parameter(Mandatory)][object]$Map)
    [void](New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force); [IO.File]::WriteAllText($Path,(ConvertTo-Json $Map -Depth 100),[Text.UTF8Encoding]::new($false))
}
function Get-WorkItemMap {
    param([Parameter(Mandatory)][string]$Path)
    if(Test-Path -LiteralPath $Path -PathType Leaf){ConvertFrom-AzJson ([IO.File]::ReadAllText($Path))}
}
function New-AzDoSeedWiql {
    param([Parameter(Mandatory)][string]$Project); "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = '$(Escape-WiqlLiteral $Project)' AND [System.Tags] CONTAINS 'az400-demo'"
}
function Get-AzDoSeedWaves {
    param([Parameter(Mandatory)][object[]]$Items)
    foreach($types in @(@('Epic'),@('Feature'),@('Story'),@('Task','Bug'))){[pscustomobject]@{Items=@($Items|Where-Object type -in $types)}}
}
function Find-AzDoSeedItem {
    param([object[]]$Items,[string]$Scenario,[string]$SeedId)
    $tag="az400-seed:${Scenario}:$SeedId"
    $found=@($Items|Where-Object{@($_.fields.'System.Tags'-split';'|ForEach-Object{$_.Trim()})-ccontains $tag})
    if($found.Count-gt 1){throw "Duplicate seed tag: $tag"}; $found|Select-Object -First 1
}
function Get-AzDoDeliverySpec {
    param([Parameter(Mandatory)][string]$Scenario,[string]$AgentPoolName='AZ400-SelfHosted-Sandbox')
    @{Repo=$Scenario;Track=if($Scenario-ceq'NorthwindOrderOps'){'APP'}else{'ESHOP'};Pool=$AgentPoolName
        Feed='AZ400-Classroom';Green='feature/preseeded-q4-banner';Red='demo/vulnerable-dep-pr';History=@(
            @{Branch='history/catalog-navigation';Key='STORY-001';Title='Document catalog navigation';Strategy='squash'},
            @{Branch='history/order-review';Key='STORY-002';Title='Document order review';Strategy='noFastForward'},
            @{Branch='history/iteration-board';Key='STORY-003';Title='Document sprint board checks';Strategy='squash'},
            @{Branch='history/release-checklist';Key='STORY-004';Title='Document release checks';Strategy='noFastForward'},
            @{Branch='history/support-handoff';Key='STORY-005';Title='Document support handoff';Strategy='squash'})}
}
