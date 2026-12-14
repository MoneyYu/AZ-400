#Requires -Version 7.0

$automation = Split-Path -Parent $PSScriptRoot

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
