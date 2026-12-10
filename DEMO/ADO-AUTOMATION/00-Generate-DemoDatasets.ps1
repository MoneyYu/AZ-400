#Requires -Version 7.0

[CmdletBinding()]
param(
    [ValidateSet('NorthwindOrderOps', 'ContosoEShop', 'Both')]
    [string]$Scenario = 'Both',
    [int]$Seed = 4002026,
    [switch]$ValidateOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$automationData = Join-Path $PSScriptRoot 'data'
$northwindData = Join-Path $repoRoot 'DEMO\APP\sample-data'
$eshopData = Join-Path $repoRoot 'DEMO\ESHOP\sample-data'
$canonicalCatalogPath = Join-Path $automationData 'canonical-northwind-catalog.json'
$canonicalOrdersPath = Join-Path $automationData 'canonical-northwind-orders.json'

function Read-JsonArray {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Dataset file not found: $Path"
    }
    return ,@(Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json)
}

function Read-JsonDataset {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Dataset file not found: $Path"
    }
    $json = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $document = [System.Text.Json.JsonDocument]::Parse($json, [System.Text.Json.JsonDocumentOptions]::new())
    try {
        if ($document.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Array) {
            throw "Dataset must be a JSON array: $Path"
        }
        return [pscustomobject]@{
            Items = @($json | ConvertFrom-Json)
            Json = $document.RootElement.Clone()
        }
    }
    finally {
        $document.Dispose()
    }
}

function Get-JsonNumberIdentity {
    param([string]$Number)

    # Normalize the token without floating-point conversion, including exponents and trailing zeroes.
    $match = [regex]::Match($Number, '^(-?)([0-9]+)(?:\.([0-9]+))?(?:[eE]([+-]?[0-9]+))?$')
    if (-not $match.Success) { throw "Invalid JSON number '$Number'." }
    $digits = ($match.Groups[2].Value + $match.Groups[3].Value).TrimStart('0')
    if ($digits.Length -eq 0) { return '0' }
    $significant = $digits.TrimEnd('0')
    [System.Numerics.BigInteger]$power = 0
    if ($match.Groups[4].Success) {
        $power = [System.Numerics.BigInteger]::Parse($match.Groups[4].Value, [Globalization.CultureInfo]::InvariantCulture)
    }
    $power += $digits.Length - $significant.Length - $match.Groups[3].Length
    return "$($match.Groups[1].Value)${significant}e$($power.ToString([Globalization.CultureInfo]::InvariantCulture))"
}

function Get-JsonDecimal {
    param([System.Text.Json.JsonElement]$Element, [string]$Context)

    [decimal]$value = 0
    if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Number -or
        -not $Element.TryGetDecimal([ref]$value)) {
        throw "$Context must be a non-null JSON number in the decimal range."
    }
    $roundTrip = $value.ToString('G29', [Globalization.CultureInfo]::InvariantCulture)
    if ((Get-JsonNumberIdentity $Element.GetRawText()) -cne (Get-JsonNumberIdentity $roundTrip)) {
        throw "$Context exceeds exact decimal precision."
    }
    return $value
}

function Get-JsonInt32 {
    param(
        [System.Text.Json.JsonElement]$Element,
        [string]$Context,
        [int]$Minimum = [int]::MinValue,
        [int]$Maximum = [int]::MaxValue
    )

    [int]$value = 0
    if ($Element.ValueKind -ne [System.Text.Json.JsonValueKind]::Number -or
        -not $Element.TryGetInt32([ref]$value) -or $value -lt $Minimum -or $value -gt $Maximum) {
        throw "$Context must be a JSON integer between $Minimum and $Maximum."
    }
    return $value
}

function Write-JsonArray {
    param([string]$Path, [object[]]$Items)

    $directory = Split-Path -Parent $Path
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $json = ConvertTo-Json -InputObject $Items -Depth 40
    $json = $json.Replace("`r`n", "`n") + "`n"
    [IO.File]::WriteAllText($Path, $json, [Text.UTF8Encoding]::new($false))
}

function New-NorthwindCatalog {
    param([object[]]$Baseline, [Random]$Random)

    $families = @(
        @{ Category = 'Valves'; Code = 'VLV'; Variants = @('DN15', 'DN20', 'DN25', 'DN32', 'DN40', 'DN50'); Products = @('Ball Valve', 'Butterfly Valve', 'Check Valve') }
        @{ Category = 'Sensors'; Code = 'SNS'; Variants = @('Compact', 'Extended', 'Shielded', 'High-Range', 'Low-Range', 'Panel-Mount'); Products = @('Pressure Sensor', 'Proximity Sensor', 'Temperature Sensor') }
        @{ Category = 'Pumps'; Code = 'PMP'; Variants = @('0.5 hp', '1 hp', '1.5 hp', '2 hp', '3 hp', '5 hp'); Products = @('Transfer Pump', 'Metering Pump', 'Circulation Pump') }
        @{ Category = 'Motion Control'; Code = 'MTC'; Variants = @('100 W', '200 W', '400 W', '750 W', '1 kW', '1.5 kW'); Products = @('Servo Motor', 'Servo Drive', 'Motion Controller') }
        @{ Category = 'Bearings'; Code = 'BRG'; Variants = @('15 mm', '20 mm', '25 mm', '30 mm', '35 mm', '40 mm'); Products = @('Sealed Ball Bearing', 'Pillow Block Bearing', 'Flange Bearing') }
        @{ Category = 'Controls'; Code = 'CTL'; Variants = @('4-Channel', '8-Channel', '12-Channel', '16-Channel', '24-Channel', '32-Channel'); Products = @('I/O Module', 'Relay Controller', 'Signal Module') }
    )
    $items = [Collections.Generic.List[object]]::new()
    foreach ($item in $Baseline) { [void]$items.Add($item) }

    for ($number = 13; $number -le 120; $number++) {
        $offset = $number - 13
        $family = $families[$offset % $families.Count]
        $series = [int][Math]::Floor($offset / $families.Count)
        $variant = $family.Variants[$series % $family.Variants.Count]
        $product = $family.Products[[int][Math]::Floor($series / $family.Variants.Count)]
        $price = [decimal]$Random.Next(2500, 110001) / 100
        [void]$items.Add([pscustomobject][ordered]@{
            id = 'CAT-{0:D3}' -f $number
            sku = ('{0}-G{1:D3}' -f $family.Code, $number)
            name = "$variant $product"
            category = $family.Category
            description = "$variant industrial $($product.ToLowerInvariant()) for fictional purchasing and maintenance workflows."
            unitPrice = $price
            stockOnHand = $Random.Next(0, 180)
            reorderPoint = $Random.Next(4, 26)
            leadTimeDays = $Random.Next(3, 29)
            imageFile = 'catalog-placeholder.svg'
        })
    }
    return ,$items.ToArray()
}

