# Contoso eShop classroom demo

This .NET 10 solution includes the server-rendered Web storefront, an
independently runnable Public API, and the domain, pricing, experiment
allocation, and local or Azure Table-backed `IEshopStore` they share. It is
for classroom use: the admin and order pages and API have **no authentication**.
Do not expose it to untrusted networks or use real customer data.

The immutable JSON files under `sample-data` are the shared seed. Product edits,
new orders and reviews, and baskets are stored separately and merged with that
seed. The seed contains 120 products, 250 orders, and 300 reviews. The
Infrastructure project copies it to build and publish output.

## Run locally

From the repository root, restore and build as shown under Local validation.
In each of two PowerShell windows, set the same data and state directories,
then run one host:

```powershell
$env:EShop__DataPath = (Resolve-Path .\DEMO\ESHOP).Path
$env:EShop__StateDataPath = Join-Path $env:EShop__DataPath 'App_Data'

# Window 1: storefront, API, and experiment dashboard
dotnet run --project .\DEMO\ESHOP\src\Contoso.eShop.Web\Contoso.eShop.Web.csproj -c Release --no-build -- --urls http://127.0.0.1:5210

# Window 2: independent, read-only Public API host
dotnet run --project .\DEMO\ESHOP\src\Contoso.eShop.PublicApi\Contoso.eShop.PublicApi.csproj -c Release --no-build -- --urls http://127.0.0.1:5211
```

Open the storefront at `http://127.0.0.1:5210/Catalog`. The Public API exposes
`/api/catalog`, `/api/catalog/{sku}`, `/api/brands`, `/api/types`,
`/api/orders`, `/api/orders/{id}`, `/api/reviews/{sku}`, and
`/api/experiments/summary`. Catalog and orders responses include
`X-Total-Count`, `X-Page`, `X-Page-Size`, and `X-Total-Pages`; catalog accepts
`query`, `brand`, `category`, `page`, and `pageSize`. Both hosts expose
`/api/info`, `/openapi/v1.json`, `/health/live`, `/health/ready`, and
`/health`. Readiness checks seed data and a nonempty catalog; it also checks
local state-directory writability or Azure Table reachability, as applicable.

Local writers using the same state directory coordinate through a lock file.
Use Azure storage for multi-node deployments; local locking depends on all
writers cooperating and on the shared filesystem's locking semantics.

## Classroom flows

- Catalog pages contain 24 products; product reviews contain 10 per page.
  Prices and totals are USD and use `en-US` formatting.
  Add products to the visitor's private cookie-backed basket and use
  `FREESHIP10` for the Core pricing rule's 10% discount. Despite its name,
  this code alone does not waive shipping. `FreeShippingBanner` enables free
  shipping at $150 after discounts; otherwise shipping is $12. Enabling
  `FlashSaleDiscount` applies the same 10% discount automatically; it does not
  stack with the promo code.
- With `CheckoutExperiment:Enabled=false` (default), the
  `CheckoutV2Experiment` flag selects express checkout; the default local
  targeting enables it for `beta`. Otherwise checkout is classic and has a
  shipping step followed by review. When the experiment is enabled, the Core
  allocator assigns each visitor to Variant A (classic) or B (express) using
  the run ID and protected visitor ID. A changed basket or quote requires
  starting checkout again. A valid submitted ticket can be retried without
  creating another order, even on another worker; the same contents at a new
  basket revision can be purchased separately. Only the purchased revision is
  cleared. Azure commits the order and purchase marker together, then clears
  the basket conditionally; a retry completes a pending clear if necessary.
  Tickets expire after two hours. Existing pre-upgrade checkout forms are
  invalidated; drain old Web workers. For Azure, also follow the rollout steps
  below before enabling writes.
- If an Azure basket write has an uncertain outcome after a conflict, the
  app returns HTTP 409 instead of repeating it. Check the basket before retrying.
- `/Experiments` shows flag values for the selected persona and the live,
  per-process experiment summary. Preview links `?variant=A` and `?variant=B`
  are excluded from impression and conversion metrics, including subsequent
  form submissions. **Placing a preview order still writes an order.** Summary
  data resets on restart and is not shared with a separate Public API process.
- The Q4 Release Announcement is always visible. When
  `DarkLaunchSimilarItems` is enabled, product details compute shadow
  candidates and emit telemetry without rendering recommendations.

The local feature definitions are in
`src\Contoso.eShop.Web\featureflags.local.json` and reload when edited.
They default to off except for the targeted `beta` checkout behavior. The
`/api/info` snapshot reflects the current persona.

## Composition and configuration

An application using the standard .NET host can register the store with:

```csharp
using Contoso.eShop.Infrastructure;

builder.Services.AddEshopInfrastructure(builder.Configuration, builder.Environment);
```

