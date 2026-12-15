#Requires -Version 7.0

$automation = Split-Path -Parent $PSScriptRoot

function New-DeliveryState {
    $definitions = @()
    $index = 0
    foreach ($yaml in @(Get-ChildItem (Join-Path (Split-Path -Parent $automation) 'APP\azure-pipelines\*.yml') -File | Sort-Object Name)) {
        $index++
        $definitions += [pscustomobject]@{
            id=$index + 100; name=$yaml.BaseName; path='\CI'; repository=@{ id='repo-id'; defaultBranch='refs/heads/main' }
            process=@{ yamlFilename="azure-pipelines/$($yaml.Name)" }
        }
    }
    foreach ($definition in $definitions) {
        $definition.path = if ($definition.name -match '^(03|04|05)') { '\CD-Strategies' }
            elseif ($definition.name -match '^(01|02|09)') { '\CI' } else { '\IaC-Security-Packages' }
    }
    $history = @(
        @{ Branch='history/catalog-navigation'; Key='STORY-001'; Title='Document catalog navigation'; Strategy='squash' },
        @{ Branch='history/order-review'; Key='STORY-002'; Title='Document order review'; Strategy='noFastForward' },
        @{ Branch='history/iteration-board'; Key='STORY-003'; Title='Document sprint board checks'; Strategy='squash' },
        @{ Branch='history/release-checklist'; Key='STORY-004'; Title='Document release checks'; Strategy='noFastForward' },
        @{ Branch='history/support-handoff'; Key='STORY-005'; Title='Document support handoff'; Strategy='squash' }
    )
    $prs = @()
    for ($index = 0; $index -lt $history.Count; $index++) {
        $prs += [pscustomobject]@{
            pullRequestId=$index + 1; title=$history[$index].Title; status='completed'
            sourceRefName="refs/heads/$($history[$index].Branch)"; targetRefName='refs/heads/main'
            repository=@{ id='repo-id'; project=@{ id='11111111-2222-3333-4444-555555555555' } }
            isDraft=$false
        }
    }
    $workItems = @(
        [pscustomobject]@{ id=21; fields=@{
            'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:HERO-FEATURE'; 'System.Title'='Hero feature'
            'System.WorkItemType'='User Story'; 'System.State'='Active'; 'System.IterationPath'='P\Sprint 5'
            'Microsoft.VSTS.Scheduling.RemainingWork'=$null }; relations=@() },
        [pscustomobject]@{ id=22; fields=@{
            'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:HERO-HOTFIX'; 'System.Title'='Hero hotfix'
            'System.WorkItemType'='Bug'; 'System.State'='Active'; 'System.IterationPath'='P\Sprint 5'
            'Microsoft.VSTS.Scheduling.RemainingWork'=$null }; relations=@() },
        [pscustomobject]@{ id=23; fields=@{
            'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:HERO-TECHDEBT'; 'System.Title'='Hero debt'
            'System.WorkItemType'='User Story'; 'System.State'='New'; 'System.IterationPath'='P\Sprint 5'
            'Microsoft.VSTS.Scheduling.RemainingWork'=$null }; relations=@() },
        [pscustomobject]@{ id=24; fields=@{
            'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:HERO-QUALITY'; 'System.Title'='Hero quality'
            'System.WorkItemType'='User Story'; 'System.State'='New'; 'System.IterationPath'='P\Sprint 5'
            'Microsoft.VSTS.Scheduling.RemainingWork'=$null }; relations=@() },
        [pscustomobject]@{ id=31; fields=@{
            'System.Tags'='az400-demo; az400-seed:NorthwindOrderOps:TASK-001'; 'System.Title'='Active task'
            'System.WorkItemType'='Task'; 'System.State'='Active'; 'System.IterationPath'='P\Sprint 5'
            'Microsoft.VSTS.Scheduling.RemainingWork'=8 }; relations=@() }
    )
    foreach ($item in $workItems) { $item.fields.'System.TeamProject' = 'P' }
    [ordered]@{
        project=[pscustomobject]@{ id='11111111-2222-3333-4444-555555555555'; name='P'; state='wellFormed'
            description='[AZ400-DEMO-MANAGED] scenario=NorthwindOrderOps runId=test-run' }
        repo=[pscustomobject]@{ id='repo-id'; name='NorthwindOrderOps'
            project=@{ id='11111111-2222-3333-4444-555555555555' }; defaultBranch='refs/heads/main' }
        prs=$prs
        refs=@(
            @{ name='refs/heads/main' },@{ name='refs/heads/feature/preseeded-q4-banner' },
            @{ name='refs/heads/demo/vulnerable-dep-pr' })
        pool=$null; pools=@(); queue=$null; authorization=@{ allPipelines=@{ authorized=$false } }
        folders=@(); groups=@(); environments=@(); checks=@(); feed=$null; definitions=$definitions
        policies=@(); workItems=$workItems; queuedPr=$null; deletedProject=$null; deletedItems=@()
        agents=@(
            @{ id=1; name='linux'; enabled=$true; status='online'
                systemCapabilities=@{ 'Agent.OS'='Linux' }; userCapabilities=@{ AZ400_SANDBOX='true'; OS_CARRIER='WSLC' } },
            @{ id=2; name='windows'; enabled=$true; status='online'
                systemCapabilities=@{ 'Agent.OS'='Windows_NT' }; userCapabilities=@{ AZ400_SANDBOX='true'; OS_CARRIER='WindowsSandbox' } })
    }
}

