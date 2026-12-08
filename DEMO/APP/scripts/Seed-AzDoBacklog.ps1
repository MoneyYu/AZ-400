#Requires -Version 7.0
<#
.SYNOPSIS
  Create an Agile Azure Boards tree (Epic, Feature, User Story, Task) from backlog-seed.json.

.DESCRIPTION
  Idempotent by title within the team project. Parent/child links use
  `az boards work-item relation add --relation-type parent`.
  The project process must include these work item types (Agile). Organization may be
  a name or a https://dev.azure.com/<org> URL. No organization id is embedded.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Organization,

    [Parameter(Mandatory = $true)]
    [string]$Project,

    [string]$SeedPath
)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command az -ErrorAction SilentlyContinue)) {
    throw "Azure CLI is required. Install the azure-devops extension: az extension add --name azure-devops"
}
if ($Organization -notmatch '^https?://') {
    $Organization = "https://dev.azure.com/$($Organization.Trim('/'))"
}
$Organization = $Organization.TrimEnd('/')

$appRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($SeedPath)) {
    $SeedPath = Join-Path $appRoot 'sample-data\backlog-seed.json'
}
if (-not (Test-Path -LiteralPath $SeedPath)) {
    throw "Backlog seed not found: $SeedPath"
}

function Get-Prop {
    param($Object, [string[]]$Names)
    if ($null -eq $Object) { return $null }
    foreach ($name in $Names) {
        $prop = $Object.PSObject.Properties | Where-Object { $_.Name -eq $name } | Select-Object -First 1
        if ($prop) { return $prop.Value }
    }
    return $null
}

function Get-Text {
    param($Object, [string[]]$Names, [string]$Fallback = '')
    $value = Get-Prop -Object $Object -Names $Names
    if ($null -eq $value) { return $Fallback }
    return [string]$value
}

function ConvertTo-BoardType {
    param([string]$Type)
    switch ($Type.ToLowerInvariant()) {
        'epic' { 'Epic' }
        'feature' { 'Feature' }
        'story' { 'User Story' }
        'user story' { 'User Story' }
        'task' { 'Task' }
        default { throw "Unsupported work item type '$Type'. Use Epic, Feature, Story, or Task." }
    }
}

function ConvertTo-WorkItem {
    param($Node, [string]$Type, [string]$ParentTitle)
    $title = Get-Text -Object $Node -Names @('title', 'name')
    if ([string]::IsNullOrWhiteSpace($title)) { return $null }
    $labels = @()
    $rawLabels = Get-Prop -Object $Node -Names @('labels', 'tags')
    if ($rawLabels -is [string]) { $labels = @($rawLabels) }
    elseif ($rawLabels) {
        $labels = @($rawLabels | ForEach-Object { if ($_ -is [string]) { $_ } else { Get-Text $_ @('name', 'title') } })
    }
    [pscustomobject]@{
        Type        = ConvertTo-BoardType $Type
        Title       = $title.Trim()
        Body        = Get-Text -Object $Node -Names @('body', 'description', 'details')
        ParentTitle = $ParentTitle
        Tags        = (($labels | Where-Object { $_ }) -join '; ')
    }
}

function Add-SeedDetails {
    param($Item, $Node)
    if (-not $Item) { return $null }
    $lines = @()
    if (-not [string]::IsNullOrWhiteSpace($Item.Body)) { $lines += $Item.Body }
    $criteria = @(Get-Prop -Object $Node -Names @('acceptanceCriteria') | Where-Object { $_ })
    if ($criteria.Count -gt 0) {
        if ($lines.Count -gt 0) { $lines += '' }
        $lines += 'Acceptance criteria:'
        foreach ($line in $criteria) { $lines += "- $line" }
    }
    $demo = Get-Text -Object $Node -Names @('linkedDemoPath')
    if (-not [string]::IsNullOrWhiteSpace($demo)) {
        if ($lines.Count -gt 0) { $lines += '' }
        $lines += "Demo: $demo"
    }
    if ($lines.Count -gt 0) { $Item.Body = ($lines -join "`n") }
    return $Item
}

function Add-NestedItems {
    param($Nodes, [string]$Type, [string]$ParentTitle, $List)
    $childMap = @{
        Epic    = @{ Type = 'Feature'; Names = @('features', 'children') }
        Feature = @{ Type = 'Story'; Names = @('stories', 'children') }
        Story   = @{ Type = 'Task'; Names = @('tasks', 'children') }
    }
    foreach ($node in @($Nodes | Where-Object { $_ })) {
        $item = Add-SeedDetails (ConvertTo-WorkItem -Node $node -Type $Type -ParentTitle $ParentTitle) $node
        if (-not $item) { continue }
        $List.Add($item)
        if (-not $childMap.ContainsKey($Type)) { continue }
        $spec = $childMap[$Type]
        $children = @(Get-Prop -Object $node -Names $spec.Names | Where-Object { $_ })
        if ($children.Count -gt 0) {
            Add-NestedItems -Nodes $children -Type $spec.Type -ParentTitle $item.Title -List $List
        }
    }
}

