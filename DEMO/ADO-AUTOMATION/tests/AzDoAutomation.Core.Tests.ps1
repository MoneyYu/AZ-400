#Requires -Version 7.0

$automation = Split-Path -Parent $PSScriptRoot
$library = Join-Path $automation 'lib\AzDoCli.ps1'
if (Test-Path $library) { . $library }

Describe 'Azure DevOps automation foundation' {
    It 'provides an explicitly targeted CLI wrapper' {
        [bool](Get-Command Invoke-AzDo -ErrorAction SilentlyContinue) | Should Be $true
    }

}

Describe 'CLI process and dry-run integration' {
        BeforeAll {
            $script:fakeDir = Join-Path $automation 'tests\.fake-cli'
            [void](New-Item -ItemType Directory -Force $script:fakeDir)
            $sourcePath = Join-Path $PSScriptRoot 'FakeAz.cs'
            $script:fakeExe = Join-Path $script:fakeDir 'az.exe'
            $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
            & $compiler /nologo /target:exe "/out:$script:fakeExe" /reference:System.Web.Extensions.dll $sourcePath
            if ($LASTEXITCODE -ne 0) { throw 'Fake CLI compilation failed.' }
            $script:oldAz = $env:AZ400_AZ_PATH
            $script:oldLog = $env:AZ400_FAKE_LOG
            $env:AZ400_AZ_PATH = $script:fakeExe
            $env:AZ400_FAKE_LOG = Join-Path $script:fakeDir 'calls.jsonl'
        }
        AfterAll {
            $env:AZ400_AZ_PATH = $script:oldAz
            $env:AZ400_FAKE_LOG = $script:oldLog
            Remove-Item $script:fakeDir -Force -Recurse -ErrorAction SilentlyContinue
        }
        It 'passes exact arguments and explicit targeting to the fake executable' {
            $result = Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project 'A Project' -Arguments @('boards','work-item','show','--id','123','--title','quote " and & 100%')
            (ConvertFrom-AzJson $result).ok | Should Be $true
            $call = @(Get-Content $env:AZ400_FAKE_LOG | Select-Object -Last 1 | ConvertFrom-Json)
            $call[-1] | Should Be 'A Project'
            ($call -contains 'quote " and & 100%') | Should Be $true
            ($call -contains '--organization') | Should Be $true
            ($call -contains 'https://dev.azure.com/example') | Should Be $true
            ($call -contains '--detect') | Should Be $true
            $call[([array]::IndexOf($call, '--detect') + 1)] | Should Be 'false'
        }
        It 'routes invoke by project without adding unsupported project option' {
            Invoke-AzDoRest -Organization 'https://dev.azure.com/example' -Project 'P' -ProjectId 'project-id' -OutputDir $script:fakeDir -Area wit -Resource wiql | Out-Null
            $call = @(Get-Content $env:AZ400_FAKE_LOG | Select-Object -Last 1 | ConvertFrom-Json)
            ($call -contains 'project=project-id') | Should Be $true
            ($call -contains '--project') | Should Be $false
            ($call -contains '--organization') | Should Be $true
            ($call -contains '--detect') | Should Be $true
        }
        It 'refuses a projectless write even if the caller asks for NoProject' {
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments @('boards','work-item','create','--title','bad') } | Should Throw 'project'
        }
        It 'refuses invoke without an explicit project route' {
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments @('devops','invoke','--area','wit','--resource','workitems') } | Should Throw 'project'
        }
        It 'redacts token patterns in CLI errors' {
            $env:AZ400_FAKE_ERROR = '1'
            try {
                $message = ''
                try { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -Arguments @('boards','query') } catch { $message = $_.Exception.Message }
                $message | Should Match '\[REDACTED\]'
                $message | Should Not Match 'sample-token-value'
            } finally { Remove-Item Env:\AZ400_FAKE_ERROR -ErrorAction SilentlyContinue }
        }
        It 'initializes both scenarios in dry-run without invoking az or writing output' {
            Remove-Item $env:AZ400_FAKE_LOG -Force -ErrorAction SilentlyContinue
            $outDir = Join-Path $script:fakeDir 'output'
            & (Join-Path $automation 'Initialize-Az400Demo.ps1') -Organization 'https://dev.azure.com/example' -Project 'EXAMPLE' -Scenario Both -DryRun -OutputDir $outDir
            Test-Path $env:AZ400_FAKE_LOG | Should Be $false
            Test-Path $outDir | Should Be $false
        }

        It 'seeds 300 items in parent-first waves and reuses them after a lost response and rerun' {
            $env:AZ400_FAKE_MODE = 'simulation'
            $env:AZ400_FAKE_STATE = Join-Path $script:fakeDir 'state.json'
            $env:AZ400_FAKE_LOST_RESPONSE = '1'
            $outDir = Join-Path $script:fakeDir 'seed-output'
            Remove-Item $env:AZ400_FAKE_LOG,$env:AZ400_FAKE_STATE -Force -ErrorAction SilentlyContinue
            try {
                & (Join-Path $automation 'Initialize-Az400Demo.ps1') -Organization 'https://dev.azure.com/example' -Project 'P' -Scenario NorthwindOrderOps -CreateProject -SkipGitPush -SkipPipelines -OutputDir $outDir
                $first = Get-WorkItemMap -Path (Join-Path $outDir 'work-item-map.json')
                $first.items.PSObject.Properties.Count | Measure-Object -Sum | Select-Object -ExpandProperty Sum | Should Be 300
                $directDir = Join-Path $script:fakeDir 'standalone'
                & (Join-Path $automation '02-Seed-WorkItems.ps1') -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps -OutputDir $directDir | Out-Null
                $direct = Get-WorkItemMap -Path (Join-Path $directDir 'work-item-map.json')
                $direct.projectId | Should Be 'project-id'
                $direct.runId | Should Be $first.runId
                & (Join-Path $automation 'Initialize-Az400Demo.ps1') -Organization 'https://dev.azure.com/example' -Project 'P' -Scenario NorthwindOrderOps -SkipGitPush -SkipPipelines -OutputDir $outDir
                $second = Get-WorkItemMap -Path (Join-Path $outDir 'work-item-map.json')
                $second.runId | Should Be $first.runId
                $second.items.'EPIC-001' | Should Be $first.items.'EPIC-001'
                $state = Get-Content $env:AZ400_FAKE_STATE -Raw | ConvertFrom-Json
                @($state.workItems).Count | Should Be 300
                $state.lostResponse | Should Be $true
                $state.invalidCalls | Should Be 0
                $state.lastWiql | Should Match "System.TeamProject.*'P'"
                $state.lastWiql | Should Match "System.Tags.*'az400-demo'"
                $second.organization | Should Be 'https://dev.azure.com/example'
                $second.projectId | Should Be 'project-id'
            } finally {
                Remove-Item Env:\AZ400_FAKE_MODE,Env:\AZ400_FAKE_STATE,Env:\AZ400_FAKE_LOST_RESPONSE -ErrorAction SilentlyContinue
            }
        }
}

