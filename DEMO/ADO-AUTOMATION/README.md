# Deterministic demo datasets

[繁體中文](README.zh-TW.md)

The PowerShell 7 generator creates fictional local fixtures without network or
cloud operations. Run it from the source repository root:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -ValidateOnly
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\DatasetGenerator.Tests.ps1 -PassThru"
```

`-Scenario` selects `NorthwindOrderOps`, `ContosoEShop`, or `Both` (the
default). `-Seed` defaults to `4002026`; the same scenario and seed produce
identical bytes whether generated separately or together. As with seeded
`System.Random`, distinct signed seeds such as `1` and `-1` can share a
sequence. Generation overwrites the selected scenario's files. `-ValidateOnly`
reads the selected files without writing and fails on invalid counts, links, or
monetary totals. Each order's `lineItems` must be a nonempty JSON array.
Required amounts must be non-null JSON numbers exactly
representable by `.NET decimal`; optional line discounts may be null. Integer
fields must be JSON integer literals in the applicable 32-bit range.
`storyPoints` may be null for non-story items. For Northwind it also checks
the referenced invoice and catalog image assets.

| Output | Count |
| --- | ---: |
| `DEMO\APP\sample-data\seed-catalog.json` | 120 parts |
| `DEMO\APP\sample-data\seed-orders.json` | 240 orders |
| `DEMO\ADO-AUTOMATION\data\ado-backlog-northwind.json` | 300 work items |
| `DEMO\ESHOP\sample-data\catalog.json` | 120 products |
| `DEMO\ESHOP\sample-data\orders.json` | 250 orders |
| `DEMO\ESHOP\sample-data\reviews.json` | 300 reviews |
| `DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json` | 300 work items |

The Northwind canonical snapshots in `data\canonical-northwind-*.json` are
the unmodified original 12 catalog rows and 15 orders; the generator uses them
as prefixes, preserving persona customers and invoice links. New Northwind
fixture orders use `ORD-NW-SEED-0001` through `ORD-NW-SEED-0225`, a namespace
the app's year/sequence order generator does not issue. Each backlog contains
5 Epics, 15 Features, 60 core Stories, 160 core Tasks, 45 Bugs, and 15
cross-cutting Stories or Tasks. The eShop placeholder image is supplied by the
future web application, not this dataset task.

## Project and Boards classroom setup

The PowerShell 7 scripts require Azure CLI, the Azure DevOps extension, an
authenticated account, and permission to create or modify the explicitly
selected project. They never accept or save a PAT. Preview without any Azure
CLI calls or output files:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/example -Project EXAMPLE -Scenario Both -DryRun
```

After confirming the intended organization and project, omit `-DryRun` and
specify `-CreateProject` for a **new** Agile project. A rerun without
`-CreateProject` is permitted automatically only for a project bearing the
matching scenario/run marker; use `-AllowExistingProject` only when explicitly
authorizing changes to another existing project. `Both` uses separate projects
named `<Project>-OrderOps` and `<Project>-eShop`, so their Sprint 5 backlogs
never mix. The initializer validates the committed datasets rather than
overwriting them. `-CreateProject` applies to both projects; if the first
succeeds and the second fails, inspect both before rerunning.

The setup creates teams, areas, six 14-day iterations, team mappings, and shared
queries. Sprint 5 starts on the provisioning day; active tasks receive eight
hours of remaining work. Work items are created serially in parent-first waves
(`-ThrottleLimit` is an upper bound, default 6). The output
`work-item-map.json` identifies the organization, project, project ID, scenario,
run ID, and seed-to-work-item IDs. For `Both`, maps are written separately
under `<OutputDir>\<Project>-OrderOps` and `<OutputDir>\<Project>-eShop`.
Git push and pipelines are not implemented at this stage;
`-SkipGitPush` and `-SkipPipelines` suppress their notices.
Running `02-Seed-WorkItems.ps1` directly also writes a scenario map to its
`-OutputDir`; use a different output directory for each project or standalone
scenario to avoid overwriting an earlier map. For the Windows MSI CLI, the
wrapper uses its bundled Python entry point to preserve arguments. Other `.cmd`
shims fail closed on shell metacharacters rather than interpolating them; use
the MSI CLI or an executable entry point when such characters are needed.
The wrapper permits `repos pr policy queue` without `--project` only after a
project-targeted lookup confirms the PR ID belongs to the selected project. It
does not retry the queue operation or permit arbitrary projectless commands.

If provisioning is interrupted after project creation, rerun without
`-CreateProject`. Existing exact seed tags are reconciled before reuse. An
ambiguous create response with no matching item stops rather than blindly
reposting; check the project and rerun after it is visible. Never delete or
repurpose a project merely to repeat the demo.

Run offline automation tests with:

```powershell
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\AzDoAutomation.Core.Tests.ps1 -PassThru"
```