function New-EShopCatalog {
    param([Random]$Random)

    $brands = @('CloverMire', 'LumaVale', 'PebbleMirth', 'FableMoss', 'NimbleFern', 'TernHollow', 'Rillhaven', 'SoraGlade')
    $families = @(
        @{ Category = 'Kitchen'; Products = @('Travel Mug', 'Prep Bowl', 'Storage Canister', 'Serving Tray') }
        @{ Category = 'Home'; Products = @('Throw Blanket', 'Desk Lamp', 'Storage Basket', 'Cushion Cover') }
        @{ Category = 'Outdoor'; Products = @('Picnic Tote', 'Water Bottle', 'Camp Lantern', 'Garden Planter') }
        @{ Category = 'Electronics'; Products = @('Wireless Speaker', 'Charging Stand', 'Desk Headset', 'Cable Organizer') }
        @{ Category = 'Fitness'; Products = @('Yoga Mat', 'Resistance Band', 'Gym Towel', 'Exercise Bottle') }
        @{ Category = 'Office'; Products = @('Notebook Set', 'Desk Organizer', 'Laptop Sleeve', 'Pen Case') }
    )
    $variants = @('Slate', 'Willow', 'Amber', 'Mist', 'Cedar')
    $items = [Collections.Generic.List[object]]::new()

    for ($number = 1; $number -le 120; $number++) {
        $offset = $number - 1
        $family = $families[$offset % $families.Count]
        $series = [int][Math]::Floor($offset / $families.Count)
        $product = $family.Products[$series % $family.Products.Count]
        $variant = $variants[[int][Math]::Floor($series / $family.Products.Count)]
        $brand = $brands[$offset % $brands.Count]
        [void]$items.Add([pscustomobject][ordered]@{
            id = 'ESH-CAT-{0:D3}' -f $number
            sku = 'ESH-{0:D3}' -f $number
            name = "$brand $variant $product"
            brand = $brand
            category = $family.Category
            description = "$variant $($product.ToLowerInvariant()) from fictional brand $brand for everyday use."
            unitPrice = [decimal]$Random.Next(700, 25001) / 100
            stockOnHand = $Random.Next(0, 160)
            reorderPoint = $Random.Next(5, 25)
            leadTimeDays = $Random.Next(2, 22)
            imageFile = 'catalog-placeholder.svg'
        })
    }
    return ,$items.ToArray()
}

function New-Orders {
    param(
        [object[]]$Catalog,
        [object[]]$Baseline,
        [int]$Count,
        [string]$ScenarioName,
        [Random]$Random
    )

    $statuses = @('Pending', 'Processing', 'Shipped', 'Delivered', 'Cancelled')
    $companies = @(
        'Aster Hollow Fabrication', 'Bracken Vale Process Works', 'Cinder Brook Assemblies',
        'Dovetail Forge Systems', 'Elm Quay Maintenance', 'Fallow Ridge Components',
        'Glimmer Creek Automation', 'Hearth Vale Machine Works', 'Iris Point Fabrication',
        'Juniper Hollow Controls', 'Kestrel Meadow Assembly', 'Linden Brook Process Works'
    )
    $firstNames = @('Ari', 'Bela', 'Caro', 'Dara', 'Emery', 'Finley', 'Gale', 'Hollis', 'Indra', 'Jules', 'Kiran', 'Lior')
    $lastNames = @('Ashby', 'Briar', 'Cedar', 'Dover', 'Ellery', 'Fenn', 'Grove', 'Haven', 'Ivory', 'Junet', 'Kestrel', 'Lark')
    $orders = [Collections.Generic.List[object]]::new()
    foreach ($item in $Baseline) { [void]$orders.Add($item) }

    $newCount = $Count - $orders.Count
    for ($number = 1; $number -le $newCount; $number++) {
        $isNorthwind = $ScenarioName -eq 'NorthwindOrderOps'
        $customer = if ($isNorthwind) {
            $companies[($number - 1) % $companies.Count]
        }
        else {
            '{0} {1}' -f $firstNames[($number - 1) % $firstNames.Count], $lastNames[[int][Math]::Floor(($number - 1) / $firstNames.Count) % $lastNames.Count]
        }
        $contactName = if ($isNorthwind) {
            '{0} {1}' -f $firstNames[($number - 1) % $firstNames.Count], $lastNames[($number + 3) % $lastNames.Count]
        }
        else { $customer }
        $lines = [Collections.Generic.List[object]]::new()
        $usedSkus = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        [decimal]$subtotal = 0
        $lineCount = 1 + (($number - 1) % 3)
        while ($lines.Count -lt $lineCount) {
            $product = $Catalog[$Random.Next(0, $Catalog.Count)]
            if (-not $usedSkus.Add([string]$product.sku)) { continue }
            $quantity = if ($isNorthwind) { $Random.Next(1, 13) } else { $Random.Next(1, 5) }
            [decimal]$unitPrice = $product.unitPrice
            [decimal]$lineTotal = $quantity * $unitPrice
            $subtotal += $lineTotal
            [void]$lines.Add([pscustomobject][ordered]@{
                sku = $product.sku
                quantity = $quantity
                unitPrice = $unitPrice
                lineTotal = $lineTotal
            })
        }
        [decimal]$discount = if ($number % 7 -eq 0) {
            [Math]::Round($subtotal * [decimal]0.05, 2, [MidpointRounding]::AwayFromZero)
        }
        else { 0 }
        [decimal]$tax = [Math]::Round(($subtotal - $discount) * [decimal]0.0825, 2, [MidpointRounding]::AwayFromZero)
        $date = [datetime]::new(2026, 1, 1).AddDays(($number * 7) % 365).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        $id = if ($isNorthwind) { 'ORD-NW-SEED-{0:D4}' -f $number } else { 'ORD-ESH-2026-{0:D4}' -f $number }
        $order = [ordered]@{
            id = $id
            orderDate = $date
            customerName = $customer
            status = $statuses[($number - 1) % $statuses.Count]
            contact = [ordered]@{
                name = $contactName
                email = 'buyer{0:D3}@fictional.example' -f $number
                phone = '+1-202-555-{0:D4}' -f (100 + ($number % 100))
            }
            shippingAddress = [ordered]@{
                line1 = '{0} Lantern Loop' -f (100 + ($number % 800))
                city = 'Copper Glen'
                state = 'TX'
                postalCode = '75001'
                country = 'US'
            }
            lineItems = $lines.ToArray()
            subtotal = $subtotal
            discount = $discount
            tax = $tax
            total = $subtotal - $discount + $tax
        }
        if ($isNorthwind) {
            $order.attachmentFile = $null
        }
        else {
            $order.variant = if ($number % 2 -eq 0) { 'VariantB' } else { 'VariantA' }
            $order.experimentRunId = 'checkout-q4-demo'
        }
        [void]$orders.Add([pscustomobject]$order)
    }
    return ,$orders.ToArray()
}

function New-Reviews {
    param([object[]]$Catalog, [Random]$Random)

    $firstNames = @('Ari', 'Bela', 'Caro', 'Dara', 'Emery', 'Finley', 'Gale', 'Hollis', 'Indra', 'Jules')
    $lastNames = @('Ashby', 'Briar', 'Cedar', 'Dover', 'Ellery', 'Fenn', 'Grove', 'Haven', 'Ivory', 'Junet')
    $titles = @('Could be more durable', 'Some useful features', 'A practical everyday choice', 'Works well for my routine', 'A welcome addition')
    $bodies = @(
        'The concept was useful, but the finish did not hold up as expected.',
        'The product works, although the details could be clearer.',
        'This product met the basic needs described in the catalog.',
        'The size and finish fit the intended everyday use.',
        'The design made the routine simpler and arrived as described.'
    )
    $reviews = [Collections.Generic.List[object]]::new()
    for ($number = 1; $number -le 300; $number++) {
        $product = $Catalog[$Random.Next(0, $Catalog.Count)]
        $rating = $Random.Next(1, 6)
        $date = [datetime]::new(2026, 2, 1).AddDays(($number * 3) % 300).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        [void]$reviews.Add([pscustomobject][ordered]@{
            id = 'REV-ESH-{0:D4}' -f $number
            productSku = $product.sku
            reviewerName = ('{0} {1}' -f $firstNames[($number - 1) % $firstNames.Count], $lastNames[[int][Math]::Floor(($number - 1) / $firstNames.Count) % $lastNames.Count])
            rating = $rating
            title = $titles[$rating - 1]
            body = "$($bodies[$rating - 1]) This review refers to the $($product.name)."
            reviewDate = $date
            verifiedPurchase = ($number % 5 -ne 0)
            helpfulVotes = $Random.Next(0, 41)
        })
    }
    return ,$reviews.ToArray()
}