Describe 'Seed helpers' {
    It 'rejects missing organization or project' {
        { Invoke-AzDo -Organization '' -Project p -Arguments @('boards','query') } | Should Throw 'Organization'
        { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project '' -Arguments @('boards','query') } | Should Throw 'Project'
        { Get-AzDoProject -Organization '' -Project p -DryRun } | Should Throw 'Organization'
        { Get-AzDoProject -Organization 'https://dev.azure.com/example' -Project '' -DryRun } | Should Throw 'Project'
    }

    It 'escapes project names in WIQL literals' {
        Escape-WiqlLiteral "O'Brien" | Should Be "O''Brien"
    }

    It 'rejects credentials or query tokens embedded in the organization URL' {
        { Assert-AzDoTarget -Organization 'https://token@dev.azure.com/example' -Project P } | Should Throw 'Organization'
        { Assert-AzDoTarget -Organization 'https://dev.azure.com/example?token=x' -Project P } | Should Throw 'Organization'
    }

    It 'rejects seeding a scenario outside the managed project scenario' {
        { & (Join-Path $automation '02-Seed-WorkItems.ps1') -Organization 'https://dev.azure.com/example' -Project P -Scenario ContosoEShop -ManagedScenario NorthwindOrderOps -DryRun } | Should Throw 'ManagedScenario'
    }

    It 'rejects a project-create name that differs from the explicit target' {
        { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -DryRun -Arguments @('devops','project','create','--name','Other') } | Should Throw 'Project'
    }

    It 'excludes positional values from command names in error and plan messages' {
        $command = Get-AzDoCommandName -Arguments @('boards','query','sample-token-value')
        $command | Should Be 'boards query'
    }

    It 'rejects unmanaged or mismatched projects unless explicitly allowed' {
        $unmanaged = [pscustomobject]@{ id='p'; name='P'; description='ordinary project' }
        { Assert-AzDoProjectAuthorization -ProjectInfo $unmanaged -Scenario NorthwindOrderOps } | Should Throw 'AllowExistingProject'
        $managed = [pscustomobject]@{ id='p'; name='P'; description='[AZ400-DEMO-MANAGED] scenario=Both runId=abc-123' }
        (Assert-AzDoProjectAuthorization -ProjectInfo $managed -Scenario Both) | Should Be 'abc-123'
        { Assert-AzDoProjectAuthorization -ProjectInfo $managed -Scenario ContosoEShop } | Should Throw 'AllowExistingProject'
        (Assert-AzDoProjectAuthorization -ProjectInfo $unmanaged -Scenario Both -AllowExistingProject) | Should Not BeNullOrEmpty
    }

    It 'uses valid Agile state transitions for each work-item type' {
        @(Get-AzDoStateTransitions -Type Task -State Closed) -join ',' | Should Be 'Active,Closed'
        @(Get-AzDoStateTransitions -Type Story -State Closed) -join ',' | Should Be 'Active,Resolved,Closed'
        @(Get-AzDoStateTransitions -Type Bug -State Resolved) -join ',' | Should Be 'Active,Resolved'
        { Get-AzDoStateTransitions -Type Task -State Resolved } | Should Throw 'Invalid Task state'
    }

    It 'builds valid task fields and the real parent relation' {
        $task = [pscustomobject]@{ type='Task'; title='active task'; description='details'; labels=@('az400-demo','az400-seed:NorthwindOrderOps:T-1'); areaPath='OrderOps'; iterationPath='Sprint 5'; priority=2; state='Active'; storyPoints=$null; acceptanceCriteria=@('done') }
        $patch = @(New-AzDoWorkItemPatch -Item $task -Project 'P' -Organization 'https://dev.azure.com/example' -ParentId 42)
        ($patch | Where-Object path -eq '/fields/Microsoft.VSTS.Scheduling.RemainingWork').value | Should Be 8
        ($patch | Where-Object path -eq '/fields/System.IterationPath').value | Should Be 'P\Sprint 5'
        ($patch | Where-Object path -eq '/relations/-').value.url | Should Be 'https://dev.azure.com/example/_apis/wit/workItems/42'
        @($patch | Where-Object path -eq '/fields/Microsoft.VSTS.Common.AcceptanceCriteria').Count | Should Be 0
    }

    It 'adds story points and acceptance criteria only for user stories' {
        $story = [pscustomobject]@{ type='Story'; title='story'; description='details'; labels=@('az400-demo'); areaPath='Platform'; iterationPath='Sprint 5'; priority=1; state='Active'; storyPoints=5; acceptanceCriteria=@('first','second') }
        $patch = @(New-AzDoWorkItemPatch -Item $story -Project 'P' -Organization 'https://dev.azure.com/example' -ParentId 123)
        ($patch | Where-Object path -eq '/fields/Microsoft.VSTS.Scheduling.StoryPoints').value | Should Be 5
        ($patch | Where-Object path -eq '/fields/Microsoft.VSTS.Common.AcceptanceCriteria').value | Should Match 'first'
    }

    It 'round trips map target identity and items' {
        $folder = Join-Path $automation 'tests\.map-test'
        try {
            $map = [pscustomobject]@{ organization='https://dev.azure.com/example'; project='P'; projectId='p-id'; scenario='NorthwindOrderOps'; runId='r-id'; items=@{ 'EPIC-001'=42 } }
            Save-WorkItemMap -Path (Join-Path $folder 'map.json') -Map $map
            $result = Get-WorkItemMap -Path (Join-Path $folder 'map.json')
            $result.organization | Should Be $map.organization
            $result.projectId | Should Be 'p-id'
            $result.runId | Should Be 'r-id'
            $result.items.'EPIC-001' | Should Be 42
        } finally { Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue }
    }

    It 'validates both committed 300-item datasets' {
        foreach ($datasetName in @('ado-backlog-northwind.json','ado-backlog-eshop.json')) {
            $items = @(Get-Content (Join-Path $automation "data\$datasetName") -Raw | ConvertFrom-Json)
            $items.Count | Should Be 300
            @($items | Where-Object { -not $_.id -or -not $_.type -or -not $_.title -or -not $_.labels }).Count | Should Be 0
        }
    }

    It 'filters exact seed tags and rejects prefix or foreign scenario matches' {
        $rows = @(
            [pscustomobject]@{ id=1; fields=[pscustomobject]@{ 'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:EPIC-001'; 'System.Title'='one' } }
            [pscustomobject]@{ id=2; fields=[pscustomobject]@{ 'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:EPIC-001-extra'; 'System.Title'='wrong' } }
            [pscustomobject]@{ id=3; fields=[pscustomobject]@{ 'System.Tags'='az400-demo; az400-seed:ContosoEShop:EPIC-001'; 'System.Title'='wrong' } }
        )
        $found = Find-AzDoSeedItem -Items $rows -Scenario NorthwindOrderOps -SeedId EPIC-001
        $found.id | Should Be 1
    }

    It 'orders all item types in parent-first waves' {
        $items = @(Get-Content (Join-Path $automation 'data\ado-backlog-northwind.json') -Raw | ConvertFrom-Json)
        $waves = @(Get-AzDoSeedWaves -Items $items)
        $waves.Count | Should Be 4
        ($waves[0].Items | Where-Object type -ne Epic | Measure-Object).Count | Should Be 0
        ($waves[1].Items | Where-Object type -ne Feature | Measure-Object).Count | Should Be 0
        ($waves[2].Items | Where-Object type -ne Story | Measure-Object).Count | Should Be 0
        ($waves[3].Items | Where-Object type -NotIn @('Task','Bug') | Measure-Object).Count | Should Be 0
    }

    It 'creates a WIQL query explicitly restricted to the selected project and demo tag' {
        $query = New-AzDoSeedWiql -Project "O'Brien"
        $query | Should Match "System.TeamProject.*O''Brien"
        $query | Should Match "System.Tags.*CONTAINS 'az400-demo'"
    }
}

