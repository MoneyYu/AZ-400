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
Web and Infrastructure use project references by default. Package mode switches
both to the requested Core package and stamps `/api/info` with `pricingSource =
NuGet package`; the package builder uses an isolated NuGet cache.

Custom OpenTelemetry instruments include `eshop.experiment.impression`,
`eshop.experiment.conversion`, `eshop.order.value`, and
`eshop.experiment.checkout_duration_ms`; measurements carry the experiment,
variant, pseudonymous session, slot, version, and Git SHA tags. Treat session
tags as high-cardinality telemetry and restrict access accordingly.

## Delivery, export, and recovery

These are classroom assets, not a production security baseline. The Web app,
including administration, orders, and diagnostics when enabled, has **no
authentication**. Restrict network access, use fictional data, and protect the
storage connection, Data Protection key ring, and pipeline artifacts. Azure
resources incur charges. Do not run deployment, traffic, or cleanup commands
without separate authorization for the subscription, resource group, and app.

### Export and package

From the repository root, choose an empty destination outside the eShop source
tree:

```powershell
$destination = '<empty-class-repository-directory>'
.\DEMO\ESHOP\scripts\Export-EShopDemoRepo.ps1 -Destination $destination
```

The export is a flat, independent tree with seed data and pipelines; build
outputs (including compiled Bicep JSON) and mutable state are excluded, while
parameter JSON is retained. Source and destination paths must not contain
symbolic links or reparse points. Initialize and commit the exported
directory as its own Git repository before connecting it to Azure DevOps.
The YAML paths below assume that flat repository is the checkout root, not the
course repository root.

Build a ZIP from a clean checkout, using the machine's approved NuGet source:

```powershell
$sha = '<full-40-character-commit-sha>'
$source = '<approved-nuget-source>'
.\DEMO\ESHOP\scripts\Build-DeployPackage.ps1 -Version 1.1.0 -CommitSha $sha -Configuration Release -RestoreSource $source
```

The ZIP `dist\contoso-eshop-1.1.0.zip` has publish files at its root;
`dist\package-manifest.json` records version, SHA, timestamp, and Core source.
For package mode add `-UseNuGetCorePackage -CorePackageVersion 1.1.0` and,
for an existing feed, `-CorePackageFeed <feed-url>`. Without that feed argument
the script packs Core into its own isolated local feed. Authenticate to a
private feed before invoking the script; do not put credentials in the URL.
The exact Core version comes from that feed; other dependencies use
`-RestoreSource` or the configured NuGet sources. Pipeline 08 defaults to the
base feed for dependencies, which must provide them through its upstreams, or
accepts an approved `dependencySource`.

Unless `-SkipTests` is specified, package mode runs the extracted ZIP on a
local loopback port and verifies the shipped Core hash, application identity,
and a promo-price scenario. The manifest records this evidence in
`packageModeTest`; with `-SkipTests`, its status is `skipped`.

### Azure resources and slots

`infra\bicep\main.bicep` targets a subscription and creates the dedicated
`AZ400-ESHOP-<postfix>` resource group, Linux App Service with staging/canary,
Storage, App Configuration, ACR, and monitoring. `enableAks` defaults to false;
ACR is created either way. The generated storage connection is an app setting,
not an output. Redeploying the template replaces the managed app-settings
collection and reasserts defaults, including disabled experiments; preserve
any separately managed settings before reapplying. After confirming the exact subscription, postfix, region,
permissions, and cost boundary, an authorized operator can review and deploy:

```powershell
$subscription = '<subscription-id>'
$location = '<azure-region>'
$postfix = '<unique-class-postfix>'
az deployment sub what-if --subscription $subscription --location $location --template-file .\DEMO\ESHOP\infra\bicep\main.bicep --parameters "groupPostfix=$postfix"
# Only after separate deployment approval:
az deployment sub create --subscription $subscription --location $location --template-file .\DEMO\ESHOP\infra\bicep\main.bicep --parameters "groupPostfix=$postfix"
```

Deploy the ZIP to the selected slot with `scripts\Deploy-WebAppSlot.ps1`, passing
`-ResourceGroup`, `-WebAppName`, `-Slot staging`, `-PackagePath`,
`-ExpectedVersion`, and `-ExpectedSha`; omit `-Slot` for a deliberately approved
initial production deployment. Verify `/health/ready` and `/api/info` on each
slot. Follow **Azure order-reader rollout and rollback** above before allowing
writes or swapping, and record a compatible baseline version/SHA for recovery.

The App Service identities need App Configuration Data Reader; allow time for
RBAC propagation. App Service resolves the scalar `FeatureFlags:*` and
`FeatureTargets:CheckoutV2Experiment:0` references into environment variables.
These are platform references, not an in-process live-refresh provider: restart
the affected site/slot to fetch changes, then check `/api/info`. Unresolved
references or readiness failures require checking identity, access, and settings
before retrying. Other slots share the store and can pick up changed values
later; coordinate them explicitly. See
https://learn.microsoft.com/en-us/azure/app-service/app-service-configuration-references.

### Azure Pipelines