function New-BacklogItem {
    param([string]$ScenarioName, [Random]$Random, [hashtable]$Details)

    $state = if ($Details.Sprint -le 4) {
        if ($Details.Type -in @('Story', 'Bug') -and $Random.Next(0, 2) -eq 0) { 'Resolved' } else { 'Closed' }
    }
    elseif ($Details.Sprint -eq 5) { 'Active' }
    else { 'New' }
    $points = if ($Details.Type -eq 'Story') { @(2, 3, 5, 8)[$Random.Next(0, 4)] } else { $null }
    $labels = @('az400-demo', "az400-seed:${ScenarioName}:$($Details.Id)", $Details.Module, $Details.Tag)
    if ($Details.ContainsKey('CrossCutting') -and $Details.CrossCutting) { $labels += 'cross-cutting' }
    if ($Details.Id -like 'HERO-*') { $labels += 'hero' }
    return [pscustomobject][ordered]@{
        type = $Details.Type
        id = $Details.Id
        title = $Details.Title
        description = $Details.Description
        parentId = $Details.ParentId
        labels = $labels
        storyPoints = $points
        priority = $Random.Next(1, 4)
        state = $state
        areaPath = $Details.Area
        iterationPath = "Sprint $($Details.Sprint)"
        acceptanceCriteria = @($Details.AcceptanceCriteria)
        linkedDemoPath = $Details.DemoPath
    }
}

