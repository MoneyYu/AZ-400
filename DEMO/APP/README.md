# Northwind OrderOps

> English is the primary version. [Traditional Chinese](README.zh-TW.md)

Northwind OrderOps is the active, self-contained demo application for the AZ-400 course. It models
a fictional B2B industrial-parts business and gives one coherent scenario for work tracking, Git,
CI/CD, release strategies, IaC, security checks, package management, and continuous feedback.

## What the demo includes

- a .NET 10 MVC and REST application;
- a separately packable `Northwind.Pricing` NuGet project;
- 120 products and 240 sample orders, including the original 12 products and 15 orders;
- three fictional invoice PDFs and three inspection PNGs;
- local-file mode for quick classroom use;
- Azure Table/Blob, App Configuration, Key Vault, and Application Insights integrations;
- real `BulkDiscountCalculator`, `ExpressCheckoutUI`, and `DarkLaunchRecommendations` flags;
- a no-login Demo Persona switcher (`alice`, `bob`, `beta`) for targeting demonstrations;
- production, staging, and canary App Service workflows;
- equivalent GitHub Actions and Azure Pipelines examples.

## Quick start

First move to the demo root. In `MoneyYu/AZ-400`:

```powershell
Set-Location .\DEMO\APP
```

In an exported class repository, simply stay at its root. Then:

```powershell
dotnet restore .\Northwind.OrderOps.sln
dotnet build .\Northwind.OrderOps.sln -c Release --no-restore
dotnet test .\Northwind.OrderOps.sln -c Release --no-build
dotnet run --project .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj
```

Local mode is the default. Seed data comes from `sample-data\`, while orders and uploads created
during the session are written under `DEMO\APP\App_Data\`.

Open the launch URL shown by `dotnet run`, then verify:

- `/` for the dashboard;
- `/Catalog` for the 120-product catalog;
- `/Orders` for sample and newly created orders;
- `/Attachments` for invoice/inspection previews;
- `/Flags` for live flag state;
- `/KeyVault` for demo-secret metadata;
- `/health/live` and `/health/ready`;
- `/api/info` for version, commit SHA, slot, storage mode, pricing source, persona, and flags.

## Demonstrate feature flags

The local app reloads `featureflags.local.json` when it changes.

```json
{
  "feature_management": {
    "feature_flags": [
      { "id": "BulkDiscountCalculator", "enabled": false }
    ]
  }
}
```

Set `BulkDiscountCalculator` to `true`, refresh an order form, and use at least 10 units of one SKU
to show the pricing change. Use the Demo Persona switcher to show the 50% targeting behavior of
`ExpressCheckoutUI`:

| Persona | Expected express UI |
| --- | --- |
| `alice` | on |
| `bob` | off |
| `beta` | on (Beta group) |

`DarkLaunchRecommendations` records recommendation work and metrics without changing the visible
checkout page.

## Pagination and checkout experiment

The catalog and order-book pages show 24 and 25 matches per page, respectively. Their `page` and
`pageSize` query parameters preserve the active filters; the maximum sizes are 96 and 100. The
corresponding `/api/catalog` and `/api/orders` endpoints stay unpaged when `page` is omitted.
`/api/orders?take=2` still returns two orders with `X-Total-Count: 2`. With `page` present, `take`
is ignored and `X-Page`, `X-Page-Size`, `X-Total-Pages`, and `X-Total-Count` describe the filtered
result. An empty result has page 1 of 1.

The checkout experiment is **off by default**; normal checkout then follows `ExpressCheckoutUI`
exactly as in the flag demonstration. To enable a run locally, set these before starting the app:

```powershell
$env:CheckoutExperiment__Enabled = 'true'
$env:CheckoutExperiment__RunId = 'q4-demo-01'
dotnet run --project .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj
```

The app assigns each browser session to Classic or Express using a protected, random first-party
session token and the run ID; this assignment is independent of the selected Demo Persona. Open
`/Flags` or `/api/experiments/summary` to compare distinct impressions, conversions, conversion
rate (a 0–1 fraction in the API), average order value, and available durations. Only the first
successful order per session and run is counted. A direct order without a prior checkout-page
impression is not attributed to the experiment.

Use `/orders/new?variant=A` for a Classic trainer preview and `?variant=B` for Express. Preview
traffic is excluded from experiment measurements, even through review and place, but submitting the
form **does create a real demo order** and still emits the ordinary order/traffic metrics. Persona
switching, Start over, and the checkout/reorder links on the resulting order details preserve the
preview; navigating to checkout without `variant` exits it. During an active experiment, Reorder
copies the source quantities into either checkout variant; viewing order details alone is not an
experiment impression.
The summary is in memory **per app instance**: it resets on restart and is not shared between
instances or slots, so a conversion routed to a different instance may not be attributed.
`startedAtUtc` is when that instance first observed the run, including through the summary page. The
experiment metrics include a pseudonymous `session_id` and therefore create high-cardinality
telemetry; use them for this classroom demonstration, not as a production identity or reporting
store. See `observability\kql-queries.kql` for the slot and A/B comparisons.
The canary query weights sampled requests by `itemCount`. The A/B query includes only sessions with
an impression in its time window and attributes each to the build of its first in-window impression.

To return to flag-only behavior, stop the app, remove the two environment variables from that shell,
and restart:

```powershell
Remove-Item Env:\CheckoutExperiment__Enabled, Env:\CheckoutExperiment__RunId
```

## Demonstrate package consumption

The default application uses a project reference:

```powershell
dotnet build .\Northwind.OrderOps.sln -c Release
```

To demonstrate GitHub Packages or Azure Artifacts, publish `Northwind.Pricing` with the matching
workflow, then restore/build with the same properties on every command:

```powershell
dotnet restore .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj `
  -p:UseNuGetPricingPackage=true `
  -p:PricingPackageVersion=1.1.0