Create pipelines in the exported repository from `azure-pipelines\`. Name the
CI pipeline `01-ci-build-test` so the CD pipeline resources resolve. The
default pool is `AZ400-SelfHosted-Sandbox`; choose `Hosted` or configure the
documented Linux/Windows capabilities, approved feeds, native Trivy, service
connection, and environment checks for the chosen demos.

| Pipeline | Action and recovery |
| --- | --- |
| `01`, `01b`, `02` | Build/test one SHA-stamped ZIP, inspect agent capabilities, or build/scan an image by digest. |
| `03`, `03b` | Deploy the selected CI artifact to staging, approve/swap, or probe a swap/swap-back in the same job. Configure `production` approval checks and an unprotected `slot-rollback` recovery environment. |
| `04` | Verify the baseline version/SHA, deploy the exact CI ZIP to canary, route 10% then 50%, and clear routing on failure. Keep `canary-rollback` ungated. |
| `04b` | Publish a snapshot before changing the shared scalar flags. Toggle the banner or dark launch, or select `Beta`, `All`, or `Off` for checkout. Restore with the **prior** `snapshotRunId`; keep its artifact. |
| `04c` | Generate at least 200 real visitor sessions and show `/api/experiments/summary`. Enable `CheckoutExperiment__Enabled` and set `CheckoutExperiment__RunId` first; restore the previous settings afterward. |
| `05`, `06`, `07` | Roll out/undo an immutable AKS image, Bicep build/authorized what-if, or scan dependencies and files. |
| `08`, `09` | Publish/promote Core and prove isolated feed restore, or temporarily enable diagnostics, verify telemetry, create a Boards Bug, and restore diagnostics. |

For pipeline `02`, set `restoreSource` to a credential-free NuGet URL approved
for the machine actually building the image: the Docker daemon for `docker`,
or ACR for `acrBuild`. `auto` uses the image SDK's default sources and is safe
only where those sources are approved. For direct `docker build`, supply
`--build-arg RESTORE_SOURCE=<approved-nuget-url>`. Build arguments are not
secrets; never include credentials, tokens, query strings, or fragments.
Authenticated feeds require a separate secure build credential mechanism, which
this example does not provide.

`04b` rings are named-persona targeting, **not percentage rollout**: Beta
targets `beta`, All sets the global flag, and Off uses a non-persona target.
Off assumes no additional `FeatureTargets:CheckoutV2Experiment` entries are
provided by other configuration sources.
The measured checkout experiment is separate and overrides this flag's variant
selection when enabled. Flag operations are not atomic across keys and do not
lock out other writers; use an exclusive demo window. On a partial failure,
restore the published snapshot and restart the intended slot. A stale snapshot
is rejected before a new change; an explicit restore can overwrite newer
changes, so confirm the store and snapshot first.

### Traffic and Kubernetes

Use only a disposable, approved target. The following commands actually create
baskets, reviews, and/or orders; `-SimulateFault` additionally requests an
intentional HTTP 500 and requires `Diagnostics:EnableSimulation=true`.

```powershell
$base = '<approved-demo-https-origin>'
.\DEMO\ESHOP\scripts\Invoke-DemoTraffic.ps1 -BaseUrl $base -MaxRequests 25 -FailUnderPercent 100
.\DEMO\ESHOP\scripts\Generate-DemoData.ps1 -BaseUrl $base -Rounds 3
.\DEMO\ESHOP\scripts\Generate-TrafficAndExperiments.ps1 -BaseUrl $base -Sessions 200 -CompleteEvery 5 -ExpectedRunId '<enabled-run-id>'
```

The experiment uses the application's 50/50 hash allocation; a finite sample
need not contain exactly 100 sessions per variant. Each completion is a real
synthetic order, not an inferred conversion; do not treat generated conversion
rates as customer evidence. Summaries are process-local, reset on restart, and
are not shared with Public API. Use one Web instance and no canary routing for
a complete classroom summary, or expect partial counts across instances.

For AKS, the non-root .NET 10 image listens on port 8080. Replace the deliberately
invalid image placeholder with a verified `registry/repository@sha256:<digest>`
in a copy of `infra\k8s` before applying; bootstrap an initial deployment and
record its revision and baseline SHA before using pipeline `05`. Its Service is
`ClusterIP`, so provide a controlled ingress or port-forward for probes.
The image points `TMPDIR` at writable `App_Data` for .NET diagnostic sockets;
mount that directory when running with a read-only root filesystem.
Supply `EShop__Storage__ConnectionString`, `APPLICATIONINSIGHTS_CONNECTION_STRING`,
and any required flag/experiment environment variables through the optional
`contoso-eshop-config` Secret or an approved secret mechanism; App Configuration
is **not** automatically loaded in Kubernetes. Two local `emptyDir` replicas
have separate mutable state and key rings: use shared Azure Table/Blob storage
for meaningful multi-replica traffic. If rollout fails, use the recorded
revision with `kubectl rollout undo`, then verify rollout status and `/api/info`;
never roll back to an incompatible order reader.

## Local validation

From the repository root, using the NuGet source approved for the machine:

```powershell
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source <approved-nuget-source>
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
dotnet pack .\DEMO\ESHOP\src\Contoso.eShop.Core\Contoso.eShop.Core.csproj -c Release --no-build -o .\DEMO\ESHOP\dist\nupkg
az bicep build --file .\DEMO\ESHOP\infra\bicep\main.bicep --stdout | Out-Null
Invoke-Pester -Script .\DEMO\ESHOP\tests\PipelineContract.Tests.ps1
```

The tests do not require a live Azure account.