function New-Backlog {
    param([string]$ScenarioName, [Random]$Random)

    $isNorthwind = $ScenarioName -eq 'NorthwindOrderOps'
    $audience = if ($isNorthwind) { 'industrial purchasing and operations teams' } else { 'online shoppers and store operations teams' }
    $catalogPath = if ($isNorthwind) { 'DEMO\APP\sample-data\seed-catalog.json' } else { 'DEMO\ESHOP\sample-data\catalog.json' }
    $ordersPath = if ($isNorthwind) { 'DEMO\APP\sample-data\seed-orders.json' } else { 'DEMO\ESHOP\sample-data\orders.json' }
    $areas = @('Platform', 'Storefront', 'OrderOps', 'ReleaseEng', 'Security')
    $epicModules = @('M05', 'M03', 'M01', 'M04', 'M06')
    $epicTitles = if ($isNorthwind) {
        @('Keep industrial catalog services dependable', 'Help buyers discover and understand parts',
            'Make industrial orders predictable', 'Release OrderOps changes safely', 'Protect customer and supply-chain data')
    }
    else {
        @('Keep online commerce services dependable', 'Help shoppers discover products',
            'Make online orders predictable', 'Release eShop changes safely', 'Protect shopper and supply-chain data')
    }
    $features = if ($isNorthwind) {
        @(
            @{ Theme = 'industrial catalog synchronization'; Title = 'Synchronize industrial part records'; Tag = 'catalog'; Module = 'M01'; Path = $catalogPath }
            @{ Theme = 'stock threshold monitoring'; Title = 'Monitor stock and replenishment thresholds'; Tag = 'inventory'; Module = 'M08'; Path = $catalogPath }
            @{ Theme = 'catalog configuration'; Title = 'Keep product specifications consistent across environments'; Tag = 'configuration'; Module = 'M05'; Path = $catalogPath }
            @{ Theme = 'Q4 release announcement'; Title = 'Publish the Q4 release announcement banner'; Tag = 'release'; Module = 'M03'; Path = $catalogPath }
            @{ Theme = 'industrial parts discovery'; Title = 'Make industrial parts easier to find'; Tag = 'catalog'; Module = 'M01'; Path = $catalogPath }
            @{ Theme = 'buyer availability feedback'; Title = 'Explain product availability to buyers'; Tag = 'feedback'; Module = 'M08'; Path = $catalogPath }
            @{ Theme = 'repeat purchase ordering'; Title = 'Streamline repeat purchase orders'; Tag = 'checkout'; Module = 'M01'; Path = $ordersPath }
            @{ Theme = 'order tax calculation'; Title = 'Keep industrial order tax calculations accurate'; Tag = 'pricing'; Module = 'M02'; Path = $ordersPath }
            @{ Theme = 'fulfilment and invoice context'; Title = 'Track fulfilment and invoice context'; Tag = 'fulfillment'; Module = 'M08'; Path = $ordersPath }
            @{ Theme = 'versioned pricing packages'; Title = 'Publish pricing to a versioned package feed'; Tag = 'dependency'; Module = 'M07'; Path = $ordersPath }
            @{ Theme = 'pull request quality gates'; Title = 'Protect pull requests with quality gates'; Tag = 'quality'; Module = 'M06'; Path = $ordersPath }
            @{ Theme = 'deployment and rollback'; Title = 'Orchestrate safe deployment and rollback'; Tag = 'release'; Module = 'M04'; Path = $ordersPath }
            @{ Theme = 'operational data access'; Title = 'Limit access to operational records'; Tag = 'security'; Module = 'M06'; Path = $ordersPath }
            @{ Theme = 'dependency security'; Title = 'Protect industrial software dependencies'; Tag = 'dependency'; Module = 'M07'; Path = $catalogPath }
            @{ Theme = 'order audit evidence'; Title = 'Audit changes to customer order data'; Tag = 'audit'; Module = 'M06'; Path = $ordersPath }
        )
    }
    else {
        @(
            @{ Theme = 'online catalog synchronization'; Title = 'Synchronize online product records'; Tag = 'catalog'; Module = 'M01'; Path = $catalogPath }
            @{ Theme = 'online inventory monitoring'; Title = 'Keep storefront inventory accurate'; Tag = 'inventory'; Module = 'M08'; Path = $catalogPath }
            @{ Theme = 'storefront configuration'; Title = 'Keep product details consistent across environments'; Tag = 'configuration'; Module = 'M05'; Path = $catalogPath }
            @{ Theme = 'Q4 release announcement'; Title = 'Publish the Q4 release announcement banner'; Tag = 'release'; Module = 'M03'; Path = $catalogPath }
            @{ Theme = 'shopper product discovery'; Title = 'Make online products easier to find'; Tag = 'catalog'; Module = 'M01'; Path = $catalogPath }
            @{ Theme = 'shopper availability feedback'; Title = 'Explain availability to shoppers'; Tag = 'feedback'; Module = 'M08'; Path = $catalogPath }
            @{ Theme = 'shopper checkout'; Title = 'Simplify shopper checkout'; Tag = 'checkout'; Module = 'M01'; Path = $ordersPath }
            @{ Theme = 'checkout tax calculation'; Title = 'Keep checkout tax calculations accurate'; Tag = 'pricing'; Module = 'M02'; Path = $ordersPath }
            @{ Theme = 'delivery status visibility'; Title = 'Coordinate order and delivery status'; Tag = 'fulfillment'; Module = 'M08'; Path = $ordersPath }
            @{ Theme = 'versioned pricing packages'; Title = 'Publish pricing to a versioned package feed'; Tag = 'dependency'; Module = 'M07'; Path = $ordersPath }
            @{ Theme = 'pull request quality gates'; Title = 'Protect pull requests with quality gates'; Tag = 'quality'; Module = 'M06'; Path = $ordersPath }
            @{ Theme = 'deployment and rollback'; Title = 'Orchestrate safe deployment and rollback'; Tag = 'release'; Module = 'M04'; Path = $ordersPath }
            @{ Theme = 'shopper data access'; Title = 'Limit access to shopper records'; Tag = 'security'; Module = 'M06'; Path = $ordersPath }
            @{ Theme = 'dependency security'; Title = 'Protect commerce software dependencies'; Tag = 'dependency'; Module = 'M07'; Path = $catalogPath }
            @{ Theme = 'order audit evidence'; Title = 'Audit changes to shopper order data'; Tag = 'audit'; Module = 'M06'; Path = $ordersPath }
        )
    }
    $items = [Collections.Generic.List[object]]::new()
    $epics = [Collections.Generic.List[object]]::new()
    $featureItems = [Collections.Generic.List[object]]::new()
    $storyMetadata = [Collections.Generic.List[object]]::new()

    for ($i = 0; $i -lt $areas.Count; $i++) {
        $epic = New-BacklogItem $ScenarioName $Random @{
            Type = 'Epic'; Id = ('EPIC-{0:D3}' -f ($i + 1)); ParentId = $null
            Title = $epicTitles[$i]; Description = "Improve $($areas[$i]) outcomes for $audience."
            Sprint = 5; Area = $areas[$i]; Module = $epicModules[$i]; Tag = $areas[$i].ToLowerInvariant()
            AcceptanceCriteria = @('The outcome is traceable to demonstrable features.', 'Owners can review progress and release evidence.')
            DemoPath = $ordersPath
        }
        [void]$epics.Add($epic)
        [void]$items.Add($epic)
    }

    $featureNumber = 0
    for ($i = 0; $i -lt $features.Count; $i++) {
        $definition = $features[$i]
        $id = if ($i -eq 3) { 'HERO-FEATURE' } else { $featureNumber++; 'FEATURE-{0:D3}' -f $featureNumber }
        $parent = $epics[[int][Math]::Floor($i / 3)]
        $description = "Deliver $($definition.Theme) for $audience with observable outcomes and a clear recovery path."
        if ($id -eq 'HERO-FEATURE') {
            $description = "Announce the Q4 release with a prominent storefront banner for $audience; make the message easy to enable and remove."
        }
        $feature = New-BacklogItem $ScenarioName $Random @{
            Type = 'Feature'; Id = $id; ParentId = $parent.id; Title = $definition.Title; Description = $description
            Sprint = 5; Area = $parent.areaPath; Module = $definition.Module; Tag = $definition.Tag
            AcceptanceCriteria = @("The $($definition.Theme) outcome is visible in the demo.", 'The change has an owner, checks, and a recovery cue.')
            DemoPath = $definition.Path
        }
        [void]$featureItems.Add($feature)
        [void]$items.Add($feature)
    }

    $focuses = @('acceptance rules', 'customer flow', 'exception handling', 'release metrics')
    $storyNumber = 0
    for ($i = 0; $i -lt $features.Count; $i++) {
        $definition = $features[$i]
        $parent = $featureItems[$i]
        for ($j = 0; $j -lt $focuses.Count; $j++) {
            $focus = $focuses[$j]
            $sprint = 1 + (($i * $focuses.Count + $j) % 6)
            $id = if ($i -eq 9 -and $j -eq 0) { 'HERO-TECHDEBT' } else { $storyNumber++; 'STORY-{0:D3}' -f $storyNumber }
            $title = switch ($j) {
                0 { "Define $focus for $($definition.Theme)" }
                1 { "Deliver the $($definition.Theme) customer flow" }
                2 { "Handle $($definition.Theme) exceptions" }
                3 { "Measure $($definition.Theme) after release" }
            }
            $description = "As part of $($definition.Theme), $audience need dependable $focus that can be reviewed and verified."
            $acceptance = @("Demonstrate $focus for $($definition.Theme) using fictional data.", 'Record automated checks and the expected operational result.')
            if ($id -eq 'HERO-TECHDEBT') {
                $sprint = 5
                $title = 'Consume the pricing engine from a versioned feed'
                $description = "Reduce pricing technical debt by consuming a versioned package from a feed, with a reproducible version and rollback for $audience."
                $acceptance = @('The build consumes a pinned pricing package version.', 'A previous package version can be restored without changing customer data.')
            }
            $story = New-BacklogItem $ScenarioName $Random @{
                Type = 'Story'; Id = $id; ParentId = $parent.id; Title = $title; Description = $description
                Sprint = $sprint; Area = $parent.areaPath; Module = $definition.Module; Tag = $definition.Tag
                AcceptanceCriteria = $acceptance; DemoPath = $definition.Path
            }
            [void]$items.Add($story)
            [void]$storyMetadata.Add([pscustomobject]@{
                Item = $story; Theme = $definition.Theme; Focus = $focus; Module = $definition.Module
                Tag = $definition.Tag; Path = $definition.Path
            })
        }
    }

    for ($number = 1; $number -le 160; $number++) {
        $meta = $storyMetadata[($number - 1) % $storyMetadata.Count]
        $kind = [int][Math]::Floor(($number - 1) / $storyMetadata.Count)
        $title = switch ($kind) {
            0 { "Implement $($meta.Focus) for $($meta.Theme)" }
            1 { "Add automated checks for $($meta.Theme) $($meta.Focus)" }
            2 { "Document recovery for $($meta.Theme) $($meta.Focus)" }
        }
        $task = New-BacklogItem $ScenarioName $Random @{
            Type = 'Task'; Id = ('TASK-{0:D3}' -f $number); ParentId = $meta.Item.id; Title = $title
            Description = "Complete $($meta.Focus) for $($meta.Theme), retaining evidence for $audience."
            Sprint = [int]($meta.Item.iterationPath -replace '^Sprint ', ''); Area = $meta.Item.areaPath
            Module = $meta.Module; Tag = $meta.Tag
            AcceptanceCriteria = @("Review the $($meta.Theme) change against $($meta.Item.id).", 'The result and any recovery steps are recorded.')
            DemoPath = $meta.Path
        }
        [void]$items.Add($task)
    }

    $bugNumber = 0
    for ($i = 0; $i -lt $features.Count; $i++) {
        $definition = $features[$i]
        for ($j = 0; $j -lt 3; $j++) {
            $meta = $storyMetadata[$i * $focuses.Count + $j]
            $id = if ($i -eq 7 -and $j -eq 0) { 'HERO-HOTFIX' } else { $bugNumber++; 'BUG-{0:D3}' -f $bugNumber }
            $title = switch ($j) {
                0 { "Prevent lost updates in $($definition.Theme)" }
                1 { "Handle incomplete records in $($definition.Theme)" }
                2 { "Recover $($definition.Theme) after a failed retry" }
            }
            $description, $acceptance = switch ($j) {
                0 {
                    "Reproduce overlapping updates to $($definition.Theme) from the same starting state; a later save can overwrite a committed change for $audience.",
                    @("A stale $($definition.Theme) update is rejected or merged without losing the first committed change.", 'Regression checks cover overlapping updates and the affected workflow.')
                }
                1 {
                    "Reproduce an incomplete $($definition.Theme) record by submitting it with a required field missing; $audience can otherwise see a partial result.",
                    @("The $($definition.Theme) workflow rejects the incomplete record with an actionable validation error.", 'No partial update is saved, and a regression check covers the missing field.')
                }
                2 {
                    "Reproduce a failed $($definition.Theme) operation and retry it; $audience can otherwise see duplicate or inconsistent results.",
                    @("The $($definition.Theme) retry completes at most once without duplicate effects.", 'A regression check covers a failed attempt and a safe retry or recovery.')
                }
            }
            $parentId = $meta.Item.id
            $sprint = [int]($meta.Item.iterationPath -replace '^Sprint ', '')
            if ($id -eq 'HERO-HOTFIX') {
                $sprint = 5
                $parentId = $featureItems[$i].id
                $title = 'Correct tax rounding at half-cent boundaries'
                $description = 'A tax-rounding hotfix must apply 8.25% to the discounted subtotal and round midpoint cents away from zero.'
                $acceptance = @('A $10.00 taxable amount produces $0.83 tax.', 'Existing order totals remain unchanged unless recalculation is requested.')
            }
            $bug = New-BacklogItem $ScenarioName $Random @{
                Type = 'Bug'; Id = $id; ParentId = $parentId; Title = $title; Description = $description
                Sprint = $sprint; Area = $meta.Item.areaPath; Module = $definition.Module; Tag = $definition.Tag
                AcceptanceCriteria = $acceptance; DemoPath = $definition.Path
            }
            [void]$items.Add($bug)
        }
    }

    $crossCutting = @(
        @{ Type = 'Story'; Title = 'Review Q4 release readiness with operations'; Scope = 'release readiness'; Tag = 'release'; Module = 'M03' }
        @{ Type = 'Story'; Title = 'Collect deployment evidence for the release'; Scope = 'deployment evidence'; Tag = 'release'; Module = 'M04' }
        @{ Type = 'Story'; Title = 'Agree on rollback responsibilities'; Scope = 'rollback responsibilities'; Tag = 'release'; Module = 'M03' }
        @{ Type = 'Story'; Title = 'Review quality trends before promotion'; Scope = 'quality trends'; Tag = 'quality'; Module = 'M08' }
        @{ Type = 'Story'; Title = 'Define acceptance for the release candidate'; Scope = 'release candidate acceptance'; Tag = 'quality'; Module = 'M02' }
        @{ Type = 'Story'; Title = 'Track dependency review for the release'; Scope = 'dependency review'; Tag = 'quality'; Module = 'M07' }
        @{ Type = 'Story'; Title = 'Prepare the release communication checklist'; Scope = 'release communications'; Tag = 'release'; Module = 'M03' }
        @{ Type = 'Story'; Title = 'Review post-release feedback with support'; Scope = 'post-release feedback'; Tag = 'quality'; Module = 'M08' }
        @{ Type = 'Task'; Title = 'Block a vulnerable or failing pull request at the quality gate'; Scope = 'pull request quality gate'; Tag = 'quality'; Module = 'M06'; Hero = $true }
        @{ Type = 'Task'; Title = 'Capture the release candidate test evidence'; Scope = 'test evidence'; Tag = 'quality'; Module = 'M02' }
        @{ Type = 'Task'; Title = 'Record the rollback decision and owner'; Scope = 'rollback decision'; Tag = 'release'; Module = 'M03' }
        @{ Type = 'Task'; Title = 'Verify package provenance before promotion'; Scope = 'package provenance'; Tag = 'quality'; Module = 'M07' }
        @{ Type = 'Task'; Title = 'Check release notes against delivered changes'; Scope = 'release notes'; Tag = 'release'; Module = 'M03' }
        @{ Type = 'Task'; Title = 'Review unresolved quality gate findings'; Scope = 'quality gate findings'; Tag = 'quality'; Module = 'M06' }
        @{ Type = 'Task'; Title = 'Document the post-release support handoff'; Scope = 'support handoff'; Tag = 'release'; Module = 'M08' }
    )
    for ($i = 0; $i -lt $crossCutting.Count; $i++) {
        $definition = $crossCutting[$i]
        $id = if ($definition.ContainsKey('Hero')) { 'HERO-QUALITY' } else { 'CROSS-{0:D2}' -f ($i + 1) }
        if ($definition.Type -eq 'Story') {
            $parentId = $featureItems[9 + ($i % 3)].id
            $sprint = 1 + ($i % 6)
        }
        else {
            $metaIndex = if ($id -eq 'HERO-QUALITY') { 40 } else { 40 + ($i % 4) }
            $parent = $storyMetadata[$metaIndex].Item
            $parentId = $parent.id
            $sprint = [int]($parent.iterationPath -replace '^Sprint ', '')
        }
        $description = "Coordinate $($definition.Scope) for $audience and retain evidence before release promotion."
        $acceptance = @("The $($definition.Scope) outcome is recorded and reviewed.", 'The owner and recovery action are visible to the team.')
        if ($id -eq 'HERO-QUALITY') {
            $description = 'Demonstrate a pull request blocked by a vulnerable dependency or a failing test, and show how the quality gate is restored.'
            $acceptance = @('A vulnerable or failing pull request does not pass the quality gate.', 'A corrected pull request can pass after the checks run again.')
        }
        $item = New-BacklogItem $ScenarioName $Random @{
            Type = $definition.Type; Id = $id; ParentId = $parentId; Title = $definition.Title
            Description = $description; Sprint = $sprint; Area = 'ReleaseEng'; Module = $definition.Module
            Tag = $definition.Tag; CrossCutting = $true; AcceptanceCriteria = $acceptance; DemoPath = $ordersPath
        }
        [void]$items.Add($item)
    }
    return ,$items.ToArray()
}

