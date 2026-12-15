#Requires -Version 7.0

$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$generator = Join-Path $sourceRoot 'DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1'
$snapshotDirectory = Join-Path $sourceRoot 'DEMO\ADO-AUTOMATION\data'
$outputFiles = @(
    'DEMO\APP\sample-data\seed-catalog.json'
    'DEMO\APP\sample-data\seed-orders.json'
    'DEMO\ADO-AUTOMATION\data\ado-backlog-northwind.json'
    'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json'
    'DEMO\ESHOP\sample-data\catalog.json'
    'DEMO\ESHOP\sample-data\orders.json'
    'DEMO\ESHOP\sample-data\reviews.json'
)

function Invoke-FixtureGenerator {
    param([string[]]$ScriptArguments = @())

    $output = & pwsh -NoProfile -File $script:fixtureGenerator @ScriptArguments 2>&1 | Out-String
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output }
}

function Get-FixtureHashes {
    $hashes = @{}
    foreach ($relativePath in $outputFiles) {
        $path = Join-Path $script:fixtureRoot $relativePath
        $hashes[$relativePath] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    }
    return $hashes
}

function Read-FixtureArray {
    param([string]$RelativePath)
    return ,@(Get-Content -LiteralPath (Join-Path $script:fixtureRoot $RelativePath) -Raw | ConvertFrom-Json)
}

function Write-FixtureArray {
    param([string]$RelativePath, [object[]]$Items)
    $path = Join-Path $script:fixtureRoot $RelativePath
    $json = ConvertTo-Json -InputObject $Items -Depth 40
    [IO.File]::WriteAllText($path, $json, [Text.UTF8Encoding]::new($false))
}

function Copy-NorthwindAssets {
    param([string]$Root)

    $attachments = Join-Path $Root 'DEMO\APP\sample-data\attachments'
    $images = Join-Path $Root 'DEMO\APP\src\Northwind.OrderOps.Web\wwwroot\img'
    New-Item -ItemType Directory -Path $attachments, $images -Force | Out-Null
    Copy-Item -Path (Join-Path $sourceRoot 'DEMO\APP\sample-data\attachments\*') -Destination $attachments
    Copy-Item -LiteralPath (Join-Path $sourceRoot 'DEMO\APP\src\Northwind.OrderOps.Web\wwwroot\img\catalog-placeholder.svg') -Destination $images
}

function Get-OrderProblems {
    param([object[]]$Catalog, [object[]]$Orders)

    $problems = [Collections.Generic.List[string]]::new()
    $skus = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $ids = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($item in $Catalog) {
        if (-not $skus.Add([string]$item.sku)) { $problems.Add("duplicate SKU $($item.sku)") }
    }
    foreach ($order in $Orders) {
        if (-not $ids.Add([string]$order.id)) { $problems.Add("duplicate order $($order.id)") }
        if (@($order.lineItems).Count -eq 0) { $problems.Add("$($order.id) has no lines") }
        [decimal]$subtotal = 0
        foreach ($line in $order.lineItems) {
            if (-not $skus.Contains([string]$line.sku)) { $problems.Add("$($order.id) has unknown SKU $($line.sku)") }
            if ([decimal]$line.quantity * [decimal]$line.unitPrice -ne [decimal]$line.lineTotal) {
                $problems.Add("$($order.id) has an incorrect line total")
            }
            $subtotal += [decimal]$line.lineTotal
        }
        $tax = [Math]::Round(($subtotal - [decimal]$order.discount) * [decimal]0.0825, 2, [MidpointRounding]::AwayFromZero)
        if ($subtotal -ne [decimal]$order.subtotal -or $tax -ne [decimal]$order.tax -or
            $subtotal - [decimal]$order.discount + $tax -ne [decimal]$order.total) {
            $problems.Add("$($order.id) has incorrect order totals")
        }
    }
    return ($problems -join '; ')
}