dotnet build .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj `
  -c Release --no-restore `
  -p:UseNuGetPricingPackage=true `
  -p:PricingPackageVersion=1.1.0
```

The feed URL and authentication come from a class-specific NuGet config generated by
`Build-DeployPackage.ps1`, GitHub Actions, or `NuGetAuthenticate@1`.

## Build deployment ZIPs

```powershell
.\scripts\Build-DeployPackage.ps1 `
  -Version 1.0.0 `
  -CommitSha baseline-sha

.\scripts\Build-DeployPackage.ps1 `
  -Version 1.1.0 `
  -CommitSha candidate-sha
```

The outputs are written to `dist\` with the publish directory at the ZIP root so Linux App Service
can deploy them with Run From Package.

## Export a clean class repository

```powershell
.\scripts\Export-ClassDemoRepo.ps1 `
  -Destination C:\Temp\AZ400-ClassDemo
```

The export:

- maps `workflows-github\` to `.github\workflows\`;
- maps `github-meta\` to `.github\`;
- moves the remaining `DEMO\APP\` content to the class-repo root;
- includes the active `TERRAFORM\` stack;
- excludes `legacy\`, `bin\`, `obj\`, `dist\`, `App_Data\`, Terraform state, and `*.tfvars`.

After export, configure the class repository variables and service connections described by each
pipeline. Do not copy the instructor's real subscription, tenant, registry, or feed identifiers into
the public reference repository.

## Azure backup environment

When using the class export, use its root `TERRAFORM\` directory. In `MoneyYu/AZ-400`, use
`..\..\TERRAFORM\` because these commands start in `DEMO\APP`.

```powershell
$terraformRoot = if (Test-Path .\TERRAFORM) { '.\TERRAFORM' } else { '..\..\TERRAFORM' }
az login
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()
terraform -chdir=$terraformRoot init -backend=false
terraform -chdir=$terraformRoot validate
terraform -chdir=$terraformRoot plan -var group_postfix=1208
```

Apply, destroy, and all data-generation steps are state-changing cloud operations and must be run
only for the explicitly selected class subscription/resource group.

See `docs\demo-environment.md` in an exported class repository, or
[`docs\demo-environment.md`](..\..\docs\demo-environment.md) in `MoneyYu/AZ-400`, for the M01-M08
live walkthrough.

## Main classroom scripts

| Script | Purpose |
| --- | --- |
| `scripts\Seed-GitHubBacklog.ps1` | Create Issues and GitHub Projects V2 items from `sample-data\backlog-seed.json` |
| `scripts\Seed-AzDoBacklog.ps1` | Create Azure Boards Epic → Feature → Story → Task hierarchy |
| `scripts\Generate-DemoData.ps1` | Drive real requests, orders, and attachments; optionally simulate faults |
| `scripts\Invoke-DemoTraffic.ps1` | Continuously report response slot/version/SHA and zero-downtime error rate |
| `scripts\Build-DeployPackage.ps1` | Restore/test/publish/create App Service ZIP |
| `scripts\Deploy-WebAppSlot.ps1` | Deploy and semantically verify production or a named slot |

## Infrastructure variants

- `infra\bicep\` is the Azure-first M05 comparison.
- `infra\k8s\` is the container/AKS M02-M04 comparison.
- `workflows-github\` and `azure-pipelines\` are exported to class repositories and demonstrate the
  same build, release, security, IaC, package, and monitoring paths on the two platforms.