function Assert-Fields {
    param([object]$Item, [string[]]$Fields, [string]$Context)

    if ($null -eq $Item) { throw "$Context is null." }
    $names = @($Item.PSObject.Properties.Name)
    foreach ($field in $Fields) {
        if ($field -notin $names) { throw "$Context is missing field '$field'." }
    }
}

function Assert-Count {
    param([object[]]$Items, [int]$Expected, [string]$Context)

    if ($Items.Count -ne $Expected) {
        throw "$Context count: expected $Expected, found $($Items.Count)."
    }
}

function Get-UniqueValues {
    param([object[]]$Items, [string]$Field, [string]$Context)

    $values = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($item in $Items) {
        Assert-Fields $item @($Field) $Context
        $value = [string]$item.$Field
        if ([string]::IsNullOrWhiteSpace($value) -or -not $values.Add($value)) {
            throw "$Context has an empty or duplicate $Field '$value'."
        }
    }
    return ,$values
}

function Test-JsonEquivalent {
    param([System.Text.Json.JsonElement]$Actual, [System.Text.Json.JsonElement]$Expected)

    if ($Actual.ValueKind -ne $Expected.ValueKind) { return $false }
    switch ($Expected.ValueKind.ToString()) {
        'Object' {
            $properties = @($Expected.EnumerateObject())
            if (@($Actual.EnumerateObject()).Count -ne $properties.Count) { return $false }
            foreach ($property in $properties) {
                $value = [System.Text.Json.JsonElement]::new()
                if (-not $Actual.TryGetProperty($property.Name, [ref]$value) -or
                    -not (Test-JsonEquivalent $value $property.Value)) { return $false }
            }
            return $true
        }
        'Array' {
            if ($Actual.GetArrayLength() -ne $Expected.GetArrayLength()) { return $false }
            for ($i = 0; $i -lt $Expected.GetArrayLength(); $i++) {
                if (-not (Test-JsonEquivalent $Actual[$i] $Expected[$i])) { return $false }
            }
            return $true
        }
        'String' { return $Actual.GetString() -ceq $Expected.GetString() }
        'Number' { return (Get-JsonNumberIdentity $Actual.GetRawText()) -ceq (Get-JsonNumberIdentity $Expected.GetRawText()) }
        default { return $true }
    }
}

