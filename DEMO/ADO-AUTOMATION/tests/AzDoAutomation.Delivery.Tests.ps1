#Requires -Version 7.0

$automation = Split-Path -Parent $PSScriptRoot
. (Join-Path $automation 'lib\AzDoCli.ps1')

Describe 'Separate scenario projects' {
    It 'plans Both with one scenario per explicitly named project' {
        $outDir = Join-Path $PSScriptRoot ('.delivery-dry-' + [guid]::NewGuid().ToString('N'))
        $oldAz = $env:AZ400_AZ_PATH
        $env:AZ400_AZ_PATH = Join-Path $PSScriptRoot 'no-real-az.exe'
        try {
            $output = @(& (Join-Path $automation 'Initialize-Az400Demo.ps1') `
                -Organization 'https://dev.azure.com/example' -Project EXAMPLE -Scenario Both `
                -SkipGitPush -SkipPipelines -DryRun -OutputDir $outDir 6>&1 | ForEach-Object { "$_" })
        } finally { $env:AZ400_AZ_PATH = $oldAz }

        ($output -join "`n") | Should Match 'seed 300 NorthwindOrderOps work items into EXAMPLE-OrderOps'
        ($output -join "`n") | Should Match 'seed 300 ContosoEShop work items into EXAMPLE-eShop'
        ($output -join "`n") | Should Not Match 'seed 300 NorthwindOrderOps work items into EXAMPLE-eShop'
        ($output -join "`n") | Should Not Match 'seed 300 ContosoEShop work items into EXAMPLE-OrderOps'
        Test-Path -LiteralPath $outDir | Should Be $false
    }
}

Describe 'PR policy queue explicit targeting' {
        BeforeAll {
            $script:queueFixture = Join-Path $PSScriptRoot ('.delivery-queue-' + [guid]::NewGuid().ToString('N'))
            [void](New-Item -ItemType Directory -Path $script:queueFixture)
            $script:oldQueueAz = $env:AZ400_AZ_PATH
            $script:oldQueueLog = $env:AZ400_DELIVERY_LOG
            $script:oldQueueMode = $env:AZ400_DELIVERY_VERIFY_MODE
            $env:AZ400_AZ_PATH = Join-Path $script:queueFixture 'az.exe'
            $env:AZ400_DELIVERY_LOG = Join-Path $script:queueFixture 'calls.jsonl'
            $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
            & $compiler /nologo /target:exe "/out:$env:AZ400_AZ_PATH" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'FakeDeliveryAz.cs')
            if ($LASTEXITCODE -ne 0) { throw 'Fake delivery CLI compilation failed.' }
        }
        AfterAll {
            $env:AZ400_AZ_PATH = $script:oldQueueAz
            $env:AZ400_DELIVERY_LOG = $script:oldQueueLog
            $env:AZ400_DELIVERY_VERIFY_MODE = $script:oldQueueMode
            Remove-Item -LiteralPath $script:queueFixture -Recurse -Force -ErrorAction SilentlyContinue
        }
        BeforeEach {
            Remove-Item -LiteralPath $env:AZ400_DELIVERY_LOG -Force -ErrorAction SilentlyContinue
            $env:AZ400_DELIVERY_VERIFY_MODE = ''
            $script:queueArgs = @('repos','pr','policy','queue','--id','42','--evaluation-id','11111111-1111-1111-1111-111111111111')
        }

        It 'verifies the PR through a project-targeted list before queuing without project' {
            $result = Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs
            (ConvertFrom-AzJson $result).queued | Should Be $true
            $calls = @(Get-Content -LiteralPath $env:AZ400_DELIVERY_LOG | ForEach-Object { ,(ConvertFrom-Json -InputObject $_ -NoEnumerate) })
            $calls.Count | Should Be 2
            ($calls[0] -join '|') | Should Be 'repos|pr|list|--status|all|--top|100|--skip|0|--output|json|--organization|https://dev.azure.com/example|--detect|false|--project|P'
            ($calls[1] -join '|') | Should Be 'repos|pr|policy|queue|--id|42|--evaluation-id|11111111-1111-1111-1111-111111111111|--organization|https://dev.azure.com/example|--detect|false'
        }

        It 'finds a project PR after the first page before queuing' {
            $env:AZ400_DELIVERY_VERIFY_MODE = 'page'
            $result = Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs
            (ConvertFrom-AzJson $result).queued | Should Be $true
            $calls = @(Get-Content -LiteralPath $env:AZ400_DELIVERY_LOG | ForEach-Object { ,(ConvertFrom-Json -InputObject $_ -NoEnumerate) })
            $calls.Count | Should Be 3
            $calls[1][([array]::IndexOf($calls[1], '--skip') + 1)] | Should Be '100'
        }

        It 'rejects a repeated PR page instead of queuing' {
            $env:AZ400_DELIVERY_VERIFY_MODE = 'repeat'
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs } | Should Throw 'pull request page'
            @(Get-Content -LiteralPath $env:AZ400_DELIVERY_LOG).Count | Should Be 2
        }

        It 'rejects an oversized PR page instead of queuing' {
            $env:AZ400_DELIVERY_VERIFY_MODE = 'oversized'
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs } | Should Throw 'pull request page'
            @(Get-Content -LiteralPath $env:AZ400_DELIVERY_LOG).Count | Should Be 1
        }

        It 'does not queue when the project-targeted response belongs to another project or PR' {
            foreach ($mode in @('foreign','wrong-id')) {
                Remove-Item -LiteralPath $env:AZ400_DELIVERY_LOG -Force -ErrorAction SilentlyContinue
                $env:AZ400_DELIVERY_VERIFY_MODE = $mode
                { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs } | Should Throw 'pull request'
                @(Get-Content -LiteralPath $env:AZ400_DELIVERY_LOG).Count | Should Be 1
            }
        }

        It 'does not retry a queue operation after an ambiguous server failure' {
            $env:AZ400_DELIVERY_VERIFY_MODE = 'queue-503'
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs } | Should Throw '503'
            @(Get-Content -LiteralPath $env:AZ400_DELIVERY_LOG).Count | Should Be 2
        }

        It 'rejects projectless other commands and malformed queue arguments without starting az' {
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments @('repos','pr','update','--id','42') } | Should Throw 'project'
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments ($script:queueArgs + @('--output','json')) } | Should Throw 'queue'
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments @('repos','pr','policy','queue','--id','42','--evaluation-id','bad') } | Should Throw 'queue'
            { Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -Arguments $script:queueArgs } | Should Throw 'NoProject'
            Test-Path -LiteralPath $env:AZ400_DELIVERY_LOG | Should Be $false
        }

        It 'does not start az when queue is planned in dry-run' {
            Invoke-AzDo -Organization 'https://dev.azure.com/example' -Project P -NoProject -Arguments $script:queueArgs -DryRun
            Test-Path -LiteralPath $env:AZ400_DELIVERY_LOG | Should Be $false
        }
}