function Get-BacklogProblems {
    param([object[]]$Items, [string]$Scenario)

    $problems = [Collections.Generic.List[string]]::new()
    $byId = @{}
    $areas = @('Platform', 'Storefront', 'OrderOps', 'ReleaseEng', 'Security')
    $requiredFields = @('type', 'id', 'title', 'description', 'parentId', 'labels', 'storyPoints',
        'priority', 'state', 'areaPath', 'iterationPath', 'acceptanceCriteria', 'linkedDemoPath')
    $states = @{
        Epic = @('New', 'Active', 'Closed')
        Feature = @('New', 'Active', 'Closed')
        Story = @('New', 'Active', 'Resolved', 'Closed')
        Task = @('New', 'Active', 'Closed')
        Bug = @('New', 'Active', 'Resolved', 'Closed')
    }
    foreach ($item in $Items) {
        foreach ($field in $requiredFields) {
            if ($field -notin $item.PSObject.Properties.Name) { $problems.Add("$($item.id) lacks $field") }
        }
        if ($byId.ContainsKey([string]$item.id)) { $problems.Add("duplicate backlog id $($item.id)") }
        $byId[[string]$item.id] = $item
    }
    foreach ($item in $Items) {
        if ($item.type -notin $states.Keys -or $item.state -notin $states[$item.type]) {
            $problems.Add("$($item.id) has an invalid type/state")
        }
        if ($item.areaPath -notin $areas) { $problems.Add("$($item.id) has an invalid area") }
        if ($item.iterationPath -notmatch '^Sprint [1-6]$') { $problems.Add("$($item.id) has an invalid sprint") }
        if ($item.iterationPath -in @('Sprint 1', 'Sprint 2', 'Sprint 3', 'Sprint 4') -and
            $item.state -notin @('Closed', 'Resolved')) {
            $problems.Add("$($item.id) is not historical")
        }
        if ($item.iterationPath -eq 'Sprint 5' -and $item.state -ne 'Active') {
            $problems.Add("$($item.id) is not active in Sprint 5")
        }
        if ($item.iterationPath -eq 'Sprint 6' -and $item.state -ne 'New') {
            $problems.Add("$($item.id) is not new in Sprint 6")
        }
        if ('az400-demo' -notin $item.labels -or "az400-seed:${Scenario}:$($item.id)" -notin $item.labels -or
            @($item.labels | Where-Object { $_ -match '^M0[1-8]$' }).Count -ne 1 -or @($item.labels).Count -lt 4) {
            $problems.Add("$($item.id) has invalid labels")
        }
        if ([string]::IsNullOrWhiteSpace($item.title) -or [string]::IsNullOrWhiteSpace($item.description) -or
            @($item.acceptanceCriteria).Count -eq 0 -or
            [string]::IsNullOrWhiteSpace($item.linkedDemoPath) -or
            -not (Test-Path -LiteralPath (Join-Path $script:fixtureRoot $item.linkedDemoPath))) {
            $problems.Add("$($item.id) has incomplete content or a broken demo path")
        }
        if ($item.type -eq 'Epic') {
            if ($null -ne $item.parentId -and $item.parentId -ne '') { $problems.Add("$($item.id) has an epic parent") }
            continue
        }
        if (-not $byId.ContainsKey([string]$item.parentId)) {
            $problems.Add("$($item.id) has a missing parent")
            continue
        }
        $parentType = $byId[[string]$item.parentId].type
        $allowedParents = switch ($item.type) {
            'Feature' { @('Epic') }
            'Story' { @('Feature') }
            'Task' { @('Story') }
            'Bug' { @('Feature', 'Story') }
        }
        if ($parentType -notin $allowedParents) { $problems.Add("$($item.id) has the wrong parent type") }
    }
    return ($problems -join '; ')
}

function Initialize-Fixture {
    $script:fixtureRoot = Join-Path $PSScriptRoot ('.dataset-fixture-' + [guid]::NewGuid().ToString('N'))
    $script:fixtureGenerator = Join-Path $script:fixtureRoot 'DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1'
    $script:initialRun = [pscustomobject]@{ ExitCode = 1; Output = 'Generator script is missing.' }
    if (Test-Path -LiteralPath $generator -PathType Leaf) {
        $fixtureData = Join-Path $script:fixtureRoot 'DEMO\ADO-AUTOMATION\data'
        New-Item -ItemType Directory -Path $fixtureData -Force | Out-Null
        Copy-Item -LiteralPath $generator -Destination $script:fixtureGenerator
        Copy-Item -LiteralPath (Join-Path $snapshotDirectory 'canonical-northwind-catalog.json') -Destination $fixtureData
        Copy-Item -LiteralPath (Join-Path $snapshotDirectory 'canonical-northwind-orders.json') -Destination $fixtureData
        Copy-NorthwindAssets $script:fixtureRoot
        $script:initialRun = Invoke-FixtureGenerator
    }
}

function Remove-Fixture {
    if (Test-Path -LiteralPath $script:fixtureRoot) {
        Remove-Item -LiteralPath $script:fixtureRoot -Recurse -Force
    }
}