function Assert-Prefix {
    param([System.Text.Json.JsonElement]$Actual, [System.Text.Json.JsonElement]$Baseline, [string]$Context)

    if ($Actual.GetArrayLength() -lt $Baseline.GetArrayLength()) {
        throw "$Context count is smaller than the canonical baseline."
    }
    for ($i = 0; $i -lt $Baseline.GetArrayLength(); $i++) {
        if (-not (Test-JsonEquivalent $Actual[$i] $Baseline[$i])) {
            throw "$Context canonical prefix differs at index $i."
        }
    }
}

function Test-NorthwindAttachment {
    param([string]$FileName)

    if ([string]::IsNullOrWhiteSpace($FileName) -or [IO.Path]::IsPathRooted($FileName) -or
        $FileName -match '[\\/]' -or $FileName -in @('.', '..')) {
        return $false
    }
    return (Test-Path -LiteralPath (Join-Path (Join-Path $northwindData 'attachments') $FileName) -PathType Leaf)
}

function Test-Catalog {
    param([object[]]$Catalog, [string]$ScenarioName, [System.Text.Json.JsonElement]$Json)

    Assert-Count $Catalog 120 "$ScenarioName catalog"
    $null = Get-UniqueValues $Catalog 'id' "$ScenarioName catalog"
    $skus = Get-UniqueValues $Catalog 'sku' "$ScenarioName catalog"
    $fields = @('id', 'sku', 'name', 'category', 'description', 'unitPrice', 'stockOnHand', 'reorderPoint', 'leadTimeDays', 'imageFile')
    $categories = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $brands = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($ScenarioName -eq 'NorthwindOrderOps') {
        $placeholder = Join-Path $repoRoot 'DEMO\APP\src\Northwind.OrderOps.Web\wwwroot\img\catalog-placeholder.svg'
        if (-not (Test-Path -LiteralPath $placeholder -PathType Leaf)) {
            throw 'Northwind catalog placeholder image is missing.'
        }
    }
    for ($i = 0; $i -lt $Catalog.Count; $i++) {
        $item = $Catalog[$i]
        Assert-Fields $item $fields "$ScenarioName catalog row $i"
        $jsonItem = $Json[$i]
        $price = Get-JsonDecimal ($jsonItem.GetProperty('unitPrice')) "$ScenarioName catalog row $i unitPrice"
        $null = Get-JsonInt32 ($jsonItem.GetProperty('stockOnHand')) "$ScenarioName catalog row $i stockOnHand" 0
        $null = Get-JsonInt32 ($jsonItem.GetProperty('reorderPoint')) "$ScenarioName catalog row $i reorderPoint" 0
        $null = Get-JsonInt32 ($jsonItem.GetProperty('leadTimeDays')) "$ScenarioName catalog row $i leadTimeDays" 0
        if ([string]::IsNullOrWhiteSpace([string]$item.name) -or [string]::IsNullOrWhiteSpace([string]$item.description) -or
            $price -lt 0) {
            throw "$ScenarioName catalog row $i has invalid product data."
        }
        [void]$categories.Add([string]$item.category)
        if ($ScenarioName -eq 'NorthwindOrderOps') {
            if ($item.id -cne ('CAT-{0:D3}' -f ($i + 1))) { throw "Northwind catalog ID sequence is invalid at index $i." }
            if ($i -ge 12 -and $item.imageFile -cne 'catalog-placeholder.svg') {
                throw "Northwind generated catalog image is invalid at index $i."
            }
            if ($item.imageFile -cne 'catalog-placeholder.svg' -and -not (Test-NorthwindAttachment ([string]$item.imageFile))) {
                throw "Northwind catalog item $($item.id) references a missing or invalid image attachment."
            }
        }
        else {
            Assert-Fields $item @('brand') "$ScenarioName catalog row $i"
            [void]$brands.Add([string]$item.brand)
            if ($item.imageFile -cne 'catalog-placeholder.svg') { throw "eShop catalog image is invalid at index $i." }
        }
    }
    if ($ScenarioName -eq 'NorthwindOrderOps') {
        $expectedCategories = @('Valves', 'Sensors', 'Pumps', 'Motion Control', 'Bearings', 'Controls')
        if ($categories.Count -ne $expectedCategories.Count) { throw 'Northwind catalog category count is invalid.' }
        foreach ($category in $expectedCategories) {
            if (-not $categories.Contains($category)) { throw "Northwind catalog is missing category '$category'." }
        }
    }
    elseif ($brands.Count -ne 8 -or $categories.Count -ne 6) {
        throw 'eShop catalog brand or category count is invalid.'
    }
    return ,$skus
}

