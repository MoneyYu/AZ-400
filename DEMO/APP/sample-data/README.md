# Northwind OrderOps sample data

[繁體中文](README.zh-TW.md)

These fixtures are for classroom use only. Northwind Trading, customers,
contacts, street addresses, orders, and invoices are fictional. The inspection
images are illustrations, not test records. Do not contact the sample addresses
or use the data for payment, purchasing, or compliance.

| File | Schema |
| --- | --- |
| `seed-catalog.json` | 120 parts with stable `id` and `sku`, `name`, `category`, `description`, `unitPrice`, integer `stockOnHand`, `reorderPoint`, `leadTimeDays`, and `imageFile`. Stock is a snapshot, not calculated from order history. |
| `seed-orders.json` | 240 orders with `id`, ISO `orderDate` (`YYYY-MM-DD`), `customerName`, `status`, `contact` (`name`, `email`, `phone`), `shippingAddress` (`line1`, `city`, `state`, `postalCode`, `country`), `lineItems`, `subtotal`, `discount`, `tax`, `total`, and nullable `attachmentFile`. Each line has a catalog `sku`, integer `quantity`, `unitPrice`, and `lineTotal`. |
| `backlog-seed.json` | 2 Epics, 4 Features, and 10 Stories. Records have `type`, `id`, `title`, `description`, `parentId`, `labels`, `storyPoints`, `priority`, `acceptanceCriteria`, and repository-relative `linkedDemoPath`. Epics have no parent, Features link to Epics, and Stories link to Features. Only Stories have points. |

All amounts are decimal USD. `lineTotal = quantity × unitPrice`; the subtotal
is the sum of the lines. `discount` is a positive or zero dollar amount.
Illustrative tax is 8.25% of the discounted subtotal, rounded to the nearest
cent with midpoints rounded up. `total = subtotal − discount + tax`. Cancelled
orders retain their quoted amounts, not a receivable.

Resolve `.png` and non-null `attachmentFile` values by filename under
`attachments\`. Each invoice consolidates two delivered orders for the same
customer and sums their individually rounded totals. `catalog-placeholder.svg`
is an app-provided fallback; it is not an attachment.

To reset a classroom demo, load these versioned fixtures into a fresh demo store
and keep `attachments\` alongside them. Do not import them into a live store.

The first 12 catalog rows and 15 orders are the original canonical fixtures.
In the source repository, regenerate or validate the Northwind files locally
from the repository root with PowerShell 7:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -Scenario NorthwindOrderOps
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -Scenario NorthwindOrderOps -ValidateOnly
```

The default seed is `4002026`; generation overwrites the selected scenario's
fixtures, while `-ValidateOnly` only reads them and checks invoice and image
references. The generator and canonical
snapshots remain in the source repository; an exported class repository
contains the generated fixtures.