Describe 'Dataset generator' {
    BeforeAll { Initialize-Fixture }
    AfterAll { Remove-Fixture }

    It 'parses as a PowerShell script' {
        Test-Path -LiteralPath $generator -PathType Leaf | Should Be $true
        if (Test-Path -LiteralPath $generator -PathType Leaf) {
            $parseErrors = $null
            [System.Management.Automation.Language.Parser]::ParseFile(
                (Resolve-Path -LiteralPath $generator).Path, [ref]$null, [ref]$parseErrors
            ) | Out-Null
            @($parseErrors).Count | Should Be 0
        }
    }

    It 'preserves the canonical Northwind prefix and creates 120 parts and 240 orders' {
        $script:initialRun.ExitCode | Should Be 0
        $catalog = Read-FixtureArray 'DEMO\APP\sample-data\seed-catalog.json'
        $orders = Read-FixtureArray 'DEMO\APP\sample-data\seed-orders.json'
        $baselineCatalog = @(Get-Content (Join-Path $snapshotDirectory 'canonical-northwind-catalog.json') -Raw | ConvertFrom-Json)
        $baselineOrders = @(Get-Content (Join-Path $snapshotDirectory 'canonical-northwind-orders.json') -Raw | ConvertFrom-Json)
        $catalog.Count | Should Be 120
        $orders.Count | Should Be 240
        $baselineCatalog.Count | Should Be 12
        $baselineOrders.Count | Should Be 15
        for ($i = 0; $i -lt $baselineCatalog.Count; $i++) {
            (ConvertTo-Json -InputObject $catalog[$i] -Depth 30 -Compress) |
                Should Be (ConvertTo-Json -InputObject $baselineCatalog[$i] -Depth 30 -Compress)
        }
        for ($i = 0; $i -lt $baselineOrders.Count; $i++) {
            (ConvertTo-Json -InputObject $orders[$i] -Depth 30 -Compress) |
                Should Be (ConvertTo-Json -InputObject $baselineOrders[$i] -Depth 30 -Compress)
        }
        for ($i = 0; $i -lt $catalog.Count; $i++) {
            $catalog[$i].id | Should Be ('CAT-{0:D3}' -f ($i + 1))
            if ($i -ge 12) { $catalog[$i].imageFile | Should Be 'catalog-placeholder.svg' }
        }
        (@($catalog.category | Sort-Object -Unique) -join '|') |
            Should Be 'Bearings|Controls|Motion Control|Pumps|Sensors|Valves'
        foreach ($order in $orders | Where-Object { $_.attachmentFile }) {
            Test-Path -LiteralPath (Join-Path $script:fixtureRoot "DEMO\APP\sample-data\attachments\$($order.attachmentFile)") |
                Should Be $true
        }
    }

    It 'creates a complete fictional eShop catalog, orders, and reviews' {
        $script:initialRun.ExitCode | Should Be 0
        $catalog = Read-FixtureArray 'DEMO\ESHOP\sample-data\catalog.json'
        $orders = Read-FixtureArray 'DEMO\ESHOP\sample-data\orders.json'
        $reviews = Read-FixtureArray 'DEMO\ESHOP\sample-data\reviews.json'
        $catalog.Count | Should Be 120
        $orders.Count | Should Be 250
        $reviews.Count | Should Be 300
        @($catalog.brand | Sort-Object -Unique).Count | Should Be 8
        @($catalog.category | Sort-Object -Unique).Count | Should Be 6
        @($catalog.id | Sort-Object -Unique).Count | Should Be 120
        @($catalog.sku | Sort-Object -Unique).Count | Should Be 120
        @($reviews.id | Sort-Object -Unique).Count | Should Be 300
        (@($orders.status | Sort-Object -Unique) -join '|') |
            Should Be 'Cancelled|Delivered|Pending|Processing|Shipped'
        (@($orders.variant | Sort-Object -Unique) -join '|') | Should Be 'VariantA|VariantB'
        $skus = @{}
        foreach ($item in $catalog) {
            $skus[$item.sku] = $true
            $item.imageFile | Should Be 'catalog-placeholder.svg'
            foreach ($field in @('id', 'sku', 'name', 'brand', 'category', 'description', 'unitPrice',
                    'stockOnHand', 'reorderPoint', 'leadTimeDays', 'imageFile')) {
                ($field -in $item.PSObject.Properties.Name) | Should Be $true
            }
        }
        foreach ($order in $orders) {
            $order.contact.email | Should Match '\.example$'
            foreach ($field in @('id', 'orderDate', 'customerName', 'status', 'contact', 'shippingAddress',
                    'lineItems', 'subtotal', 'discount', 'tax', 'total', 'variant', 'experimentRunId')) {
                ($field -in $order.PSObject.Properties.Name) | Should Be $true
            }
        }
        foreach ($review in $reviews) {
            $skus.ContainsKey($review.productSku) | Should Be $true
            ($review.rating -ge 1 -and $review.rating -le 5) | Should Be $true
            foreach ($field in @('id', 'productSku', 'reviewerName', 'rating', 'title', 'body', 'reviewDate',
                    'verifiedPurchase', 'helpfulVotes')) {
                ($field -in $review.PSObject.Properties.Name) | Should Be $true
            }
        }
    }

    It 'resolves every order SKU and verifies line, subtotal, tax, and total arithmetic' {
        $script:initialRun.ExitCode | Should Be 0
        Get-OrderProblems (Read-FixtureArray 'DEMO\APP\sample-data\seed-catalog.json') `
            (Read-FixtureArray 'DEMO\APP\sample-data\seed-orders.json') | Should Be ''
        Get-OrderProblems (Read-FixtureArray 'DEMO\ESHOP\sample-data\catalog.json') `
            (Read-FixtureArray 'DEMO\ESHOP\sample-data\orders.json') | Should Be ''
    }

    It 'creates both 300-item Agile hierarchies with valid sprints and heroes' {
        $script:initialRun.ExitCode | Should Be 0
        foreach ($case in @(
                @{ Scenario = 'NorthwindOrderOps'; Path = 'DEMO\ADO-AUTOMATION\data\ado-backlog-northwind.json' }
                @{ Scenario = 'ContosoEShop'; Path = 'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json' }
            )) {
            $items = Read-FixtureArray $case.Path
            $items.Count | Should Be 300
            @($items | Where-Object { $_.type -eq 'Epic' }).Count | Should Be 5
            @($items | Where-Object { $_.type -eq 'Feature' }).Count | Should Be 15
            @($items | Where-Object { $_.type -eq 'Story' -and 'cross-cutting' -notin $_.labels }).Count | Should Be 60
            @($items | Where-Object { $_.type -eq 'Task' -and 'cross-cutting' -notin $_.labels }).Count | Should Be 160
            @($items | Where-Object { $_.type -eq 'Bug' }).Count | Should Be 45
            @($items | Where-Object { 'cross-cutting' -in $_.labels -and $_.type -in @('Story', 'Task') }).Count |
                Should Be 15
            (@($items.areaPath | Sort-Object -Unique) -join '|') |
                Should Be 'OrderOps|Platform|ReleaseEng|Security|Storefront'
            (@($items.iterationPath | Sort-Object -Unique) -join '|') |
                Should Be 'Sprint 1|Sprint 2|Sprint 3|Sprint 4|Sprint 5|Sprint 6'
            Get-BacklogProblems $items $case.Scenario | Should Be ''
            foreach ($hero in @('HERO-FEATURE', 'HERO-HOTFIX', 'HERO-TECHDEBT', 'HERO-QUALITY')) {
                $match = @($items | Where-Object { $_.id -eq $hero })
                $match.Count | Should Be 1
                $match[0].iterationPath | Should Be 'Sprint 5'
            }
        }
    }

}