function Test-Orders {
    param(
        [object[]]$Orders,
        [Collections.Generic.HashSet[string]]$Skus,
        [string]$ScenarioName,
        [int]$ExpectedCount,
        [System.Text.Json.JsonElement]$Json,
        [int]$CanonicalCount = 0
    )

    Assert-Count $Orders $ExpectedCount "$ScenarioName order"
    $null = Get-UniqueValues $Orders 'id' "$ScenarioName order"
    $fields = @('id', 'orderDate', 'customerName', 'status', 'contact', 'shippingAddress', 'lineItems', 'subtotal', 'discount', 'tax', 'total')
    $statuses = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $variants = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    for ($i = 0; $i -lt $Orders.Count; $i++) {
        $order = $Orders[$i]
        Assert-Fields $order $fields "$ScenarioName order"
        if ($ScenarioName -eq 'NorthwindOrderOps' -and $i -ge $CanonicalCount -and
            $order.id -cne ('ORD-NW-SEED-{0:D4}' -f ($i - $CanonicalCount + 1))) {
            throw "Northwind generated order ID at index $i is outside the reserved seed namespace."
        }
        $jsonOrder = $Json[$i]
        Assert-Fields $order.contact @('name', 'email', 'phone') "Order $($order.id) contact"
        Assert-Fields $order.shippingAddress @('line1', 'city', 'state', 'postalCode', 'country') "Order $($order.id) shipping address"
        if ([string]$order.contact.email -notmatch '\.example$') { throw "Order $($order.id) has a non-example email address." }
        $jsonLines = $jsonOrder.GetProperty('lineItems')
        if ($jsonLines.ValueKind -ne [System.Text.Json.JsonValueKind]::Array -or $jsonLines.GetArrayLength() -eq 0) {
            throw "Order $($order.id) lineItems must be a nonempty JSON array."
        }
        $lineCount = $jsonLines.GetArrayLength()
        [void]$statuses.Add([string]$order.status)
        [decimal]$subtotal = 0
        for ($j = 0; $j -lt $lineCount; $j++) {
            $line = $order.lineItems[$j]
            Assert-Fields $line @('sku', 'quantity', 'unitPrice', 'lineTotal') "Order $($order.id) line"
            if (-not $Skus.Contains([string]$line.sku)) { throw "Order $($order.id) references unknown SKU '$($line.sku)'." }
            $jsonLine = $jsonLines[$j]
            $quantity = Get-JsonInt32 ($jsonLine.GetProperty('quantity')) "Order $($order.id) line quantity" 1
            $unitPrice = Get-JsonDecimal ($jsonLine.GetProperty('unitPrice')) "Order $($order.id) line unitPrice"
            $lineTotal = Get-JsonDecimal ($jsonLine.GetProperty('lineTotal')) "Order $($order.id) line lineTotal"
            if ($unitPrice -lt 0 -or $lineTotal -ne $quantity * $unitPrice) {
                throw "Order $($order.id) has invalid line arithmetic for SKU '$($line.sku)'."
            }
            foreach ($property in $jsonLine.EnumerateObject()) {
                $field = $property.Name
                if ($field -in @('discountPercent', 'discountAmount') -and
                    $property.Value.ValueKind -ne [System.Text.Json.JsonValueKind]::Null) {
                    $value = Get-JsonDecimal $property.Value "Order $($order.id) line $field"
                    $maximum = if ($field -eq 'discountPercent') { [decimal]100 } else { $lineTotal }
                    if ($value -lt 0 -or $value -gt $maximum) {
                        throw "Order $($order.id) line $field is outside the valid range."
                    }
                }
            }
            $subtotal += $lineTotal
        }
        $orderSubtotal = Get-JsonDecimal ($jsonOrder.GetProperty('subtotal')) "Order $($order.id) subtotal"
        $discount = Get-JsonDecimal ($jsonOrder.GetProperty('discount')) "Order $($order.id) discount"
        $tax = Get-JsonDecimal ($jsonOrder.GetProperty('tax')) "Order $($order.id) tax"
        $total = Get-JsonDecimal ($jsonOrder.GetProperty('total')) "Order $($order.id) total"
        if ($subtotal -ne $orderSubtotal -or $discount -lt 0 -or $discount -gt $subtotal) {
            throw "Order $($order.id) has invalid subtotal or discount arithmetic."
        }
        [decimal]$expectedTax = [Math]::Round(($subtotal - $discount) * [decimal]0.0825, 2, [MidpointRounding]::AwayFromZero)
        if ($tax -ne $expectedTax) { throw "Order $($order.id) has incorrect tax." }
        if ($total -ne $subtotal - $discount + $expectedTax) {
            throw "Order $($order.id) has incorrect total arithmetic."
        }
        if ($ScenarioName -eq 'ContosoEShop') {
            Assert-Fields $order @('variant', 'experimentRunId') "eShop order $($order.id)"
            if ($order.variant -cnotin @('VariantA', 'VariantB')) { throw "Order $($order.id) has an invalid variant." }
            [void]$variants.Add([string]$order.variant)
        }
        else {
            Assert-Fields $order @('attachmentFile') "Northwind order $($order.id)"
            if ($null -ne $order.attachmentFile -and -not (Test-NorthwindAttachment ([string]$order.attachmentFile))) {
                throw "Order $($order.id) references a missing or invalid attachment '$($order.attachmentFile)'."
            }
        }
    }
    if ($ScenarioName -eq 'ContosoEShop') {
        foreach ($status in @('Pending', 'Processing', 'Shipped', 'Delivered', 'Cancelled')) {
            if (-not $statuses.Contains($status)) { throw "eShop order status '$status' is missing." }
        }
        if ($statuses.Count -ne 5 -or $variants.Count -ne 2) { throw 'eShop order status or variant count is invalid.' }
    }
}

function Test-Reviews {
    param([object[]]$Reviews, [Collections.Generic.HashSet[string]]$Skus, [System.Text.Json.JsonElement]$Json)

    Assert-Count $Reviews 300 'eShop review'
    $null = Get-UniqueValues $Reviews 'id' 'eShop review'
    $fields = @('id', 'productSku', 'reviewerName', 'rating', 'title', 'body', 'reviewDate', 'verifiedPurchase', 'helpfulVotes')
    for ($i = 0; $i -lt $Reviews.Count; $i++) {
        $review = $Reviews[$i]
        Assert-Fields $review $fields 'eShop review'
        if (-not $Skus.Contains([string]$review.productSku)) { throw "Review $($review.id) references unknown SKU '$($review.productSku)'." }
        $jsonReview = $Json[$i]
        $null = Get-JsonInt32 ($jsonReview.GetProperty('rating')) "Review $($review.id) rating" 1 5
        $null = Get-JsonInt32 ($jsonReview.GetProperty('helpfulVotes')) "Review $($review.id) helpfulVotes" 0
        if ([string]::IsNullOrWhiteSpace([string]$review.reviewerName) -or [string]::IsNullOrWhiteSpace([string]$review.title) -or
            [string]::IsNullOrWhiteSpace([string]$review.body)) {
            throw "Review $($review.id) has invalid content."
        }
    }
}