Describe 'Existing team area safety' {
    It 'preserves additional area mappings on a managed-project rerun' {
        $folder = Join-Path $automation 'tests\.fake-area'
        [void](New-Item -ItemType Directory -Force $folder)
        $oldAz = $env:AZ400_AZ_PATH
        $oldLog = $env:AZ400_FAKE_LOG
        $oldMode = $env:AZ400_FAKE_MODE
        $oldState = $env:AZ400_FAKE_STATE
        try {
            $exe = Join-Path $folder 'az.exe'
            $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
            & $compiler /nologo /target:exe "/out:$exe" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'FakeAz.cs')
            if ($LASTEXITCODE -ne 0) { throw 'Fake CLI compilation failed.' }
            $env:AZ400_AZ_PATH = $exe
            $env:AZ400_FAKE_LOG = Join-Path $folder 'calls.jsonl'
            $env:AZ400_FAKE_STATE = Join-Path $folder 'state.json'
            $env:AZ400_FAKE_MODE = 'simulation'
            $setup = Join-Path $automation '01-Setup-ProjectAndBoards.ps1'
            & $setup -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps -CreateProject -OutputDir $folder | Out-Null
            $data = Get-Content $env:AZ400_FAKE_STATE -Raw | ConvertFrom-Json
            @($data.queries).Count | Should Be 5
            ($data.queries | Where-Object name -eq 'Technical Debt Backlog').wiql | Should Match "'dependency'"
            $sprint5 = $data.iterations | Where-Object name -eq 'Sprint 5'
            ([datetime]$sprint5.attributes.startDate).Date | Should Be ([datetime]::Today)
            (([datetime]$sprint5.attributes.finishDate) - ([datetime]$sprint5.attributes.startDate)).Days | Should Be 13
            @($data.teamIterations.'team-1').Count | Should Be 6
            @($data.teamAreas.'team-1'.values | Where-Object value -eq 'P\Platform').Count | Should Be 1
            $data.teamAreas.'team-1'.values += [pscustomobject]@{ value='P\External'; includeChildren=$true }
            [IO.File]::WriteAllText($env:AZ400_FAKE_STATE, (ConvertTo-Json -InputObject $data -Depth 100), [Text.UTF8Encoding]::new($false))
            & $setup -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps -OutputDir $folder | Out-Null
            $after = Get-Content $env:AZ400_FAKE_STATE -Raw | ConvertFrom-Json
            @($after.teamAreas.'team-1'.values | Where-Object value -eq 'P\External').Count | Should Be 1
        } finally {
            $env:AZ400_AZ_PATH = $oldAz; $env:AZ400_FAKE_LOG = $oldLog
            $env:AZ400_FAKE_MODE = $oldMode; $env:AZ400_FAKE_STATE = $oldState
            Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Describe 'Transient CLI failures' {
    It 'handles retries, project pagination, and cmd shims safely' {
        $folder = Join-Path $automation 'tests\.fake-retry'
        [void](New-Item -ItemType Directory -Force $folder)
        $oldAz = $env:AZ400_AZ_PATH; $oldLog = $env:AZ400_FAKE_LOG
        $oldRetry = $env:AZ400_FAKE_RETRY_PATH; $oldPages = $env:AZ400_FAKE_PAGES; $oldCode = $env:AZ400_FAKE_RETRY_CODE
        try {
            $exe = Join-Path $folder 'az.exe'
            $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
            & $compiler /nologo /target:exe "/out:$exe" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'FakeAz.cs')
            if ($LASTEXITCODE -ne 0) { throw 'Fake CLI compilation failed.' }
            $env:AZ400_AZ_PATH = $exe; $env:AZ400_FAKE_LOG = Join-Path $folder 'calls.jsonl'
            $env:AZ400_FAKE_RETRY_PATH = Join-Path $folder 'attempt.txt'
            $result = Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -Arguments @('boards','query')
            (ConvertFrom-AzJson $result).ok | Should Be $true
            [int](Get-Content $env:AZ400_FAKE_RETRY_PATH) | Should Be 3
            Remove-Item $env:AZ400_FAKE_RETRY_PATH
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoRetry -Arguments @('boards','query') } | Should Throw '429'
            [int](Get-Content $env:AZ400_FAKE_RETRY_PATH) | Should Be 1
            Remove-Item $env:AZ400_FAKE_RETRY_PATH
            $env:AZ400_FAKE_RETRY_CODE = '503'
            [void](Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -Arguments @('boards','query'))
            [int](Get-Content $env:AZ400_FAKE_RETRY_PATH) | Should Be 3
            $env:AZ400_FAKE_RETRY_PATH = $null
            $env:AZ400_FAKE_PAGES = '1'
            (Get-AzDoProject -Organization 'https://dev.azure.com/example' -Project P).id | Should Be 'project-id'
            $env:AZ400_FAKE_PAGES = $null
            $shim = Join-Path $folder 'az.cmd'
            [IO.File]::WriteAllLines($shim, @('@echo off','"%~dp0az.exe" %*'))
            $env:AZ400_AZ_PATH = $shim
            [void](Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project 'A Project' -Arguments @('boards','query','--title','two words','--path','C:\path with spaces\'))
            $lastCall = @(Get-Content $env:AZ400_FAKE_LOG | Select-Object -Last 1 | ConvertFrom-Json)
            $lastCall[-1] | Should Be 'A Project'
            ($lastCall -contains 'two words') | Should Be $true
            ($lastCall -contains 'C:\path with spaces\') | Should Be $true
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -Arguments @('boards','query','--title','x & y') } | Should Throw 'Unsafe argument'
        } finally {
            $env:AZ400_AZ_PATH = $oldAz; $env:AZ400_FAKE_LOG = $oldLog
            $env:AZ400_FAKE_RETRY_PATH = $oldRetry; $env:AZ400_FAKE_PAGES = $oldPages; $env:AZ400_FAKE_RETRY_CODE = $oldCode
            Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}