| Configuration key | Meaning |
| --- | --- |
| `EShop:DataPath` | Optional data root containing `sample-data`. Without it, the content root and then the output directory are searched. A configured root without all three seed files fails explicitly. |
| `EShop:StateDataPath` | Optional directory for local mutable state. Defaults to `App_Data` under the configured data root, or under the content root when no data root is configured. Relative paths resolve from the content root. |
| `EShop:Storage:ConnectionString` | Selects Azure Table storage when nonblank; otherwise the local JSON store is used. Supply secrets through the host's secret configuration, not committed files. |
| `EShop:FeatureFlagsFile` | Optional path to another local flag JSON file. Relative paths resolve from the host content root; a configured missing file fails explicitly. |
| `FeatureFlags:<name>` | Boolean value for `FreeShippingBanner`, `FlashSaleDiscount`, `CheckoutV2Experiment`, or `DarkLaunchSimilarItems`. The optional `FeatureTargets:<name>` list enables a flag for named personas. |
| `CheckoutExperiment:Enabled`, `CheckoutExperiment:RunId` | Turn on the 50/50 experiment and set its run ID (default `checkout-q4-demo`). |
| `Diagnostics:EnableSimulation` | Defaults to `false`. When `true`, GET or POST `/api/diagnostics/simulate` accepts `fault=http500`, `delayMs` (0–5000), and `statusCode` (200–599). Leave disabled outside a controlled demo. |
| `App:SlotRole`, `App:CommitSha` | Optional deployment labels for `/api/info`, the footer, and telemetry. A build-stamped Git SHA takes precedence over `App:CommitSha`. |
| `Telemetry:ConsoleExporter`, `APPLICATIONINSIGHTS_CONNECTION_STRING` | Optional console or Azure Monitor OpenTelemetry export. With neither set, no remote exporter is configured. |

With the standard environment-variable configuration provider, use double
underscores, for example `EShop__StateDataPath` and
`EShop__Storage__ConnectionString`.

The local store writes `eshop-state.json` atomically and rejects malformed or
duplicate state, including review IDs already present in the seed, instead of
overwriting it. Order, purchase marker, and matching basket clear are committed
together. `.eshop-state.lock`
coordinates cooperating processes using the same state directory; do not
remove it while a writer is running. On Unix its locking is advisory.
Preserve the purchase markers when backing up or restoring state.

Replacement uses a same-directory backup. On failure, any
`.eshop-state-*.bak` and `.eshop-state-*.tmp` recovery files are retained;
the store attempts to restore the previous file. If the primary file is
missing and recovery files remain, the store fails rather than returning
seed-only data. Stop all hosts, preserve the recovery files, and restore a
verified backup as `eshop-state.json`; a staged `.tmp` can contain an
unconfirmed or incomplete write. Restart and verify the data before removing
recovery files. To intentionally start fresh, first back up and move both the
invalid state file and any recovery files out of the state directory.

The Web host stores ASP.NET Core Data Protection keys under the local state
directory's `keys` subdirectory. With Azure storage configured it creates the
`eshop-dataprotection` Blob container if needed and shares `keys.xml` there;
the supplied connection must permit Blob access as well as Table access. These
classroom keys are not additionally encrypted by the app: restrict access to
the directory or container and configure appropriate key encryption for a
production design. Losing the key ring invalidates existing visitor cookies
and in-progress checkout forms.

The Azure store creates `products`, `orders`, `reviews`, and `baskets` tables
on demand. Order sequences continue globally across years from the seed and
stop with an explicit error after `9999`; Azure reserves a sequence atomically
when concurrent writers add orders. If an SDK retry reports an existing entity
after a committed response was lost, a per-call token identifies the original
order instead of creating another. Direct `AddOrderAsync` calls do not
deduplicate caller-initiated retries; checkout uses `PlaceOrderOnceAsync` with
a stable purchase key instead. Leave a new review's ID empty to generate a GUID. Azure
cannot guarantee rejection of simultaneous caller-supplied duplicate review IDs
for different product partitions.

### Azure order-reader rollout and rollback

The `orders` partition contains both `sequence-*` order rows and `purchase-*`
markers. This release's reader ignores markers in both Web and PublicApi.
The `71dece2` reader attempts to deserialize every row as an order and fails
after a marker appears.

1. Pause and drain checkout writes, including `POST /Checkout/Place` at every
   Web ingress and any direct `PlaceOrderOnceAsync` callers. There is no
   built-in switch to disable marker writes; keep writes paused throughout
   deployment.
2. Deploy the marker-aware readers from Task 3B fix round 2 or later to **all
   Web and PublicApi instances**. Verify `/api/info`, `/health/ready`, and
   `/api/orders` on each instance without placing a test order.
3. Only after every reader is updated, resume checkout writes. Start checkout
   again for any pre-upgrade forms.

The minimum supported rollback version for either host is **Task 3B fix round
2** (commit `fix(eshop): preserve state during replacement failure`) or later;
do not roll back to an earlier release while purchase markers may exist.
Restoring an older marker-free snapshot can discard newer orders and is not a
routine rollback.

`Contoso.eShop.Core` is independently packable and has no Azure dependencies.
Web and Infrastructure currently use project references. The
`UseNuGetCorePackage` property is reserved for a later package-mode consumer;
it does not yet switch these references.

Custom OpenTelemetry instruments include `eshop.experiment.impression`,
`eshop.experiment.conversion`, `eshop.order.value`, and
`eshop.experiment.checkout_duration_ms`; measurements carry the experiment,
variant, pseudonymous session, slot, version, and Git SHA tags. Treat session
tags as high-cardinality telemetry and restrict access accordingly.

## Local validation

From the repository root, using the NuGet source approved for the machine:

```powershell
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source <approved-nuget-source>
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
dotnet pack .\DEMO\ESHOP\src\Contoso.eShop.Core\Contoso.eShop.Core.csproj -c Release --no-build -o .\DEMO\ESHOP\dist\nupkg
```

The tests do not require a live Azure account.
