#Requires -Version 7.0
<#
.SYNOPSIS
  Create GitHub labels, milestones, and issues from sample-data/backlog-seed.json.

.DESCRIPTION
  Idempotent by title: existing labels, milestones, and issues are reused.
  Projects V2 is optional. Pass -ProjectNumber and -ProjectOwner.
  Uses `gh project item-add --owner`. Do not pass -R to `gh project`; that flag is repository-only.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[^/\s]+/[^/\s]+$')]
    [string]$Repository,

    [string]$ProjectOwner,

    [int]$ProjectNumber = 0,

    [string]$SeedPath
)

$ErrorActionPreference = 'Stop'

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "GitHub CLI (gh) is required."
}
& gh auth status
if ($LASTEXITCODE -ne 0) {
    throw "gh is not authenticated. Run 'gh auth login' and retry."
}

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

function ConvertTo-WorkItem {
    param($Node, [string]$Type, [string]$ParentTitle)
    $title = Get-Text -Object $Node -Names @('title', 'name')
    if ([string]::IsNullOrWhiteSpace($title)) { return $null }
    $labels = @()
    $rawLabels = Get-Prop -Object $Node -Names @('labels', 'tags')
    if ($rawLabels -is [string]) { $labels = @($rawLabels) }
    elseif ($rawLabels) { $labels = @($rawLabels | ForEach-Object { if ($_ -is [string]) { $_ } else { Get-Text $_ @('name', 'title') } }) }
    [pscustomobject]@{
        Type        = $Type
        Title       = $title.Trim()
        Body        = Get-Text -Object $Node -Names @('body', 'description', 'details')
        Milestone   = Get-Text -Object $Node -Names @('milestone')
        Labels      = @($labels | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        ParentTitle = $ParentTitle
        Tasks       = @()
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

$labelSpecs = @(
    @{ Name = 'epic'; Color = '5319E7'; Description = 'Epic' },
    @{ Name = 'feature'; Color = '1D76DB'; Description = 'Feature' },
    @{ Name = 'story'; Color = '0E8A16'; Description = 'User story' },
    @{ Name = 'task'; Color = 'FBCA04'; Description = 'Task' },
    @{ Name = 'technical-debt'; Color = 'B60205'; Description = 'Technical debt' },
    @{ Name = 'good first issue'; Color = '7057FF'; Description = 'Good first issue' }
)
foreach ($extra in @(Get-Prop -Object $seed -Names @('labels'))) {
    $name = if ($extra -is [string]) { $extra } else { Get-Text $extra @('name', 'title') }
    if ([string]::IsNullOrWhiteSpace($name)) { continue }
    $labelSpecs += @{
        Name        = $name
        Color       = $(if ($extra -is [string]) { 'C5DEF5' } else { (Get-Text $extra @('color') 'C5DEF5').TrimStart('#') })
        Description = $(if ($extra -is [string]) { $name } else { Get-Text $extra @('description') $name })
    }
}
foreach ($item in $items) {
    foreach ($label in @($item.Labels)) {
        if ($labelSpecs.Name -contains $label) { continue }
        $labelSpecs += @{ Name = $label; Color = 'C5DEF5'; Description = $label }
    }
}

$existingLabels = @(& gh label list -R $Repository --limit 200 --json name | ConvertFrom-Json)
if ($LASTEXITCODE -ne 0) { throw "Could not list labels on $Repository (gh exit $LASTEXITCODE)." }
$knownLabels = @($existingLabels | ForEach-Object { $_.name })
foreach ($spec in $labelSpecs) {
    if ($knownLabels -contains $spec.Name) {
        Write-Host "Label exists: $($spec.Name)"
        continue
    }
    & gh label create $spec.Name -R $Repository --color $spec.Color --description $spec.Description
    if ($LASTEXITCODE -ne 0) { throw "Could not create label '$($spec.Name)'." }
    $knownLabels += $spec.Name
    Write-Host "Label created: $($spec.Name)"
}

$milestoneNames = New-Object System.Collections.Generic.List[string]
foreach ($ms in @(Get-Prop -Object $seed -Names @('milestones'))) {
    $title = if ($ms -is [string]) { $ms } else { Get-Text $ms @('title', 'name') }
    if (-not [string]::IsNullOrWhiteSpace($title)) { $milestoneNames.Add($title.Trim()) }
}
foreach ($item in $items) {
    if (-not [string]::IsNullOrWhiteSpace($item.Milestone)) { $milestoneNames.Add($item.Milestone.Trim()) }
}
$existingMilestones = @(& gh api "repos/$Repository/milestones?state=all&per_page=100" --jq '.[] | .title')
if ($LASTEXITCODE -ne 0) { throw "Could not list milestones on $Repository." }
foreach ($title in ($milestoneNames | Select-Object -Unique)) {
    if ($existingMilestones -contains $title) {
        Write-Host "Milestone exists: $title"
        continue
    }
    & gh api --method POST "repos/$Repository/milestones" -f title="$title" -f state="open" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not create milestone '$title'." }
    Write-Host "Milestone created: $title"
}

$created = @{}
function Get-IssueNumber {
    param([string]$Title)
    if ($created.ContainsKey($Title)) { return $created[$Title] }
    $found = @(& gh issue list -R $Repository --state all --limit 50 --search "in:title `"$Title`"" --json number,title | ConvertFrom-Json)
    if ($LASTEXITCODE -ne 0) { throw "Issue search failed for '$Title'." }
    $exact = $found | Where-Object { $_.title -eq $Title } | Select-Object -First 1
    if ($exact) {
        $created[$Title] = [int]$exact.number
        return $created[$Title]
    }
    return $null
}

$ownerForProject = $ProjectOwner
if ([string]::IsNullOrWhiteSpace($ownerForProject)) { $ownerForProject = $Repository.Split('/')[0] }

foreach ($item in $items) {
    $number = Get-IssueNumber -Title $item.Title
    $url = $null
    if ($number) {
        Write-Host "Issue exists: #$number $($item.Title)"
        $url = "https://github.com/$Repository/issues/$number"
    }
    else {
        $body = $item.Body
        if (-not [string]::IsNullOrWhiteSpace($item.ParentTitle)) {
            $parentNumber = Get-IssueNumber -Title $item.ParentTitle
            $parentLine = if ($parentNumber) { "Parent: #$parentNumber ($($item.ParentTitle))" } else { "Parent: $($item.ParentTitle)" }
            $body = "$parentLine`n`nType: $($item.Type)`n`n$body"
        }
        else {
            $body = "Type: $($item.Type)`n`n$body"
        }
        $ghArgs = @('issue', 'create', '-R', $Repository, '--title', $item.Title, '--body', $body)
        foreach ($label in $item.Labels) {
            if ($knownLabels -contains $label) { $ghArgs += @('--label', $label) }
        }
        $typeLabel = switch ($item.Type.ToLowerInvariant()) {
            'epic' { 'epic' }
            'feature' { 'feature' }
            'story' { 'story' }
            'user story' { 'story' }
            'task' { 'task' }
            default { $null }
        }
        if ($typeLabel -and $item.Labels -notcontains $typeLabel) { $ghArgs += @('--label', $typeLabel) }
        if (-not [string]::IsNullOrWhiteSpace($item.Milestone)) { $ghArgs += @('--milestone', $item.Milestone) }
        $url = (& gh @ghArgs)
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($url)) {
            throw "Could not create issue '$($item.Title)'."
        }
        $url = $url.Trim()
        if ($url -match '/issues/(\d+)\s*$') {
            $number = [int]$Matches[1]
            $created[$item.Title] = $number
        }
        Write-Host "Issue created: $url"
    }

    if ($ProjectNumber -gt 0 -and $url) {
        # gh project is owner-scoped. Never pass -R here.
        $added = & gh project item-add $ProjectNumber --owner $ownerForProject --url $url 2>&1
        if ($LASTEXITCODE -ne 0) {
            $text = $added | Out-String
            if ($text -match 'already exists|already added') {
                Write-Host "Already on project ${ownerForProject}/$ProjectNumber"
            }
            else {
                throw "Could not add $url to project $ProjectNumber. If this is a scope error, run 'gh auth refresh -s project' and retry. Do not add -R to gh project. $text"
            }
        }
        else {
            Write-Host "Added to project ${ownerForProject}/$ProjectNumber"
        }
    }
}

foreach ($item in @($items | Where-Object { -not [string]::IsNullOrWhiteSpace($_.ParentTitle) })) {
    $parentNumber = Get-IssueNumber -Title $item.ParentTitle
    $childNumber = Get-IssueNumber -Title $item.Title
    if (-not $parentNumber -or -not $childNumber) {
        throw "Could not resolve sub-issue relationship '$($item.ParentTitle)' -> '$($item.Title)'."
    }

    $child = & gh api -H "X-GitHub-Api-Version: 2026-03-10" "repos/$Repository/issues/$childNumber"
    if ($LASTEXITCODE -ne 0) { throw "Could not read issue #$childNumber for its sub-issue id." }
    $childId = [long](($child | ConvertFrom-Json).id)
    $existingSubIssueIds = @(
        & gh api -H "X-GitHub-Api-Version: 2026-03-10" --paginate `
          "repos/$Repository/issues/$parentNumber/sub_issues" --jq '.[].id'
    )
    if ($LASTEXITCODE -ne 0) { throw "Could not list sub-issues for #$parentNumber." }
    if ($existingSubIssueIds -contains "$childId") {
        Write-Host "Sub-issue exists: #$parentNumber -> #$childNumber"
        continue
    }

    & gh api -H "X-GitHub-Api-Version: 2026-03-10" --method POST `
      "repos/$Repository/issues/$parentNumber/sub_issues" -F "sub_issue_id=$childId" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Could not add #$childNumber as a sub-issue of #$parentNumber."
    }
    Write-Host "Sub-issue linked: #$parentNumber -> #$childNumber"
}

Write-Host "Backlog seed complete for $Repository ($($items.Count) item(s))."