function Test-Backlog {
    param([object[]]$Items, [string]$ScenarioName, [System.Text.Json.JsonElement]$Json)

    Assert-Count $Items 300 "$ScenarioName backlog"
    $null = Get-UniqueValues $Items 'id' "$ScenarioName backlog"
    $fields = @('type', 'id', 'title', 'description', 'parentId', 'labels', 'storyPoints', 'priority', 'state',
        'areaPath', 'iterationPath', 'acceptanceCriteria', 'linkedDemoPath')
    $allowedAreas = @('Platform', 'Storefront', 'OrderOps', 'ReleaseEng', 'Security')
    $areas = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $sprints = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $byId = @{}
    foreach ($item in $Items) {
        Assert-Fields $item $fields "$ScenarioName backlog item"
        $byId[[string]$item.id] = $item
    }
    $counts = @{ Epic = 0; Feature = 0; Story = 0; Task = 0; Bug = 0; CrossCutting = 0 }
    for ($i = 0; $i -lt $Items.Count; $i++) {
        $item = $Items[$i]
        if ($item.type -notin @('Epic', 'Feature', 'Story', 'Task', 'Bug')) {
            throw "Backlog item $($item.id) has invalid type '$($item.type)'."
        }
        $jsonItem = $Json[$i]
        $null = Get-JsonInt32 ($jsonItem.GetProperty('priority')) "Backlog item $($item.id) priority" 1 4
        $storyPoints = $jsonItem.GetProperty('storyPoints')
        if ($storyPoints.ValueKind -ne [System.Text.Json.JsonValueKind]::Null -or $item.type -eq 'Story') {
            $null = Get-JsonInt32 $storyPoints "Backlog item $($item.id) storyPoints" 0
        }
        $isCrossCutting = 'cross-cutting' -in $item.labels
        if ($isCrossCutting) {
            if ($item.type -notin @('Story', 'Task')) { throw "Backlog item $($item.id) has an invalid cross-cutting type." }
            $counts.CrossCutting++
        }
        else { $counts[$item.type]++ }
        if ($item.areaPath -cnotin $allowedAreas) { throw "Backlog item $($item.id) has invalid area." }
        [void]$areas.Add([string]$item.areaPath)
        if ($item.iterationPath -cnotmatch '^Sprint ([1-6])$') { throw "Backlog item $($item.id) has invalid sprint." }
        $sprint = [int]$Matches[1]
        [void]$sprints.Add([string]$item.iterationPath)
        $validStates = if ($item.type -in @('Story', 'Bug')) {
            @('New', 'Active', 'Resolved', 'Closed')
        }
        else { @('New', 'Active', 'Closed') }
        if ($item.state -cnotin $validStates -or
            ($sprint -le 4 -and $item.state -cnotin @('Closed', 'Resolved')) -or
            ($sprint -eq 5 -and $item.state -cne 'Active') -or
            ($sprint -eq 6 -and $item.state -cne 'New')) {
            throw "Backlog item $($item.id) has invalid state '$($item.state)' for its type and sprint."
        }
        $seedTag = "az400-seed:${ScenarioName}:$($item.id)"
        $modules = @($item.labels | Where-Object { $_ -cmatch '^M0[1-8]$' })
        if ('az400-demo' -cnotin $item.labels -or $seedTag -cnotin $item.labels -or
            $modules.Count -ne 1 -or @($item.labels).Count -lt 4) {
            throw "Backlog item $($item.id) has invalid labels."
        }
        if ([string]::IsNullOrWhiteSpace([string]$item.title) -or [string]::IsNullOrWhiteSpace([string]$item.description) -or
            @($item.acceptanceCriteria).Count -eq 0 -or [string]::IsNullOrWhiteSpace([string]$item.linkedDemoPath)) {
            throw "Backlog item $($item.id) has incomplete content."
        }
        $demoPath = [string]$item.linkedDemoPath
        if ([IO.Path]::IsPathRooted($demoPath) -or $demoPath -match '(^|[\\/])\.\.([\\/]|$)' -or
            -not (Test-Path -LiteralPath (Join-Path $repoRoot $demoPath) -PathType Leaf)) {
            throw "Backlog item $($item.id) has an invalid linked demo path."
        }
        if ($item.type -eq 'Epic') {
            if ($null -ne $item.parentId -and $item.parentId -ne '') { throw "Epic $($item.id) has an invalid parent." }
            continue
        }
        $parentId = [string]$item.parentId
        if ([string]::IsNullOrWhiteSpace($parentId) -or -not $byId.ContainsKey($parentId)) {
            throw "Backlog item $($item.id) references missing parent '$parentId'."
        }
        $parentType = $byId[$parentId].type
        $allowedParents = switch ($item.type) {
            'Feature' { @('Epic') }
            'Story' { @('Feature') }
            'Task' { @('Story') }
            'Bug' { @('Feature', 'Story') }
        }
        if ($parentType -cnotin $allowedParents) { throw "Backlog item $($item.id) has invalid parent type '$parentType'." }
    }
    foreach ($expected in @(
            @{ Type = 'Epic'; Count = 5 }, @{ Type = 'Feature'; Count = 15 }, @{ Type = 'Story'; Count = 60 },
            @{ Type = 'Task'; Count = 160 }, @{ Type = 'Bug'; Count = 45 }, @{ Type = 'CrossCutting'; Count = 15 }
        )) {
        if ($counts[$expected.Type] -ne $expected.Count) {
            throw "$ScenarioName backlog $($expected.Type) count: expected $($expected.Count), found $($counts[$expected.Type])."
        }
    }
    if ($areas.Count -ne 5 -or $sprints.Count -ne 6) { throw "$ScenarioName backlog area or sprint count is invalid." }
    $heroes = @{
        'HERO-FEATURE' = 'Feature'; 'HERO-HOTFIX' = 'Bug'; 'HERO-TECHDEBT' = 'Story'; 'HERO-QUALITY' = 'Task'
    }
    foreach ($id in $heroes.Keys) {
        if (-not $byId.ContainsKey($id) -or $byId[$id].type -cne $heroes[$id] -or
            $byId[$id].iterationPath -cne 'Sprint 5' -or $byId[$id].state -cne 'Active') {
            throw "$ScenarioName backlog hero '$id' is missing or invalid."
        }
    }
}

function Test-NorthwindDataset {
    $baselineCatalog = Read-JsonDataset $canonicalCatalogPath
    $baselineOrders = Read-JsonDataset $canonicalOrdersPath
    $catalog = Read-JsonDataset (Join-Path $northwindData 'seed-catalog.json')
    $orders = Read-JsonDataset (Join-Path $northwindData 'seed-orders.json')
    $backlog = Read-JsonDataset (Join-Path $automationData 'ado-backlog-northwind.json')
    Assert-Count $baselineCatalog.Items 12 'Canonical Northwind catalog'
    Assert-Count $baselineOrders.Items 15 'Canonical Northwind order'
    Assert-Prefix $catalog.Json $baselineCatalog.Json 'Northwind catalog'
    Assert-Prefix $orders.Json $baselineOrders.Json 'Northwind order'
    $skus = Test-Catalog $catalog.Items 'NorthwindOrderOps' $catalog.Json
    Test-Orders $orders.Items $skus 'NorthwindOrderOps' 240 $orders.Json $baselineOrders.Items.Count
    Test-Backlog $backlog.Items 'NorthwindOrderOps' $backlog.Json
    Write-Host 'Validated NorthwindOrderOps: 120 catalog items, 240 orders, 300 backlog items.'
}

function Test-EShopDataset {
    $catalog = Read-JsonDataset (Join-Path $eshopData 'catalog.json')
    $orders = Read-JsonDataset (Join-Path $eshopData 'orders.json')
    $reviews = Read-JsonDataset (Join-Path $eshopData 'reviews.json')
    $backlog = Read-JsonDataset (Join-Path $automationData 'ado-backlog-eshop.json')
    $skus = Test-Catalog $catalog.Items 'ContosoEShop' $catalog.Json
    Test-Orders $orders.Items $skus 'ContosoEShop' 250 $orders.Json
    Test-Reviews $reviews.Items $skus $reviews.Json
    Test-Backlog $backlog.Items 'ContosoEShop' $backlog.Json
    Write-Host 'Validated ContosoEShop: 120 products, 250 orders, 300 reviews, 300 backlog items.'
}

if (-not $ValidateOnly) {
    if ($Scenario -in @('NorthwindOrderOps', 'Both')) {
        $baselineCatalog = Read-JsonArray $canonicalCatalogPath
        $baselineOrders = Read-JsonArray $canonicalOrdersPath
        Assert-Count $baselineCatalog 12 'Canonical Northwind catalog'
        Assert-Count $baselineOrders 15 'Canonical Northwind order'
        $random = [Random]::new($Seed)
        $catalog = New-NorthwindCatalog -Baseline $baselineCatalog -Random $random
        $orders = New-Orders -Catalog $catalog -Baseline $baselineOrders -Count 240 -ScenarioName 'NorthwindOrderOps' -Random $random
        $backlog = New-Backlog -ScenarioName 'NorthwindOrderOps' -Random $random
        Write-JsonArray (Join-Path $northwindData 'seed-catalog.json') $catalog
        Write-JsonArray (Join-Path $northwindData 'seed-orders.json') $orders
        Write-JsonArray (Join-Path $automationData 'ado-backlog-northwind.json') $backlog
    }
    if ($Scenario -in @('ContosoEShop', 'Both')) {
        $random = [Random]::new($Seed)
        $catalog = New-EShopCatalog -Random $random
        $orders = New-Orders -Catalog $catalog -Baseline @() -Count 250 -ScenarioName 'ContosoEShop' -Random $random
        $reviews = New-Reviews -Catalog $catalog -Random $random
        $backlog = New-Backlog -ScenarioName 'ContosoEShop' -Random $random
        Write-JsonArray (Join-Path $eshopData 'catalog.json') $catalog
        Write-JsonArray (Join-Path $eshopData 'orders.json') $orders
        Write-JsonArray (Join-Path $eshopData 'reviews.json') $reviews
        Write-JsonArray (Join-Path $automationData 'ado-backlog-eshop.json') $backlog
    }
}

if ($Scenario -in @('NorthwindOrderOps', 'Both')) { Test-NorthwindDataset }
if ($Scenario -in @('ContosoEShop', 'Both')) { Test-EShopDataset }