function Import-FlatItems {
    param($Nodes, $List)
    $byId = @{}
    foreach ($node in $Nodes) {
        $id = Get-Text -Object $node -Names @('id')
        $title = Get-Text -Object $node -Names @('title', 'name')
        if ($id -and $title) { $byId[$id] = $title.Trim() }
    }
    foreach ($node in $Nodes) {
        $type = Get-Text -Object $node -Names @('type', 'workItemType', 'kind') -Fallback 'Story'
        $parent = Get-Text -Object $node -Names @('parent', 'parentTitle')
        if ([string]::IsNullOrWhiteSpace($parent)) {
            $parentId = Get-Text -Object $node -Names @('parentId')
            if ($parentId -and $byId.ContainsKey($parentId)) { $parent = $byId[$parentId] }
        }
        $item = Add-SeedDetails (ConvertTo-WorkItem -Node $node -Type $type -ParentTitle $parent) $node
        if ($item) { $List.Add($item) }
    }
}

$seed = Get-Content -LiteralPath $SeedPath -Raw -Encoding utf8 | ConvertFrom-Json
$items = New-Object System.Collections.Generic.List[object]
if ($seed -is [System.Array]) {
    Import-FlatItems -Nodes @($seed) -List $items
}
else {
    $epics = @(Get-Prop -Object $seed -Names @('epics', 'Epics') | Where-Object { $_ })
    if ($epics.Count -gt 0) {
        Add-NestedItems -Nodes $epics -Type 'Epic' -ParentTitle '' -List $items
    }
    else {
        Import-FlatItems -Nodes @(Get-Prop -Object $seed -Names @('items', 'workItems', 'issues') | Where-Object { $_ }) -List $items
    }
}
if ($items.Count -eq 0) {
    throw "No work items found in $SeedPath. Expected a work-item array, 'epics[]', or 'items[]'."
}

$idsByTitle = @{}
function Get-WorkItemId {
    param([string]$Title, [string]$Type)
    if ($idsByTitle.ContainsKey($Title)) { return $idsByTitle[$Title] }
    $safe = $Title.Replace("'", "''")
    $wiql = "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = '$($Project.Replace("'", "''"))' AND [System.Title] = '$safe' AND [System.WorkItemType] = '$Type'"
    $raw = & az boards query --wiql $wiql --organization $Organization --output json
    if ($LASTEXITCODE -ne 0) {
        throw "Work item query failed for '$Title'. Confirm 'az extension add --name azure-devops' and an Agile process."
    }
    # az boards query returns a JSON array. One match is unwrapped by ConvertFrom-Json, so always re-wrap.
    $id = $null
    if (-not [string]::IsNullOrWhiteSpace("$raw")) {
        $parsed = @($raw | ConvertFrom-Json)
        if ($parsed.Count -gt 0 -and $null -ne $parsed[0] -and $parsed[0].PSObject.Properties.Name -contains 'workItems' -and $parsed[0].workItems) {
            $id = @($parsed[0].workItems)[0].id
        }
        elseif ($parsed.Count -gt 0 -and $null -ne $parsed[0] -and $parsed[0].PSObject.Properties.Name -contains 'id') {
            $id = $parsed[0].id
        }
    }
    if ($id) { $idsByTitle[$Title] = [int]$id }
    return $id
}

function Add-ParentLink {
    param([int]$ChildId, [int]$ParentId)
    $output = & az boards work-item relation add --id $ChildId --relation-type parent --target-id $ParentId --organization $Organization --output json 2>&1
    if ($LASTEXITCODE -eq 0) {
        Write-Host "Linked $ChildId -> parent $ParentId"
        return
    }
    $text = ($output | Out-String)
    if ($text -match 'already exists|already has a parent|VS403') {
        Write-Host "Parent link already present for $ChildId"
        return
    }
    throw "Could not link work item $ChildId to parent $ParentId. $text"
}

foreach ($item in $items) {
    $id = Get-WorkItemId -Title $item.Title -Type $item.Type
    if (-not $id) {
        $create = @(
            'boards', 'work-item', 'create',
            '--title', $item.Title,
            '--type', $item.Type,
            '--organization', $Organization,
            '--project', $Project,
            '--output', 'json'
        )
        if (-not [string]::IsNullOrWhiteSpace($item.Body)) {
            $create += @('--description', $item.Body)
        }
        if (-not [string]::IsNullOrWhiteSpace($item.Tags)) {
            $create += @('--fields', "System.Tags=$($item.Tags)")
        }
        $createdRaw = & az @create
        if ($LASTEXITCODE -ne 0) {
            throw "Could not create $($item.Type) '$($item.Title)'. The project should use the Agile process (Epic, Feature, User Story, Task)."
        }
        $created = $createdRaw | ConvertFrom-Json
        $id = [int]$created.id
        $idsByTitle[$item.Title] = $id
        Write-Host "Created $($item.Type) $id : $($item.Title)"
    }
    else {
        Write-Host "Exists $($item.Type) ${id} : $($item.Title)"
    }

    if (-not [string]::IsNullOrWhiteSpace($item.ParentTitle)) {
        $parent = $items | Where-Object { $_.Title -eq $item.ParentTitle } | Select-Object -First 1
        if (-not $parent) { throw "Parent '$($item.ParentTitle)' was not in the seed." }
        $parentId = Get-WorkItemId -Title $parent.Title -Type $parent.Type
        if (-not $parentId) { throw "Parent '$($item.ParentTitle)' has no id." }
        Add-ParentLink -ChildId $id -ParentId $parentId
    }
}

Write-Host "Azure Boards seed complete for $Organization / $Project ($($items.Count) item(s))."
