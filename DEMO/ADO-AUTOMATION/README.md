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
