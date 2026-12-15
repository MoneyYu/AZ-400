#Requires -Version 7.0

$automation = Split-Path -Parent $PSScriptRoot
. (Join-Path $automation 'lib\AzDoCli.ps1')

Describe 'Azure DevOps CLI boundary' {
    BeforeEach {
        $script:oldAzPath = $env:AZ400_AZ_PATH
        $env:AZ400_AZ_PATH = 'az-test'
    }

    AfterEach {
        $env:AZ400_AZ_PATH = $script:oldAzPath
    }

    It 'injects the explicit organization project and detect false' {
        (Get-Command Invoke-AzDoProcess -ErrorAction SilentlyContinue) | Should Not BeNullOrEmpty
        Mock Invoke-AzDoProcess {
            [pscustomobject]@{ ExitCode=0; StdOut='{"ok":true}'; StdErr='' }
        }

        Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project 'A Project' `
            -Arguments @('boards','work-item','show','--id','123') | Out-Null

        Assert-MockCalled Invoke-AzDoProcess -Times 1 -Exactly -ParameterFilter {
            $Arguments -contains '--organization' -and
            $Arguments -contains 'https://dev.azure.com/example' -and
            $Arguments -contains '--project' -and
            $Arguments -contains 'A Project' -and
            $Arguments -contains '--detect' -and
            $Arguments -contains 'false'
        }
    }

    It 'performs zero process calls for dry-run' {
        (Get-Command Invoke-AzDoProcess -ErrorAction SilentlyContinue) | Should Not BeNullOrEmpty
        $script:dryRunReachedProcess = $false
        Mock Invoke-AzDoProcess {
            $script:dryRunReachedProcess = $true
            throw 'dry-run reached the process boundary'
        }
        Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P `
            -Arguments @('boards','query') -DryRun
        $script:dryRunReachedProcess | Should Be $false
    }

    It 'allows only intentional projectless command families' {
        foreach ($arguments in @(
            @('devops','project','list'),
            @('devops','invoke','--area','distributedtask','--resource','pools'),
            @('repos','pr','policy','queue','--id','42','--evaluation-id','11111111-1111-1111-1111-111111111111'),
            @('pipelines','pool','list')
        )) {
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P `
                -Arguments $arguments -NoProject -DryRun } | Should Not Throw
        }
        { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P `
            -Arguments @('boards','work-item','create') -NoProject -DryRun } | Should Throw 'project'
    }

    It 'adds a project route only for project-scoped REST calls' {
        Mock Invoke-AzDo {
            if ($DryRun) { return }
            '{"value":[]}'
        }
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area git -Resource repositories | Out-Null
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -OrgLevel `
            -OutputDir $TestDrive -Area distributedtask -Resource pools | Out-Null

        Assert-MockCalled Invoke-AzDo -Times 1 -Exactly -ParameterFilter {
            $NoProject -and $Arguments -contains 'project=project-id'
        }
        Assert-MockCalled Invoke-AzDo -Times 1 -Exactly -ParameterFilter {
            $NoProject -and $Arguments -notcontains 'project=project-id'
        }
    }

    It 'normalizes preview versions and ignores empty route and query values' {
        Mock Invoke-AzDo { '{"value":[]}' }
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area policy -Resource evaluations -ApiVersion '7.1-preview.1' `
            -Route @('',$null,'  ') -Query @('',$null,'includeNotApplicable=true') | Out-Null

        Assert-MockCalled Invoke-AzDo -Times 1 -Exactly -ParameterFilter {
            $Arguments -contains '7.1-preview' -and
            $Arguments -notcontains '7.1-preview.1' -and
            @($Arguments | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count -eq 0
        }
    }

    It 'passes JSON Patch arrays to Invoke-RestMethod as UTF-8 byte arrays' {
        $script:capturedHttpBody = $null
        Mock Invoke-RestMethod {
            $script:capturedHttpBody = $Body
            [pscustomobject]@{ ok=$true }
        }
        $patch = @(@{ op='add'; path='/fields/System.State'; value='Active' })
        Invoke-AzDoHttp -Uri 'https://dev.azure.com/example/project/_apis/wit/workitems/1' `
            -Method PATCH -ContentType 'application/json-patch+json' -AuthHeader 'Basic test' `
            -Body $patch -NoRetry | Out-Null

        Assert-MockCalled Invoke-RestMethod -Times 1 -Exactly
        $script:capturedHttpBody -is [byte[]] | Should Be $true
        $json = [Text.Encoding]::UTF8.GetString($script:capturedHttpBody)
        $json.StartsWith('[') | Should Be $true
        $json.Contains('/fields/System.State') | Should Be $true
    }

    It 'uses direct REST for work-item URLs methods content types and auth' {
        Mock Invoke-AzDoHttp { [pscustomobject]@{ ok=$true } }
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area wit -Resource workitems -Route @('') -AuthHeader 'Basic test-auth' `
            -Query @('ids=1,2','$expand=Relations') | Out-Null
        $body = @(@{ op='add'; path='/fields/System.State'; value='Active' })
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area wit -Resource workitems -Method PATCH -Route @('id=42') `
            -MediaType 'application/json-patch+json' -AuthHeader 'Basic test-auth' -Body $body | Out-Null

        Assert-MockCalled Invoke-AzDoHttp -Times 1 -Exactly -ParameterFilter {
            $Uri -ceq 'https://dev.azure.com/example/project-id/_apis/wit/workitems?api-version=7.1&ids=1,2&$expand=Relations' -and
            $Method -eq 'GET' -and $ContentType -eq 'application/json' -and $AuthHeader -eq 'Basic test-auth'
        }
        Assert-MockCalled Invoke-AzDoHttp -Times 1 -Exactly -ParameterFilter {
            $Uri -ceq 'https://dev.azure.com/example/project-id/_apis/wit/workitems/42?api-version=7.1' -and
            $Method -eq 'PATCH' -and $ContentType -eq 'application/json-patch+json' -and
            $AuthHeader -eq 'Basic test-auth' -and $Body[0].path -eq '/fields/System.State'
        }
    }

    It 'uses direct REST for pull-request URLs methods content types and auth' {
        Mock Invoke-AzDoHttp { [pscustomobject]@{ id=1 } }
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area git -Resource pullrequests -Method POST `
            -Route @('repositoryId=repo-id') -AuthHeader 'Bearer test-token' -Body @{ title='PR' } | Out-Null
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area git -Resource pullrequests -Method PATCH `
            -Route @('repositoryId=repo-id','pullRequestId=9') -AuthHeader 'Bearer test-token' `
            -Body @{ status='completed' } | Out-Null

        Assert-MockCalled Invoke-AzDoHttp -Times 1 -Exactly -ParameterFilter {
            $Uri -ceq 'https://dev.azure.com/example/project-id/_apis/git/repositories/repo-id/pullrequests?api-version=7.1' -and
            $Method -eq 'POST' -and $ContentType -eq 'application/json' -and
            $AuthHeader -eq 'Bearer test-token' -and $Body.title -eq 'PR'
        }
        Assert-MockCalled Invoke-AzDoHttp -Times 1 -Exactly -ParameterFilter {
            $Uri -ceq 'https://dev.azure.com/example/project-id/_apis/git/repositories/repo-id/pullrequests/9?api-version=7.1' -and
            $Method -eq 'PATCH' -and $Body.status -eq 'completed'
        }
    }

    It 'plans direct REST without starting HTTP' {
        $script:directDryRunHttp = $false
        Mock Invoke-AzDoHttp { $script:directDryRunHttp = $true }
        Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project P -ProjectId project-id `
            -OutputDir $TestDrive -Area wit -Resource workitems -Method GET -Route @('id=42') `
            -AuthHeader 'Bearer dry-run' -DryRun
        $script:directDryRunHttp | Should Be $false
    }

    It 'uses explicit auth then PAT then one cached Entra bearer token' {
        $oldHeader = $env:AZ400_REST_AUTH_HEADER
        $oldPat = $env:AZURE_DEVOPS_EXT_PAT
        $script:AzDoRestAuthHeader = $null
        try {
            $env:AZ400_REST_AUTH_HEADER = 'Bearer explicit'
            $env:AZURE_DEVOPS_EXT_PAT = 'ignored'
            Get-AzDoRestAuthHeader | Should Be 'Bearer explicit'

            $env:AZ400_REST_AUTH_HEADER = $null
            Get-AzDoRestAuthHeader | Should Be ("Basic " +
                [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(':ignored')))

            $env:AZURE_DEVOPS_EXT_PAT = $null
            $script:AzDoRestAuthHeader = $null
            Mock Get-AzDoAccessToken { 'cached-token' }
            Get-AzDoRestAuthHeader | Should Be 'Bearer cached-token'
            Get-AzDoRestAuthHeader | Should Be 'Bearer cached-token'
            Assert-MockCalled Get-AzDoAccessToken -Times 1 -Exactly
        } finally {
            $env:AZ400_REST_AUTH_HEADER = $oldHeader
            $env:AZURE_DEVOPS_EXT_PAT = $oldPat
            $script:AzDoRestAuthHeader = $null
        }
    }

}

Describe 'Seed helpers and target safety' {
    It 'maps Agile transitions by work-item type' {
        @(Get-AzDoStateTransitions -Type Task -State Closed) -join ',' | Should Be 'Active,Closed'
        @(Get-AzDoStateTransitions -Type Story -State Closed) -join ',' | Should Be 'Active,Resolved,Closed'
        @(Get-AzDoStateTransitions -Type Bug -State Resolved) -join ',' | Should Be 'Active,Resolved'
        { Get-AzDoStateTransitions -Type Task -State Resolved } | Should Throw 'Invalid Task state'
    }

    It 'builds one WIQL query for the exact project and demo tag' {
        $query = New-AzDoSeedWiql -Project "O'Brien"
        $query | Should Match "System.TeamProject.*O''Brien"
        $query | Should Match "System.Tags.*CONTAINS 'az400-demo'"
        @([regex]::Matches($query, 'WHERE')).Count | Should Be 1
    }

    It 'orders Epics Features Stories and Tasks Bugs parent first' {
        $items = @(Get-Content (Join-Path $automation 'data\ado-backlog-northwind.json') -Raw | ConvertFrom-Json)
        $waves = @(Get-AzDoSeedWaves -Items $items)
        $waves.Count | Should Be 4
        @($waves[0].Items | Where-Object type -ne Epic).Count | Should Be 0
        @($waves[1].Items | Where-Object type -ne Feature).Count | Should Be 0
        @($waves[2].Items | Where-Object type -ne Story).Count | Should Be 0
        @($waves[3].Items | Where-Object type -NotIn @('Task','Bug')).Count | Should Be 0
    }

    It 'rejects unsafe target values without starting Azure CLI' {
        { Assert-AzDoTarget -Organization 'https://token@dev.azure.com/example' -Project P } | Should Throw 'Organization'
        { Assert-AzDoTarget -Organization 'https://dev.azure.com/example?token=x' -Project P } | Should Throw 'Organization'
        { Invoke-AzDo -Organization '' -Project P -Arguments @('boards','query') } | Should Throw 'Organization'
    }

    It 'hydrates 300 items in two batches and only starts child waves after parent waves' {
        $fixture = Join-Path $PSScriptRoot ('.core-parallel-' + [guid]::NewGuid().ToString('N'))
        [void](New-Item -ItemType Directory -Force -Path (Join-Path $fixture 'lib'),(Join-Path $fixture 'data'))
        Copy-Item (Join-Path $automation '02-Seed-WorkItems.ps1') $fixture
        Copy-Item (Join-Path $automation 'data\ado-backlog-northwind.json') (Join-Path $fixture 'data')
        $events = Join-Path $fixture 'events'
        [void](New-Item -ItemType Directory -Path $events)
        $oldEventDir = $env:AZ400_CORE_EVENT_DIR
        $env:AZ400_CORE_EVENT_DIR = $events
        try {
            [IO.File]::WriteAllText((Join-Path $fixture 'lib\AzDoCli.ps1'), @'
function Assert-AzDoTarget {}
function Get-AzDoRestAuthHeader { 'Basic fixture-auth' }
function ConvertFrom-AzJson { param([string]$Json) $Json | ConvertFrom-Json -Depth 100 }
function Escape-WiqlLiteral { param([string]$Value) $Value.Replace("'", "''") }
function Write-TestEvent {
    param([hashtable]$Event)
    $Event.Tick = [datetime]::UtcNow.Ticks
    [IO.File]::WriteAllText((Join-Path $env:AZ400_CORE_EVENT_DIR ("{0}.json" -f [guid]::NewGuid().ToString('N'))),
        (ConvertTo-Json $Event -Depth 20 -Compress), [Text.UTF8Encoding]::new($false))
}
function Get-AzDoProject { [pscustomobject]@{ id='project-id'; name='P'; description='[AZ400-DEMO-MANAGED] scenario=NorthwindOrderOps runId=run-id' } }
function Assert-AzDoProjectAuthorization { 'run-id' }
function Save-WorkItemMap {}
function Get-AzDoStateTransitions {
    param([string]$Type,[string]$State)
    if ($State -eq 'New') { return }
    if ($State -eq 'Resolved' -and $Type -notin @('Story','Bug')) { throw "Invalid $Type state" }
    'Active'
    if ($State -in @('Resolved','Closed') -and $Type -in @('Story','Bug')) { 'Resolved' }
    if ($State -eq 'Closed') { 'Closed' }
}
function New-AzDoSeedWiql { param([string]$Project) "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = '$Project' AND [System.Tags] CONTAINS 'az400-demo'" }
function Get-AzDoSeedWaves {
    param([object[]]$Items)
    foreach ($types in @(@('Epic'),@('Feature'),@('Story'),@('Task','Bug'))) {
        [pscustomobject]@{ Items=@($Items | Where-Object { $_.type -in $types }) }
    }
}
function Find-AzDoSeedItem {
    param([object[]]$Items,[string]$Scenario,[string]$SeedId)
    @($Items | Where-Object { @($_.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() }) -ccontains "az400-seed:${Scenario}:$SeedId" }) | Select-Object -First 1
}
function New-AzDoWorkItemPatch {
    param([object]$Item,[string]$Project,[string]$Organization,[int]$ParentId=0)
    [pscustomobject]@{ op='add'; path='/fields/System.Title'; value=$Item.title }
    [pscustomobject]@{ op='add'; path='/fields/System.Description'; value=$Item.description }
    [pscustomobject]@{ op='add'; path='/fields/System.Tags'; value=($Item.labels -join '; ') }
    if ($ParentId) { [pscustomobject]@{ op='add'; path='/relations/-'; value=@{ url="$Organization/_apis/wit/workItems/$ParentId" } } }
}
function Invoke-AzDoRest {
    param($Organization,$Project,$ProjectId,$Area,$Resource,$Method='GET',$Route=@(),$Query=@(),$ApiVersion,$Body,$MediaType,$OutputDir,$AuthHeader,[switch]$DryRun,[switch]$NoRetry,[switch]$OrgLevel)
    if ($Area -eq 'wit' -and $Resource -eq 'wiql') {
        Write-TestEvent @{ kind='wiql'; query=$Body.query }
        return @{ workItems=@(1..300 | ForEach-Object { @{ id=$_ } }) }
    }
    if ($Area -eq 'wit' -and $Resource -eq 'workitems' -and $Method -eq 'GET') {
        $ids = @($Query | Where-Object { $_ -like 'ids=*' } | ForEach-Object { $_.Substring(4).Split(',') })
        if ($ids.Count) { Write-TestEvent @{ kind='batch'; count=$ids.Count; expand=(@($Query | Where-Object { $_ -eq '$expand=Relations' }).Count) }; return @{ value=@() } }
        Write-TestEvent @{ kind='single'; route=($Route -join ',') }
        return @{ id=[int]($Route[0] -replace '^id=',''); fields=@{ 'System.Tags'='' }; relations=@() }
    }
    $id = [int](($Route | Where-Object { $_ -like 'id=*' } | Select-Object -First 1) -replace '^id=','')
    return @{ id=$id; fields=@{ 'System.State'=([string]$Body[-1].value); 'System.Tags'='' }; relations=@() }
}
function Invoke-AzDo {
    param($Organization,$Project,[string[]]$Arguments,[switch]$NoProject,[switch]$DryRun,[switch]$NoRetry)
    $title = $Arguments[[array]::IndexOf($Arguments,'--title')+1]
    $type = $Arguments[[array]::IndexOf($Arguments,'--type')+1]
    $seed = (@($Arguments) | Where-Object { $_ -match '^System.Tags=' }) -replace '.*az400-seed:NorthwindOrderOps:([^;]+).*','$1'
    $id = 100 + ([Math]::Abs([string]$seed.GetHashCode()) % 1000000)
    Write-TestEvent @{ kind='create'; type=$type; seed=$seed }
    return (@{ id=$id; fields=@{ 'System.Title'=$title; 'System.WorkItemType'=$type; 'System.State'='New'; 'System.Tags'="az400-demo; az400-seed:NorthwindOrderOps:$seed" }; relations=@() } | ConvertTo-Json -Depth 20 -Compress)
}
'@, [Text.UTF8Encoding]::new($false))

            $result = & (Join-Path $fixture '02-Seed-WorkItems.ps1') -Organization 'https://dev.azure.com/example' `
                -Project P -Scenario NorthwindOrderOps -ThrottleLimit 4 -OutputDir (Join-Path $fixture 'out') -PassThruOnly
            $eventsRead = @(Get-ChildItem $events -Filter '*.json' | ForEach-Object {
                Get-Content $_.FullName -Raw | ConvertFrom-Json
            })
            $batches = @($eventsRead | Where-Object kind -eq batch | Sort-Object count -Descending)
            @($eventsRead | Where-Object kind -eq single).Count | Should Be 0
            $batches.Count | Should Be 2
            @($batches | ForEach-Object { $_.count }) -join ',' | Should Be '200,100'
            @($batches | ForEach-Object { $_.expand }) -join ',' | Should Be '1,1'
            @($eventsRead | Where-Object kind -eq create).Count | Should Be 300
            $result.items.Count | Should Be 300

            $ranks = @{
                Epic=0; Feature=1; 'User Story'=2; Task=3; Bug=3
            }
            foreach ($later in 1..3) {
                $previousTicks = @($eventsRead | Where-Object {
                    $_.kind -eq 'create' -and $ranks[[string]$_.type] -eq ($later - 1)
                } | Select-Object -ExpandProperty Tick)
                $laterTicks = @($eventsRead | Where-Object {
                    $_.kind -eq 'create' -and $ranks[[string]$_.type] -eq $later
                } | Select-Object -ExpandProperty Tick)
                (($laterTicks | Measure-Object -Minimum).Minimum -gt
                    ($previousTicks | Measure-Object -Maximum).Maximum) | Should Be $true
            }
            $scriptText = Get-Content (Join-Path $fixture '02-Seed-WorkItems.ps1') -Raw
            $scriptText | Should Match 'ForEach-Object\s+-Parallel'
            $scriptText | Should Match 'ThrottleLimit'
        } finally {
            $env:AZ400_CORE_EVENT_DIR = $oldEventDir
            Remove-Item $fixture -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'Dry-run orchestration and scenario split' {
    It 'plans Both in separate projects and forwards the selected pool' {
        $fixture = Join-Path $PSScriptRoot ('.core-both-' + [guid]::NewGuid().ToString('N'))
        [void](New-Item -ItemType Directory -Force -Path (Join-Path $fixture 'lib'))
        Copy-Item (Join-Path $automation 'Initialize-Az400Demo.ps1') $fixture
        Copy-Item (Join-Path $automation 'lib\AzDoCli.ps1') (Join-Path $fixture 'lib')
        [IO.File]::WriteAllText((Join-Path $fixture '00-Generate-DemoDatasets.ps1'), 'param($Scenario,[switch]$ValidateOnly)' + "`n")
        [IO.File]::WriteAllText((Join-Path $fixture '01-Setup-ProjectAndBoards.ps1'), @'
param($Organization,$Project,$Scenario,[switch]$CreateProject,[switch]$AllowExistingProject,$OutputDir,[switch]$DryRun)
[pscustomobject]@{ id="$Project-id"; runId="$Project-run" }
'@)
        [IO.File]::WriteAllText((Join-Path $fixture '02-Seed-WorkItems.ps1'), @'
param($Organization,$Project,$Scenario,$ManagedScenario,$OutputDir,$ThrottleLimit,[switch]$DryRun,[switch]$AllowExistingProject,[switch]$PassThruOnly,$ProjectId,$RunId)
[pscustomobject]@{ items=@{ 'EPIC-001'=42 } }
'@)
        [IO.File]::WriteAllText((Join-Path $fixture '03-Setup-ReposAndPRs.ps1'), @'
param($Organization,$Project,$Scenario,$WorkItemMap,$AgentPoolName,$OutputDir,[switch]$DryRun,[switch]$SkipGitPush)
Add-Content $env:AZ400_CORE_SPLIT_LOG "repo|$Project|$Scenario|$AgentPoolName"
'@)
        [IO.File]::WriteAllText((Join-Path $fixture '04-Setup-PipelinesAndEnvs.ps1'), @'
throw 'SkipPipelines should prevent delivery setup.'
'@)
        [IO.File]::WriteAllText((Join-Path $fixture '05-Verify-AzDoDemo.ps1'), @'
param($Organization,$Project,$Scenario,$AgentPoolName,$OutputDir,[switch]$DryRun)
Add-Content $env:AZ400_CORE_SPLIT_LOG "verify|$Project|$Scenario|$AgentPoolName"
'@)
        $oldLog = $env:AZ400_CORE_SPLIT_LOG
        $env:AZ400_CORE_SPLIT_LOG = Join-Path $fixture 'calls.txt'
        try {
            & (Join-Path $fixture 'Initialize-Az400Demo.ps1') -Organization 'https://dev.azure.com/example' `
                -Project EXAMPLE -Scenario Both -AgentPoolName Custom-Pool -SkipPipelines `
                -OutputDir (Join-Path $fixture 'output')
            $calls = @(Get-Content $env:AZ400_CORE_SPLIT_LOG)
            $calls -ccontains 'repo|EXAMPLE-OrderOps|NorthwindOrderOps|Custom-Pool' | Should Be $true
            $calls -ccontains 'repo|EXAMPLE-eShop|ContosoEShop|Custom-Pool' | Should Be $true
            $calls -ccontains 'verify|EXAMPLE-OrderOps|NorthwindOrderOps|Custom-Pool' | Should Be $false
            $calls -ccontains 'verify|EXAMPLE-eShop|ContosoEShop|Custom-Pool' | Should Be $false
            (Get-Content (Join-Path $fixture 'output\EXAMPLE-OrderOps\work-item-map.json') -Raw | ConvertFrom-Json).scenario |
                Should Be NorthwindOrderOps
            (Get-Content (Join-Path $fixture 'output\EXAMPLE-eShop\work-item-map.json') -Raw | ConvertFrom-Json).scenario |
                Should Be ContosoEShop
        } finally {
            $env:AZ400_CORE_SPLIT_LOG = $oldLog
            Remove-Item $fixture -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'completes the initializer dry-run without Azure CLI or output writes' {
        $out = Join-Path $PSScriptRoot ('.core-dry-' + [guid]::NewGuid().ToString('N'))
        $oldAz = $env:AZ400_AZ_PATH
        $env:AZ400_AZ_PATH = Join-Path $PSScriptRoot 'missing-az.exe'
        try {
            { & (Join-Path $automation 'Initialize-Az400Demo.ps1') `
                -Organization 'https://dev.azure.com/example' -Project EXAMPLE -Scenario Both `
                -DryRun -OutputDir $out } | Should Not Throw
            Test-Path $out | Should Be $false
        } finally { $env:AZ400_AZ_PATH = $oldAz }
    }
}