Describe 'Both project map isolation' {
    It 'writes distinct project maps and sends each seed to its own project' {
        $fixture = Join-Path $PSScriptRoot ('.delivery-both-' + [guid]::NewGuid().ToString('N'))
        $oldLog = $env:AZ400_DELIVERY_TEST_LOG
        try {
            [void](New-Item -ItemType Directory -Force -Path (Join-Path $fixture 'lib'))
            Copy-Item (Join-Path $automation 'Initialize-Az400Demo.ps1') $fixture
            Copy-Item (Join-Path $automation 'lib\AzDoCli.ps1') (Join-Path $fixture 'lib')
            $env:AZ400_DELIVERY_TEST_LOG = Join-Path $fixture 'calls.txt'
            [IO.File]::WriteAllText((Join-Path $fixture '00-Generate-DemoDatasets.ps1'), @'
param($Scenario, [switch]$ValidateOnly)
'@)
            [IO.File]::WriteAllText((Join-Path $fixture '01-Setup-ProjectAndBoards.ps1'), @'
param($Organization, $Project, $Scenario, [switch]$CreateProject, [switch]$AllowExistingProject, $OutputDir, [switch]$DryRun)
Add-Content -LiteralPath $env:AZ400_DELIVERY_TEST_LOG -Value "setup|$Project|$Scenario"
[pscustomobject]@{ id="$Project-id"; runId="$Project-run" }
'@)
            [IO.File]::WriteAllText((Join-Path $fixture '02-Seed-WorkItems.ps1'), @'
param($Organization, $Project, $Scenario, $ManagedScenario, $OutputDir, $ThrottleLimit, [switch]$DryRun, [switch]$AllowExistingProject, [switch]$PassThruOnly, $ProjectId, $RunId)
Add-Content -LiteralPath $env:AZ400_DELIVERY_TEST_LOG -Value "seed|$Project|$Scenario|$ManagedScenario|$ProjectId"
[pscustomobject]@{ items=@{ 'EPIC-001'=42 } }
'@)
            $outDir = Join-Path $fixture 'output'
            & (Join-Path $fixture 'Initialize-Az400Demo.ps1') -Organization 'https://dev.azure.com/example' `
                -Project EXAMPLE -Scenario Both -SkipGitPush -SkipPipelines -OutputDir $outDir

            $calls = @(Get-Content -LiteralPath $env:AZ400_DELIVERY_TEST_LOG)
            ($calls -ccontains 'setup|EXAMPLE-OrderOps|NorthwindOrderOps') | Should Be $true
            ($calls -ccontains 'setup|EXAMPLE-eShop|ContosoEShop') | Should Be $true
            ($calls -ccontains 'seed|EXAMPLE-OrderOps|NorthwindOrderOps|NorthwindOrderOps|EXAMPLE-OrderOps-id') | Should Be $true
            ($calls -ccontains 'seed|EXAMPLE-eShop|ContosoEShop|ContosoEShop|EXAMPLE-eShop-id') | Should Be $true
            $northwind = Get-Content -LiteralPath (Join-Path $outDir 'EXAMPLE-OrderOps\work-item-map.json') -Raw | ConvertFrom-Json
            $eshop = Get-Content -LiteralPath (Join-Path $outDir 'EXAMPLE-eShop\work-item-map.json') -Raw | ConvertFrom-Json
            $northwind.project | Should Be 'EXAMPLE-OrderOps'
            $northwind.scenario | Should Be 'NorthwindOrderOps'
            $eshop.project | Should Be 'EXAMPLE-eShop'
            $eshop.scenario | Should Be 'ContosoEShop'
        } finally {
            $env:AZ400_DELIVERY_TEST_LOG = $oldLog
            Remove-Item -LiteralPath $fixture -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    It 'rejects a project name that would escape its Both output folder' {
        { & (Join-Path $automation 'Initialize-Az400Demo.ps1') `
            -Organization 'https://dev.azure.com/example' -Project '..\outside' -Scenario Both `
            -SkipGitPush -SkipPipelines -DryRun } | Should Throw 'Project'
    }
}