Describe 'Dataset generator review regressions' {
    BeforeAll { Initialize-Fixture }
    AfterAll { Remove-Fixture }

    It 'describes distinct reproductions and expected outcomes for sibling bug kinds' {
        foreach ($path in @(
                'DEMO\ADO-AUTOMATION\data\ado-backlog-northwind.json'
                'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json'
            )) {
            $items = Read-FixtureArray $path
            $byId = @{}
            $bugsByFeature = @{}
            foreach ($item in $items) { $byId[$item.id] = $item }
            foreach ($bug in $items | Where-Object { $_.type -eq 'Bug' }) {
                $parent = $byId[$bug.parentId]
                $featureId = if ($parent.type -eq 'Story') { $parent.parentId } else { $parent.id }
                if (-not $bugsByFeature.ContainsKey($featureId)) { $bugsByFeature[$featureId] = @() }
                $bugsByFeature[$featureId] += $bug
                if ($bug.id -eq 'HERO-HOTFIX') {
                    $bug.description | Should Be 'A tax-rounding hotfix must apply 8.25% to the discounted subtotal and round midpoint cents away from zero.'
                    ($bug.acceptanceCriteria -join '|') | Should Be 'A $10.00 taxable amount produces $0.83 tax.|Existing order totals remain unchanged unless recalculation is requested.'
                }
                elseif ($bug.title -like 'Prevent lost updates*') {
                    $bug.description | Should Match 'concurrent|overlapping'
                    ($bug.acceptanceCriteria -join ' ') | Should Match 'stale|lost|overwrite'
                }
                elseif ($bug.title -like 'Handle incomplete records*') {
                    $bug.description | Should Match 'missing|required'
                    ($bug.acceptanceCriteria -join ' ') | Should Match 'reject|validation|partial'
                }
                elseif ($bug.title -like 'Recover*') {
                    $bug.description | Should Match 'retry'
                    ($bug.acceptanceCriteria -join ' ') | Should Match 'once|duplicate'
                }
                else { throw "Unexpected bug kind: $($bug.title)" }
            }
            $bugsByFeature.Count | Should Be 15
            foreach ($bugs in $bugsByFeature.Values) {
                @($bugs).Count | Should Be 3
                @($bugs.description | Sort-Object -Unique).Count | Should Be 3
                @($bugs | ForEach-Object { $_.acceptanceCriteria -join '|' } | Sort-Object -Unique).Count | Should Be 3
            }
        }
    }

    It 'validates without changing file contents or modification times' {
        $script:initialRun.ExitCode | Should Be 0
        $before = Get-FixtureHashes
        $timestamps = @{}
        foreach ($relativePath in $outputFiles) {
            $timestamps[$relativePath] = (Get-Item (Join-Path $script:fixtureRoot $relativePath)).LastWriteTimeUtc.Ticks
        }
        $result = Invoke-FixtureGenerator @('-ValidateOnly')
        $result.ExitCode | Should Be 0
        $after = Get-FixtureHashes
        foreach ($relativePath in $outputFiles) {
            $after[$relativePath] | Should Be $before[$relativePath]
            (Get-Item (Join-Path $script:fixtureRoot $relativePath)).LastWriteTimeUtc.Ticks |
                Should Be $timestamps[$relativePath]
        }
    }

    It 'keeps generated JSON byte-stable across Git checkouts' {
        foreach ($relativePath in $outputFiles) {
            $attribute = & git -C $sourceRoot check-attr eol -- $relativePath
            $LASTEXITCODE | Should Be 0
            $attribute | Should Match ': eol: lf$'
        }
    }

    It 'detects wrong counts, missing SKU and parent references, and incorrect tax' {
        $script:initialRun.ExitCode | Should Be 0
        $catalogPath = 'DEMO\APP\sample-data\seed-catalog.json'
        $orderPath = 'DEMO\APP\sample-data\seed-orders.json'
        $backlogPath = 'DEMO\ADO-AUTOMATION\data\ado-backlog-northwind.json'
        foreach ($kind in @('count', 'sku', 'parent', 'tax')) {
            $path = switch ($kind) {
                'count' { $catalogPath }
                'parent' { $backlogPath }
                default { $orderPath }
            }
            $fullPath = Join-Path $script:fixtureRoot $path
            $originalBytes = [IO.File]::ReadAllBytes($fullPath)
            try {
                $items = Read-FixtureArray $path
                switch ($kind) {
                    'count' { $items = @($items | Select-Object -SkipLast 1) }
                    'sku' { $items[15].lineItems[0].sku = 'MISSING-SKU' }
                    'parent' { ($items | Where-Object { $_.type -eq 'Feature' } | Select-Object -First 1).parentId = 'MISSING-PARENT' }
                    'tax' { $items[15].tax = [decimal]$items[15].tax + [decimal]0.01 }
                }
                Write-FixtureArray $path $items
                $result = Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match $kind
            }
            finally {
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
    }

    It 'rejects generated Northwind IDs in the live order sequence' {
        $path = 'DEMO\APP\sample-data\seed-orders.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            $orders = Read-FixtureArray $path
            $orders[15].id = 'ORD-NW-2026-0201'
            Write-FixtureArray $path $orders
            $result = Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')
            $result.ExitCode | Should Not Be 0
            $result.Output | Should Match 'id|namespace'
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'detects precision-only changes to the canonical Northwind prefix' {
        $path = 'DEMO\APP\sample-data\seed-catalog.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            $catalog = Read-FixtureArray $path
            $catalog[0].unitPrice = 'PRECISION_PROBE'
            Write-FixtureArray $path $catalog
            $json = [IO.File]::ReadAllText($fullPath).Replace('"PRECISION_PROBE"', '248.500000000000000001')
            [IO.File]::WriteAllText($fullPath, $json, [Text.UTF8Encoding]::new($false))
            $result = Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')
            $result.ExitCode | Should Not Be 0
            $result.Output | Should Match 'canonical prefix'
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'rejects a null or non-number order discount before arithmetic' {
        $path = 'DEMO\ESHOP\sample-data\orders.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            foreach ($value in @($null, '0', $false)) {
                $orders = Read-FixtureArray $path
                $orders[0].discount = $value
                Write-FixtureArray $path $orders
                $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match 'discount'
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'rejects fractional, out-of-range, null, and non-number review ratings' {
        $path = 'DEMO\ESHOP\sample-data\reviews.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            foreach ($value in @([decimal]5.4, 6, $null, '5')) {
                $reviews = Read-FixtureArray $path
                $reviews[0].rating = $value
                Write-FixtureArray $path $reviews
                $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match 'rating'
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'rejects invalid numeric tokens and out-of-range integer fields throughout the datasets' {
        $cases = @(
            @{ Path = 'DEMO\ESHOP\sample-data\catalog.json'; Field = 'unitPrice'; Value = $null }
            @{ Path = 'DEMO\ESHOP\sample-data\catalog.json'; Field = 'stockOnHand'; Value = [decimal]5.4 }
            @{ Path = 'DEMO\ESHOP\sample-data\catalog.json'; Field = 'stockOnHand'; Value = [decimal]::Parse('5.0', [Globalization.CultureInfo]::InvariantCulture) }
            @{ Path = 'DEMO\ESHOP\sample-data\catalog.json'; Field = 'reorderPoint'; Value = '5' }
            @{ Path = 'DEMO\ESHOP\sample-data\catalog.json'; Field = 'leadTimeDays'; Value = $null }
            @{ Path = 'DEMO\ESHOP\sample-data\catalog.json'; Field = 'stockOnHand'; Value = [long]2147483648 }
            @{ Path = 'DEMO\ESHOP\sample-data\reviews.json'; Field = 'helpfulVotes'; Value = $true }
            @{ Path = 'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json'; Field = 'priority'; Value = [decimal]2.6 }
            @{ Path = 'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json'; Field = 'priority'; Value = 0 }
            @{ Path = 'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json'; Field = 'storyPoints'; Value = [decimal]2.6; Story = $true }
            @{ Path = 'DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json'; Field = 'storyPoints'; Value = $null; Story = $true }
            @{ Path = 'DEMO\ESHOP\sample-data\orders.json'; Field = 'quantity'; Line = $true; AsString = $true }
            @{ Path = 'DEMO\ESHOP\sample-data\orders.json'; Field = 'unitPrice'; Line = $true; AsString = $true }
            @{ Path = 'DEMO\ESHOP\sample-data\orders.json'; Field = 'lineTotal'; Line = $true; AsString = $true }
            @{ Path = 'DEMO\ESHOP\sample-data\orders.json'; Field = 'subtotal'; AsString = $true }
            @{ Path = 'DEMO\ESHOP\sample-data\orders.json'; Field = 'tax'; AsString = $true }
            @{ Path = 'DEMO\ESHOP\sample-data\orders.json'; Field = 'total'; AsString = $true }
        )
        foreach ($case in $cases) {
            $fullPath = Join-Path $script:fixtureRoot $case.Path
            $originalBytes = [IO.File]::ReadAllBytes($fullPath)
            try {
                $items = Read-FixtureArray $case.Path
                $target = if ($case.Line) { $items[0].lineItems[0] }
                elseif ($case.Story) { $items | Where-Object { $_.type -eq 'Story' } | Select-Object -First 1 }
                else { $items[0] }
                if ($case.AsString) { $target.($case.Field) = [string]$target.($case.Field) }
                else { $target.($case.Field) = $case.Value }
                Write-FixtureArray $case.Path $items
                $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match $case.Field
            }
            finally {
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
    }

    It 'rejects an oversized order quantity even when its arithmetic is otherwise valid' {
        $path = 'DEMO\ESHOP\sample-data\orders.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            $orders = Read-FixtureArray $path
            $order = $orders[0]
            $order.lineItems = @($order.lineItems[0])
            $order.lineItems[0].quantity = [long]2147483648
            $order.lineItems[0].unitPrice = 0
            $order.lineItems[0].lineTotal = 0
            $order.subtotal = 0
            $order.discount = 0
            $order.tax = 0
            $order.total = 0
            Write-FixtureArray $path $orders
            $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
            $result.ExitCode | Should Not Be 0
            $result.Output | Should Match 'quantity'
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'validates optional line discounts when supplied without rejecting nulls' {
        $path = 'DEMO\APP\sample-data\seed-orders.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            foreach ($case in @(
                    @{ Field = 'discountPercent'; Value = '3' }
                    @{ Field = 'discountPercent'; Value = [decimal]100.1 }
                    @{ Field = 'discountAmount'; Value = $false }
                    @{ Field = 'discountAmount'; Value = [decimal]-0.01 }
                    @{ Field = 'DiscountAmount'; Value = $false }
                )) {
                $orders = Read-FixtureArray $path
                $orders[15].lineItems[0] | Add-Member -NotePropertyName $case.Field -NotePropertyValue $case.Value
                Write-FixtureArray $path $orders
                $result = Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match $case.Field
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }

            $orders = Read-FixtureArray $path
            $orders[15].lineItems[0] | Add-Member -NotePropertyName 'discountPercent' -NotePropertyValue $null
            $orders[15].lineItems[0] | Add-Member -NotePropertyName 'discountAmount' -NotePropertyValue $null
            Write-FixtureArray $path $orders
            (Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')).ExitCode | Should Be 0

            $orders[15].lineItems[0].discountPercent = 0
            $orders[15].lineItems[0].discountAmount = 0
            Write-FixtureArray $path $orders
            (Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')).ExitCode | Should Be 0
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'checks monetary arithmetic using exact decimal JSON values' {
        $path = 'DEMO\ESHOP\sample-data\orders.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            $orders = Read-FixtureArray $path
            $order = $orders[0]
            $order.lineItems = @($order.lineItems[0])
            $line = $order.lineItems[0]
            $line.quantity = 1
            $line.unitPrice = [decimal]::Parse('0.100000000000000001', [Globalization.CultureInfo]::InvariantCulture)
            $line.lineTotal = [decimal]::Parse('0.100000000000000002', [Globalization.CultureInfo]::InvariantCulture)
            $order.subtotal = $line.lineTotal
            $order.discount = [decimal]0
            $order.tax = [decimal]0.01
            $order.total = [decimal]::Parse('0.110000000000000002', [Globalization.CultureInfo]::InvariantCulture)
            Write-FixtureArray $path $orders
            $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
            $result.ExitCode | Should Not Be 0
            $result.Output | Should Match 'arithmetic'

            $line.lineTotal = $line.unitPrice
            $order.subtotal = $line.unitPrice
            $order.total = [decimal]::Parse('0.110000000000000001', [Globalization.CultureInfo]::InvariantCulture)
            Write-FixtureArray $path $orders
            (Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')).ExitCode | Should Be 0

            $order.discount = 'EXCESS_PRECISION'
            Write-FixtureArray $path $orders
            $json = [IO.File]::ReadAllText($fullPath).Replace('"EXCESS_PRECISION"', '0.00000000000000000000000000001')
            [IO.File]::WriteAllText($fullPath, $json, [Text.UTF8Encoding]::new($false))
            $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
            $result.ExitCode | Should Not Be 0
            $result.Output | Should Match 'discount'
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

}

Describe 'Dataset generator isolation and assets' {
    BeforeAll { Initialize-Fixture }
    AfterAll { Remove-Fixture }

    It 'rejects an eShop review referencing a missing product' {
        $script:initialRun.ExitCode | Should Be 0
        $path = 'DEMO\ESHOP\sample-data\reviews.json'
        $fullPath = Join-Path $script:fixtureRoot $path
        $originalBytes = [IO.File]::ReadAllBytes($fullPath)
        try {
            $reviews = Read-FixtureArray $path
            $reviews[0].productSku = 'MISSING-ESHOP-SKU'
            Write-FixtureArray $path $reviews
            $result = Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-ValidateOnly')
            $result.ExitCode | Should Not Be 0
            $result.Output | Should Match 'SKU'
        }
        finally {
            [IO.File]::WriteAllBytes($fullPath, $originalBytes)
        }
    }

    It 'rejects missing Northwind invoice and catalog image assets' {
        $script:initialRun.ExitCode | Should Be 0
        foreach ($path in @(
                'DEMO\APP\sample-data\attachments\INV-NW-2026-0101.pdf'
                'DEMO\APP\sample-data\attachments\inspect-valve-400.png'
                'DEMO\APP\src\Northwind.OrderOps.Web\wwwroot\img\catalog-placeholder.svg'
            )) {
            $fullPath = Join-Path $script:fixtureRoot $path
            $originalBytes = [IO.File]::ReadAllBytes($fullPath)
            try {
                Remove-Item -LiteralPath $fullPath
                $result = Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match 'attachment|image'
            }
            finally {
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
    }

    It 'generates and validates either scenario without the other scenario files' {
        $script:initialRun.ExitCode | Should Be 0
        $originalGenerator = $script:fixtureGenerator
        try {
            foreach ($case in @(
                    @{ Name = 'NorthwindOrderOps'; Present = 'DEMO\APP\sample-data\seed-orders.json'; Absent = 'DEMO\ESHOP\sample-data\orders.json'; NeedsSnapshots = $true }
                    @{ Name = 'ContosoEShop'; Present = 'DEMO\ESHOP\sample-data\orders.json'; Absent = 'DEMO\APP\sample-data\seed-orders.json'; NeedsSnapshots = $false }
                )) {
                $root = Join-Path $script:fixtureRoot "standalone-$($case.Name)"
                $data = Join-Path $root 'DEMO\ADO-AUTOMATION\data'
                New-Item -ItemType Directory -Path $data -Force | Out-Null
                $script:fixtureGenerator = Join-Path $root 'DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1'
                Copy-Item -LiteralPath $generator -Destination $script:fixtureGenerator
                if ($case.NeedsSnapshots) {
                    Copy-Item -LiteralPath (Join-Path $snapshotDirectory 'canonical-northwind-catalog.json') -Destination $data
                    Copy-Item -LiteralPath (Join-Path $snapshotDirectory 'canonical-northwind-orders.json') -Destination $data
                    Copy-NorthwindAssets $root
                }
                (Invoke-FixtureGenerator @('-Scenario', $case.Name)).ExitCode | Should Be 0
                (Test-Path -LiteralPath (Join-Path $root $case.Present)) | Should Be $true
                (Test-Path -LiteralPath (Join-Path $root $case.Absent)) | Should Be $false
                (Invoke-FixtureGenerator @('-Scenario', $case.Name, '-ValidateOnly')).ExitCode | Should Be 0
                (Invoke-FixtureGenerator @('-ValidateOnly')).ExitCode | Should Not Be 0
            }
        }
        finally {
            $script:fixtureGenerator = $originalGenerator
        }
    }

    It 'repeats byte-for-byte, isolates scenarios, and honors a different seed' {
        $script:initialRun.ExitCode | Should Be 0
        $baseline = Get-FixtureHashes
        try {
            (Invoke-FixtureGenerator).ExitCode | Should Be 0
            $repeat = Get-FixtureHashes
            foreach ($path in $outputFiles) { $repeat[$path] | Should Be $baseline[$path] }

            (Invoke-FixtureGenerator @('-Scenario', 'NorthwindOrderOps', '-Seed', '9321')).ExitCode | Should Be 0
            $northwind = Get-FixtureHashes
            foreach ($path in $outputFiles | Where-Object { $_ -match 'ESHOP|backlog-eshop' }) {
                $northwind[$path] | Should Be $baseline[$path]
            }
            foreach ($path in $outputFiles | Where-Object { $_ -match 'APP|backlog-northwind' }) {
                $northwind[$path] | Should Not Be $baseline[$path]
            }
            (Invoke-FixtureGenerator @('-Scenario', 'ContosoEShop', '-Seed', '9321')).ExitCode | Should Be 0
            $separate = Get-FixtureHashes
            foreach ($path in $outputFiles | Where-Object { $_ -match 'APP|backlog-northwind' }) {
                $separate[$path] | Should Be $northwind[$path]
            }
            foreach ($path in $outputFiles | Where-Object { $_ -match 'ESHOP|backlog-eshop' }) {
                $separate[$path] | Should Not Be $baseline[$path]
            }
            (Invoke-FixtureGenerator @('-Seed', '9321')).ExitCode | Should Be 0
            $combined = Get-FixtureHashes
            foreach ($path in $outputFiles) { $combined[$path] | Should Be $separate[$path] }
        }
        finally {
            Invoke-FixtureGenerator | Out-Null
        }
    }
}

Describe 'Dataset generator lineItems regression' {
    BeforeAll { Initialize-Fixture }
    AfterAll { Remove-Fixture }

    It 'rejects non-array and empty lineItems for both order datasets' {
        $script:initialRun.ExitCode | Should Be 0
        foreach ($case in @(
                @{ Scenario = 'NorthwindOrderOps'; Path = 'DEMO\APP\sample-data\seed-orders.json'; Index = 15 }
                @{ Scenario = 'ContosoEShop'; Path = 'DEMO\ESHOP\sample-data\orders.json'; Index = 0 }
            )) {
            $fullPath = Join-Path $script:fixtureRoot $case.Path
            $originalBytes = [IO.File]::ReadAllBytes($fullPath)
            try {
                foreach ($shape in @('object', 'null', 'string', 'empty')) {
                    $orders = Read-FixtureArray $case.Path
                    $order = $orders[$case.Index]
                    switch ($shape) {
                        'object' { $order.lineItems = [pscustomobject]@{ count = 0; items = @() } }
                        'null' { $order.lineItems = $null }
                        'string' { $order.lineItems = 'not-an-array' }
                        'empty' { $order.lineItems = @() }
                    }
                    $order.subtotal = 0
                    $order.discount = 0
                    $order.tax = 0
                    $order.total = 0
                    Write-FixtureArray $case.Path $orders
                    $result = Invoke-FixtureGenerator @('-Scenario', $case.Scenario, '-ValidateOnly')
                    $result.ExitCode | Should Not Be 0
                    $result.Output | Should Match 'lineItems'
                    [IO.File]::WriteAllBytes($fullPath, $originalBytes)
                }
            }
            finally {
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
    }

    It 'checks arithmetic on every line of a nonempty array' {
        $script:initialRun.ExitCode | Should Be 0
        foreach ($case in @(
                @{ Scenario = 'NorthwindOrderOps'; Path = 'DEMO\APP\sample-data\seed-orders.json'; Index = 16 }
                @{ Scenario = 'ContosoEShop'; Path = 'DEMO\ESHOP\sample-data\orders.json'; Index = 1 }
            )) {
            $fullPath = Join-Path $script:fixtureRoot $case.Path
            $originalBytes = [IO.File]::ReadAllBytes($fullPath)
            try {
                $orders = Read-FixtureArray $case.Path
                $order = $orders[$case.Index]
                @($order.lineItems).Count | Should Be 2
                $order.lineItems[1].quantity = 1
                $order.lineItems[1].unitPrice = 1
                $order.lineItems[1].lineTotal = 0
                $order.subtotal = [decimal]$order.lineItems[0].lineTotal
                $order.discount = 0
                $order.tax = [Math]::Round($order.subtotal * [decimal]0.0825, 2, [MidpointRounding]::AwayFromZero)
                $order.total = $order.subtotal + $order.tax
                Write-FixtureArray $case.Path $orders
                $result = Invoke-FixtureGenerator @('-Scenario', $case.Scenario, '-ValidateOnly')
                $result.ExitCode | Should Not Be 0
                $result.Output | Should Match 'line arithmetic'
            }
            finally {
                [IO.File]::WriteAllBytes($fullPath, $originalBytes)
            }
        }
    }
}