function Save-DeliveryState {
    param([object]$State)
    $State | ConvertTo-Json -Depth 60 | Set-Content -LiteralPath $env:AZ400_DELIVERY_TEST_STATE
}

function Read-DeliveryState {
    Get-Content -LiteralPath $env:AZ400_DELIVERY_TEST_STATE -Raw | ConvertFrom-Json
}

function Read-DeliveryEvents {
    @(Get-Content -LiteralPath $env:AZ400_DELIVERY_TEST_LOG -ErrorAction SilentlyContinue |
        Where-Object { $_ } | ForEach-Object { ConvertFrom-Json $_ -NoEnumerate })
}

Describe 'ADO delivery contracts with PowerShell doubles' {
    BeforeAll {
        $script:deliveryRoot = Join-Path $PSScriptRoot ('.delivery-' + [guid]::NewGuid().ToString('N'))
        [void](New-Item -ItemType Directory -Force -Path (Join-Path $script:deliveryRoot 'ADO\lib'),(Join-Path $script:deliveryRoot 'ADO\agent'),(Join-Path $script:deliveryRoot 'APP'),
            (Join-Path $script:deliveryRoot 'repo\ADO\lib'),(Join-Path $script:deliveryRoot 'repo\APP\scripts'))
        foreach ($name in @('04-Setup-PipelinesAndEnvs.ps1','05-Verify-AzDoDemo.ps1','Reset-Az400Demo.ps1')) {
            Copy-Item (Join-Path $automation $name) (Join-Path $script:deliveryRoot 'ADO')
        }
        Copy-Item (Join-Path $automation '..\APP\azure-pipelines') (Join-Path $script:deliveryRoot 'APP') -Recurse
        Copy-Item (Join-Path $automation '03-Setup-ReposAndPRs.ps1') (Join-Path $script:deliveryRoot 'repo\ADO')
        Copy-Item (Join-Path $automation 'lib\AzDoCli.ps1') (Join-Path $script:deliveryRoot 'repo\ADO\lib')
        Copy-Item (Join-Path $automation '..\APP\azure-pipelines') (Join-Path $script:deliveryRoot 'repo\APP') -Recurse
        [IO.File]::WriteAllText((Join-Path $script:deliveryRoot 'repo\APP\scripts\Export-ClassDemoRepo.ps1'), @'
param([Parameter(Mandatory)][string]$Destination)
[void](New-Item -ItemType Directory -Force -Path (Join-Path $Destination 'azure-pipelines'))
Copy-Item (Join-Path (Split-Path -Parent $PSScriptRoot) 'azure-pipelines\*.yml') `
    (Join-Path $Destination 'azure-pipelines') -Force
[IO.File]::WriteAllText((Join-Path $Destination 'Northwind.OrderOps.sln'), 'fixture', [Text.UTF8Encoding]::new($false))
'@)
        [IO.File]::WriteAllText((Join-Path $script:deliveryRoot 'ADO\agent\Stop-SelfHostedAgent.ps1'), @'
param($Carrier,$ContainerId,$ContainerName,$ResourceGroup)
[pscustomobject]@{ kind='stop'; carrier=$Carrier; containerId=$ContainerId; containerName=$ContainerName } |
    ConvertTo-Json -Compress | Add-Content $env:AZ400_DELIVERY_TEST_LOG
'@)
        [IO.File]::WriteAllText((Join-Path $script:deliveryRoot 'ADO\lib\AzDoCli.ps1'), @'
function Read-TestState { Get-Content $env:AZ400_DELIVERY_TEST_STATE -Raw | ConvertFrom-Json }
function Save-TestState { param($State) $State | ConvertTo-Json -Depth 60 | Set-Content $env:AZ400_DELIVERY_TEST_STATE }
function Add-TestEvent {
    param($Area,$Resource,$Method,$OrgLevel,$Route,$Query,$Body,$Arguments,$ApiVersion,$Kind='rest')
    [pscustomobject]@{ kind=$Kind; area=$Area; resource=$Resource; method=$Method; orgLevel=[bool]$OrgLevel
        route=$Route; query=$Query; body=$Body; arguments=$Arguments; apiVersion=$ApiVersion } |
        ConvertTo-Json -Depth 60 -Compress | Add-Content $env:AZ400_DELIVERY_TEST_LOG
}
function Assert-AzDoTarget {}
function ConvertFrom-AzJson { param([string]$Json) $Json | ConvertFrom-Json -Depth 100 }
function Escape-WiqlLiteral { param([string]$Value) $Value.Replace("'", "''") }
function New-AzDoSeedWiql { param([string]$Project) "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = '$Project' AND [System.Tags] CONTAINS 'az400-demo'" }
function Get-AzDoDeliverySpec {
    param([string]$Scenario,[string]$AgentPoolName='AZ400-SelfHosted-Sandbox')
    @{
        Repo=$Scenario; Track=if($Scenario -eq 'NorthwindOrderOps'){'APP'}else{'ESHOP'}
        Pool=$AgentPoolName; Feed='AZ400-Classroom'; Green='feature/preseeded-q4-banner'; Red='demo/vulnerable-dep-pr'
        History=@(
            @{ Branch='history/catalog-navigation'; Key='STORY-001'; Title='Document catalog navigation'; Strategy='squash' },
            @{ Branch='history/order-review'; Key='STORY-002'; Title='Document order review'; Strategy='noFastForward' },
            @{ Branch='history/iteration-board'; Key='STORY-003'; Title='Document sprint board checks'; Strategy='squash' },
            @{ Branch='history/release-checklist'; Key='STORY-004'; Title='Document release checks'; Strategy='noFastForward' },
            @{ Branch='history/support-handoff'; Key='STORY-005'; Title='Document support handoff'; Strategy='squash' })
    }
}
function Assert-AzDoDeliveryMap {
    param($Organization,$Project,$Scenario,$Map)
    if (-not $Map -or $Map.project -cne $Project -or $Map.scenario -cne $Scenario -or -not $Map.projectId) { throw 'map mismatch' }
}
function Get-AzDoProject { (Read-TestState).project }
function Assert-AzDoProjectAuthorization {
    param($ProjectInfo,$Scenario,[switch]$AllowExistingProject)
    if ($ProjectInfo.description -eq "[AZ400-DEMO-MANAGED] scenario=$Scenario runId=test-run") { return 'test-run' }
    if (-not $AllowExistingProject) { throw "Existing project is not managed for $Scenario; managed marker required." }
    'override-run'
}
function Select-AzDoExact {
    param([object[]]$Items,[string]$Label)
    if (@($Items).Count -gt 1) { throw "Ambiguous $Label" }
    @($Items)[0]
}
function Get-AzDoRepo { param($Target,$Name) (Read-TestState).repo }
function Get-AzDoRepoPullRequests { param($Target,$RepoId) @((Read-TestState).prs) }
function Find-AzDoDemoPullRequest {
    param([object[]]$PullRequests,[string]$Branch)
    $PullRequests | Where-Object { $_.sourceRefName -ceq "refs/heads/$Branch" -and $_.targetRefName -ceq 'refs/heads/main' } | Select-Object -First 1
}
function Get-AzDoMainPolicies { param($Target,$RepoId) @((Read-TestState).policies) }
function Get-AzDoSeedWorkItems { param($Target,$Scenario) @((Read-TestState).workItems) }
function Find-AzDoSeedItem {
    param([object[]]$Items,[string]$Scenario,[string]$SeedId)
    $tag = "az400-seed:${Scenario}:$SeedId"
    @($Items | Where-Object { @($_.fields.'System.Tags' -split ';' | ForEach-Object { $_.Trim() }) -ccontains $tag })[0]
}
function Get-AzDoPullRequestEvaluations {
    param($Target,[int]$PrId)
    (Invoke-AzDoRest @Target -Area policy -Resource evaluations -Query @("artifactId=pr:$PrId")).value
}
function New-AzDoDemoPullRequest {
    param($Target,$RepoId,$Branch,$Title,[switch]$Draft)
    Invoke-AzDoRest @Target -Area git -Resource pullrequests -Method POST -NoRetry -Route @("repositoryId=$RepoId") `
        -Body @{ sourceRefName="refs/heads/$Branch"; targetRefName='refs/heads/main'; title=$Title; isDraft=[bool]$Draft }
}
function Add-AzDoDemoPullRequestLink {
    param($Target,$RepoId,[int]$PrId,[int]$WorkItemId,$Scenario,$Seed)
    $state = Read-TestState
    $state.links = @($state.links) + [pscustomobject]@{ pr=$PrId; item=$WorkItemId }
    Save-TestState $state
}
function Invoke-AzDo {
    param($Organization,$Project,[string[]]$Arguments,[switch]$NoProject,[switch]$DryRun,[switch]$NoRetry)
    Add-TestEvent -Kind cli -Arguments $Arguments
    $state = Read-TestState
    if ($Arguments -contains 'queue') {
        $state.queuedPr = [int]$Arguments[[array]::IndexOf($Arguments,'--id')+1]
        Save-TestState $state
        return '{"queued":true}'
    }
    return '{"ok":true}'
}
function Invoke-AzDoRest {
    param($Organization,$Project,[string]$ProjectId,$Area,$Resource,$Method='GET',$Route=@(),$Query=@(),$ApiVersion='7.1',
        $Body,$MediaType,$OutputDir,$AuthHeader,[switch]$DryRun,[switch]$NoRetry,[switch]$OrgLevel)
    Add-TestEvent -Area $Area -Resource $Resource -Method $Method -OrgLevel $OrgLevel -Route $Route -Query $Query -Body $Body -ApiVersion $ApiVersion
    $state = Read-TestState
    switch ("$Area/$Resource") {
        'git/repositories' { return @{ value=@($state.repo) } }
        'git/pullrequests' {
            if ($Method -eq 'POST') {
                $pr = [pscustomobject]@{ pullRequestId=10+@($state.prs).Count; title=$Body.title; status='active'
                    sourceRefName=$Body.sourceRefName; targetRefName=$Body.targetRefName; isDraft=$Body.isDraft
                    repository=@{ id='repo-id'; project=@{ id=$state.project.id } } }
                $state.prs = @($state.prs)+$pr; Save-TestState $state; return $pr
            }
            return @{ value=@($state.prs) }
        }
        'git/refs' { return @{ value=$state.refs } }
        'distributedtask/pools' {
            if ($Method -eq 'POST') {
                $state.pool = [pscustomobject]@{ id=51; name=$Body.name; poolType='automation'; autoProvision=[bool]$Body.autoProvision; isHosted=$false }
                $state.pools = @($state.pool); Save-TestState $state; return $state.pool
            }
            return @{ value=@($state.pools) }
        }
        'distributedtask/queues' {
            if ($Method -eq 'POST') {
                $state.queue = [pscustomobject]@{ id=61; name=$Body.name; pool=@{ id=$Body.pool.id; name=$Body.name } }
                Save-TestState $state; return $state.queue
            }
            return @{ value=@($state.queue) }
        }
        'pipelinePermissions/pipelinePermissions' {
            if ($Method -eq 'PATCH') { $state.authorization.allPipelines.authorized=$true; Save-TestState $state }
            return $state.authorization
        }
        'build/folders' {
            if ($Method -eq 'PUT') {
                $state.folders = @($state.folders)+[pscustomobject]@{ path=$Body.path }; Save-TestState $state
                return $state.folders[-1]
            }
            return @{ value=@($state.folders) }
        }
        'distributedtask/variablegroups' {
            if ($Method -eq 'POST') { $state.groups=@($state.groups)+[pscustomobject]@{ id=70+@($state.groups).Count; name=$Body.name }; Save-TestState $state }
            return @{ value=@($state.groups) }
        }
        'distributedtask/environments' {
            if ($Method -eq 'POST') {
                $state.environments=@($state.environments)+[pscustomobject]@{ id=80+@($state.environments).Count; name=$Body.name }
                Save-TestState $state; return $state.environments[-1]
            }
            return @{ value=@($state.environments) }
        }
        'PipelinesChecks/configurations' {
            if ($Method -in @('POST','PATCH')) {
                $id = if ($Route) { [int]($Route[0] -replace '^id=','') } else { 90+@($state.checks).Count }
                $check=[pscustomobject]@{ id=$id; type=$Body.type; resource=$Body.resource; settings=$Body.settings }
                $state.checks=@(@($state.checks) | Where-Object { $_.id -ne $id })+$check; Save-TestState $state; return $check
            }
            return @{ value=@($state.checks) }
        }
        'Packaging/feeds' {
            if ($Method -eq 'POST') { $state.feed=[pscustomobject]@{ id='feed-id'; name=$Body.name; project=@{ id=$state.project.id } }; Save-TestState $state; return $state.feed }
            return @{ value=@($state.feed) }
        }
        'packaging/feeds' {
            if ($Method -eq 'POST') { $state.feed=[pscustomobject]@{ id='feed-id'; name=$Body.name; project=@{ id=$state.project.id } }; Save-TestState $state; return $state.feed }
            return @{ value=@($state.feed) }
        }
        'build/definitions' { return @{ value=@($state.definitions) } }
        'IMS/Identities' { return @{ value=@([pscustomobject]@{ id='33333333-3333-3333-3333-333333333333'; isContainer=$true; providerDisplayName="[$($state.project.name)]\Project Administrators" }) } }
        'policy/configurations' {
            if ($Method -in @('POST','PUT')) {
                $id=200+@($state.policies).Count
                $policy=[pscustomobject]@{ id=$id; type=$Body.type; settings=$Body.settings; isEnabled=$true; isBlocking=$true }
                $state.policies=@($state.policies)+$policy; Save-TestState $state; return $policy
            }
            return @{ value=@($state.policies) }
        }
        'policy/evaluations' {
            $prId=[int](($Query[0] -split '/')[-1])
            $scanId=($state.definitions | Where-Object { $_.name -eq '07-sec-devsecops' }).id
            $scanPolicy=$state.policies | Where-Object { $_.settings.buildDefinitionId -eq $scanId }
            $status=if ($state.queuedPr -and $prId -eq $state.queuedPr) { 'rejected' } else { if ($prId -gt 10) { 'queued' } else { 'approved' } }
            $artifact = "vstfs:///CodeReview/CodeReviewId/$($state.project.id)%2f$prId"
            return @{ value=@([pscustomobject]@{ evaluationId='11111111-1111-1111-1111-111111111111'; artifactId=$artifact
                status=$status; context=@{ buildId=0 }; configuration=@{ id=$scanPolicy.id; settings=@{ buildDefinitionId=$scanId; displayName='Scan 07' } } }) }
        }
        'distributedtask/agents' { return @{ value=@($state.agents) } }
        'wit/wiql' {
            return @{ workItems=@($state.workItems | ForEach-Object { [pscustomobject]@{ id=$_.id } }) }
        }
        'wit/classificationnodes' {
            $names = if ($Route -contains 'structureGroup=areas') { @('Platform','Storefront','OrderOps','ReleaseEng','Security') }
                else { @('Sprint 1','Sprint 2','Sprint 3','Sprint 4','Sprint 5','Sprint 6') }
            return @{ children=@($names | ForEach-Object { [pscustomobject]@{ name=$_ } }) }
        }
        'wit/workitems' {
            $idPart=($Route | Where-Object { $_ -like 'id=*'} | Select-Object -First 1)
            if ($idPart) {
                $id=[int]($idPart -replace '^id=','')
                if ($Method -eq 'DELETE') {
                    $state.deletedItems=@($state.deletedItems)+$id
                    Save-TestState $state
                    return
                }
                return @($state.workItems | Where-Object { $_.id -eq $id })[0]
            }
            return @{ value=@($state.workItems) }
        }
        'core/projects' {
            if ($Method -eq 'DELETE') { $state.deletedProject=[string]$state.project.id; Save-TestState $state }
            return
        }
        default { throw "Unsupported fake REST route $Area/$Resource $Method" }
    }
}
'@, [Text.UTF8Encoding]::new($false))

        $script:oldState = $env:AZ400_DELIVERY_TEST_STATE
        $script:oldLog = $env:AZ400_DELIVERY_TEST_LOG
        $env:AZ400_DELIVERY_TEST_STATE = Join-Path $script:deliveryRoot 'state.json'
        $env:AZ400_DELIVERY_TEST_LOG = Join-Path $script:deliveryRoot 'events.jsonl'
        $script:map = [pscustomobject]@{
            organization='https://dev.azure.com/example'; project='P'
            projectId='11111111-2222-3333-4444-555555555555'; scenario='NorthwindOrderOps'; runId='test-run'
            items=[pscustomobject]@{ 'STORY-001'=11; 'STORY-002'=12; 'STORY-003'=13; 'STORY-004'=14; 'STORY-005'=15
                'HERO-FEATURE'=21; 'HERO-HOTFIX'=22; 'HERO-TECHDEBT'=23; 'HERO-QUALITY'=24 }
        }
    }

    AfterAll {
        $env:AZ400_DELIVERY_TEST_STATE = $script:oldState
        $env:AZ400_DELIVERY_TEST_LOG = $script:oldLog
        Remove-Item $script:deliveryRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    BeforeEach {
        Save-DeliveryState (New-DeliveryState)
        Remove-Item $env:AZ400_DELIVERY_TEST_LOG -Force -ErrorAction SilentlyContinue
    }

    It 'removes repository setup ceremony and rewrites every exported agent-pool default' {
        $oldTemp = $env:TEMP; $oldTmp = $env:TMP
        $exportTemp = Join-Path $script:deliveryRoot 'exports'
        [void](New-Item -ItemType Directory -Force -Path $exportTemp)
        $env:TEMP = $exportTemp; $env:TMP = $exportTemp
        try {
            $result = & (Join-Path $script:deliveryRoot 'repo\ADO\03-Setup-ReposAndPRs.ps1') `
                -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
                -WorkItemMap $script:map -AgentPoolName E2E-Custom-Pool -SkipGitPush
            $yaml = @(Get-ChildItem (Join-Path $result.exportPath 'azure-pipelines\*.yml') -File)
            $yaml.Count | Should Be 13
            foreach ($file in $yaml) {
                (Get-Content $file.FullName -Raw) | Should Match 'default:\s+E2E-Custom-Pool'
                (Get-Content $file.FullName -Raw) | Should Not Match 'default:\s+AZ400-SelfHosted-Sandbox'
            }
            Test-Path (Join-Path $result.exportPath 'docs\az400-classroom-baseline.txt') | Should Be $false
        } finally {
            $env:TEMP = $oldTemp; $env:TMP = $oldTmp
            Get-ChildItem $exportTemp -Directory -Filter 'az400-delivery-*' -ErrorAction SilentlyContinue |
                Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
        }
        $source = Get-Content (Join-Path $automation '03-Setup-ReposAndPRs.ps1') -Raw
        $source | Should Match '--config-env=http.extraheader=AZ400_GIT_AUTH_HEADER'
        $source | Should Not Match 'core\.hooksPath'
        $source | Should Not Match 'az400-classroom-baseline'
        $source | Should Not Match "op='test'"
    }

    It 'withholds every write until all five historical PRs are completed' {
        $state = Read-DeliveryState
        $state.prs = @($state.prs | Select-Object -Skip 1)
        Save-DeliveryState $state
        { & (Join-Path $script:deliveryRoot 'ADO\04-Setup-PipelinesAndEnvs.ps1') `
            -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -WorkItemMap $script:map -ProductionApproverId 22222222-2222-2222-2222-222222222222 `
            -AgentPoolName E2E-Custom-Pool } | Should Throw 'historical'
        @((Read-DeliveryEvents) | Where-Object { $_.method -in @('POST','PATCH','PUT','DELETE') }).Count | Should Be 0
    }

    It 'creates the org pool and project queue then uses the real Task Check payload' {
        & (Join-Path $script:deliveryRoot 'ADO\04-Setup-PipelinesAndEnvs.ps1') `
            -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -WorkItemMap $script:map -AgentPoolName E2E-Custom-Pool | Out-Null
        $state = Read-DeliveryState
        $state.pool.name | Should Be 'E2E-Custom-Pool'
        $state.pool.autoProvision | Should Be $false
        $state.queue.pool.id | Should Be $state.pool.id
        $state.authorization.allPipelines.authorized | Should Be $true
        $branch = @($state.checks | Where-Object {
            $_.settings.definitionRef.id -eq '86b05a0c-73e6-4f7d-b3cf-e38f3b39a75b'
        }) | Select-Object -First 1
        $branch.type.id | Should Be 'fe1de3ee-a436-41b4-bb20-f6eb4cb879a7'
        $branch.settings.definitionRef.name | Should Be 'evaluatebranchprotection'
        $branch.settings.definitionRef.version | Should Be '0.0.1'
        $branch.settings.inputs.allowedBranches | Should Be 'refs/heads/main'
        $branch.settings.inputs.ensureProtectionOfBranch | Should Be 'true'
        $branch.settings.inputs.allowUnknownStatusBranch | Should Be 'false'
        @((Read-DeliveryEvents) | Where-Object {
            $_.area -eq 'distributedtask' -and $_.resource -eq 'pools' -and $_.method -eq 'POST'
        } | Where-Object { $_.orgLevel -eq $true }).Count | Should Be 1
        @((Read-DeliveryEvents) | Where-Object {
            $_.area -eq 'distributedtask' -and $_.resource -eq 'queues' -and $_.method -eq 'POST'
        } | Where-Object { $_.orgLevel -eq $false }).Count | Should Be 1
        $ims = (Read-DeliveryEvents) | Where-Object { $_.area -eq 'IMS' -and $_.resource -eq 'Identities' }
        @($ims).Count | Should Be 1
        $ims[0].apiVersion | Should Be '7.1-preview'
        @((Read-DeliveryEvents) | Where-Object { $_.apiVersion -eq '7.1-preview.1' }).Count | Should Be 0
    }

    It 'creates live PR one and draft PR two and explicitly queues scan seven' {
        & (Join-Path $script:deliveryRoot 'ADO\04-Setup-PipelinesAndEnvs.ps1') `
            -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -WorkItemMap $script:map -ProductionApproverId 22222222-2222-2222-2222-222222222222 | Out-Null
        $state = Read-DeliveryState
        $green = $state.prs | Where-Object sourceRefName -eq 'refs/heads/feature/preseeded-q4-banner'
        $red = $state.prs | Where-Object sourceRefName -eq 'refs/heads/demo/vulnerable-dep-pr'
        $green.isDraft | Should Be $false
        $red.isDraft | Should Be $true
        $state.queuedPr | Should Be $red.pullRequestId
        $evaluation = (Read-DeliveryEvents) | Where-Object {
            $_.area -eq 'policy' -and $_.resource -eq 'evaluations'
        } | Select-Object -First 1
        $evaluation.apiVersion | Should Be '7.1-preview'
        $queue = (Read-DeliveryEvents) | Where-Object {
            $_.kind -eq 'cli' -and $_.arguments -contains 'queue'
        } | Select-Object -First 1
        $queue.arguments -contains '--project' | Should Be $false
        $queue.arguments -contains "$($red.pullRequestId)" | Should Be $true
    }

    It 'reads back production Branch Control exactly during verification' {
        & (Join-Path $script:deliveryRoot 'ADO\04-Setup-PipelinesAndEnvs.ps1') `
            -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -WorkItemMap $script:map -ProductionApproverId 22222222-2222-2222-2222-222222222222 `
            -AgentPoolName E2E-Custom-Pool | Out-Null
        Remove-Item -LiteralPath $env:AZ400_DELIVERY_TEST_LOG -Force -ErrorAction SilentlyContinue
        $output = & (Join-Path $script:deliveryRoot 'ADO\05-Verify-AzDoDemo.ps1') `
            -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -AgentPoolName E2E-Custom-Pool 6>&1 | Out-String
        $output | Should Match 'Linux sandbox ready: True'
        $output | Should Match 'Scenario work items: 5'
        $output | Should Match 'Sprint 5 Remaining Work: 8 hours'
        $output | Should Match 'allowedBranches=refs/heads/main'
        $output | Should Match 'PR #2.*Scan 07=rejected'
        $evaluationVersions = @((Read-DeliveryEvents) | Where-Object {
            $_.area -eq 'policy' -and $_.resource -eq 'evaluations'
        } | ForEach-Object apiVersion)
        $evaluationVersions.Count | Should Be 2
        @($evaluationVersions | Where-Object { $_ -ne '7.1-preview' }).Count | Should Be 0

        $state = Read-DeliveryState
        $branch = $state.checks | Where-Object { $_.settings.definitionRef.id -eq '86b05a0c-73e6-4f7d-b3cf-e38f3b39a75b' }
        $branch.settings.inputs.allowedBranches = 'refs/heads/release/*'
        Save-DeliveryState $state
        { & (Join-Path $script:deliveryRoot 'ADO\05-Verify-AzDoDemo.ps1') `
            -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -AgentPoolName E2E-Custom-Pool } | Should Throw 'allowedBranches'
    }

    It 'previews reset with no calls and never lets override bypass the managed marker on delete' {
        $reset = Join-Path $script:deliveryRoot 'ADO\Reset-Az400Demo.ps1'
        & $reset -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -DeleteProject -WhatIf
        @((Read-DeliveryEvents)).Count | Should Be 0
        $state = Read-DeliveryState
        $state.project.description = 'ordinary project'
        Save-DeliveryState $state
        { & $reset -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -DeleteProject -AllowExistingProject -Confirm:$false } | Should Throw 'managed'
        (Read-DeliveryState).deletedProject | Should BeNullOrEmpty

        $state = Read-DeliveryState
        $state.project.description = '[AZ400-DEMO-MANAGED] scenario=NorthwindOrderOps runId=test-run'
        Save-DeliveryState $state
        & $reset -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -DeleteProject -Confirm:$false
        (Read-DeliveryState).deletedProject | Should Be '11111111-2222-3333-4444-555555555555'
    }

    It 'cleans only exact scenario seed tags and forwards sandbox container identity' {
        $state = Read-DeliveryState
        $state.workItems += [pscustomobject]@{ id=99; fields=@{
            'System.Tags'='az400-demo; az400-seed:ContosoEShop:HERO-FEATURE'; 'System.TeamProject'='P'
        }; relations=@() }
        Save-DeliveryState $state
        $reset = Join-Path $script:deliveryRoot 'ADO\Reset-Az400Demo.ps1'
        & $reset -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -CleanWorkItems -Confirm:$false
        (Read-DeliveryState).deletedItems -join ',' | Should Be '21,22,23,24,31'
        $wiql = (Read-DeliveryEvents) | Where-Object { $_.area -eq 'wit' -and $_.resource -eq 'wiql' } |
            Select-Object -First 1
        ([string]$wiql.body.query) | Should Match "CONTAINS 'az400-demo'"
        ([string]$wiql.body.query) | Should Not Match 'az400-seed'

        Remove-Item -LiteralPath $env:AZ400_DELIVERY_TEST_LOG -Force -ErrorAction SilentlyContinue
        & $reset -Organization 'https://dev.azure.com/example' -Project P -Scenario NorthwindOrderOps `
            -StopSandboxAgent WSLC -ContainerId container-123 -ContainerName agent-one -Confirm:$false
        $stop = (Read-DeliveryEvents | Select-Object -First 1)
        $stop.kind | Should Be 'stop'
        $stop.carrier | Should Be 'WSLC'
        $stop.containerId | Should Be 'container-123'
        $stop.containerName | Should Be 'agent-one'
    }
}
