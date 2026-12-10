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

## Azure Pipelines classroom walkthrough

These paths are relative to the exported class-repository root. Register the YAML files under
`azure-pipelines\` as Azure Pipelines; name `01-ci-build-test.yml` **`01-ci-build-test`** exactly.
Authorize the `ciBuild` pipeline resource for the CD pipelines. Select a successful `01` run in
the resource picker: its `drop` contains one ZIP and a manifest with version, full source SHA, and
ZIP SHA-256. `03`, `03b`, and `04` clean only that drop before each download and validate the
selected artifact; they do not rebuild it.

All Linux pipelines default to `AZ400-SelfHosted-Sandbox` with an `Agent.OS=Linux` demand.
`agentPool: Hosted` explicitly selects `ubuntu-latest` and requires hosted parallelism.
`01b` can instead select a Windows agent with `OS_CARRIER=WindowsSandbox`. It displays only an
allowlist of registered capabilities; the job identity needs agent-pool View permission to read
them. If that lookup is denied, it reports the limitation and the scheduler's matched demands.
Prepare .NET 10, PowerShell 7, Azure CLI and the required network/RBAC access on the selected agent.

| Pipeline | Classroom action |
| --- | --- |
| `01-ci-build-test` | Build/test once and publish the versioned ZIP and manifest. |
| `01b-ci-selfhosted-agent-demo` | Inspect Linux or WindowsSandbox routing and run tests. |
| `02-ci-container-acr` | Build, scan and record an immutable image tag and digest. |
| `03-cd-multistage-slots` | Deploy staging, approve production, swap or manually roll back. |
| `03b-cd-blue-green-swap` | Probe production during a swap or swap-back. |
| `04-cd-canary-progressive` | Deploy canary, route 10% then 50%, or clear routing. |
| `04b-cd-feature-flags-ring` | Snapshot, change, promote and restore feature flags. |
| `04c-cd-ab-testing-experiment` | Generate stable experiment sessions and inspect the summary. |
| `05-cd-aks-deploy` | Deploy an image digest or restore a recorded rollout revision. |
| `06-iac-terraform-bicep` | Validate; optionally plan and run Bicep what-if, never apply. |
| `07-sec-devsecops` | Scan dependencies and files with native Trivy. |
| `08-pkg-publish-artifacts` | Publish, optionally promote, and restore the pricing package. |
| `09-ci-test-bug-feedback` | Verify real failure telemetry, create a Bug and restore diagnostics. |

`01` and `02` accept `version=auto`, producing `1.1.<that pipeline's BuildId>`. To make an image
match a previously selected `01` ZIP, pass its manifest version explicitly to `02`: the two runs
have different BuildIds. Explicit versions use normalized `major.minor.patch[-prerelease]`;
leading-zero numeric identifiers and `+buildmetadata` are rejected because the application uses
informational-version metadata for the source SHA. Numeric components must fit a signed 32-bit
integer. If a component exceeds 65534, the numeric assembly/file version is `0.0.0.0` while the
requested informational version and SHA remain intact.

For `02`, `docker` on a self-hosted agent requires the registered `DOCKER_DAEMON=true` capability;
`acrBuild` uses ACR Tasks without a local daemon or `az acr login`. Grant the service connection
ACR Tasks, push/pull and repository metadata-update permissions as applicable. Native Trivy must
be able to authenticate and obtain its vulnerability database; preinstall a usable binary and
database/mirror for an offline class. Otherwise scanning fails rather than being skipped. After a
successful scan the pipeline locks and verifies both the SHA tag and digest against writes/deletes.
An `acrBuild` scan failure can leave an unverified, unlocked image in ACR: inspect it before cleanup
or retry. A competing tag change can leave a locked reference needing manual inspection. The
native filesystem scan in `07` also needs an available Trivy binary and vulnerability database.

For `03`, configure approval and branch-control checks on the `production` Environment in the
Azure DevOps UI; YAML does not create them. Keep `slot-rollback`, `blue-green`, and
`canary-rollback` unprotected or otherwise suitable for immediate recovery. Before `03b`, place the
selected candidate on staging and record the full baseline and candidate SHAs and the baseline
version. Set `expectedBaselineSha`, `expectedBaselineVersion`, and `expectedCandidateSha` for
`03b` and `04`; select the candidate's successful CI run, including for swap-back. Its manifest
provides the expected candidate version in every swap and routing job. The probe starts inside the
swap job after Environment checks; it and the canary histogram reject mismatched version/SHA pairs.
Before deploying the ZIP, `04` validates the baseline version and checks the production app's
version and SHA against the specified pair; a missing, placeholder, or mismatched baseline stops
the deployment. `04` failures automatically clear routing, while `action: rollback` clears it
manually; both verify sampled production-only responses. For `05`, record the existing AKS
deployment revision and baseline SHA before deploying the digest; rollback uses that revision and
verifies the baseline at `aksBaseUrl`. The agent needs `kubectl` for both actions and `kustomize` for
deploy.
For `06`, the default `validate` action does not compile the service-connection-dependent Plan stage;
only an explicitly selected `plan` compiles it, and PR runs still cannot execute it.

### Flag and experiment recovery

For `04b`, grant the service connection App Configuration data read/write access. Run `snapshot`
first and record its run ID; protect the `feature-flags` artifact as operational configuration.
The snapshot contains only the null-label `BulkDiscountCalculator`, `ExpressCheckoutUI`, and
`DarkLaunchRecommendations` keys. `toggle-banner` changes `BulkDiscountCalculator`, `promote-ring`
sets the `ExpressCheckoutUI` Beta/50/100 targeting ring, and `dark-launch` changes
`DarkLaunchRecommendations`. Run `restore` with `snapshotRunId` set to the snapshot run and the
default `snapshotPath`; the artifact is downloaded to that path. If using a custom path, arrange
the file at exactly that path on the agent. Use an exclusive classroom window: concurrent edits
are not merged, and a partial restore requires manual recovery from the snapshot.

For `04c`, record the previous production app settings, then manually set
`CheckoutExperiment__Enabled=true` and `CheckoutExperiment__RunId` to the chosen
`experimentRunId`; confirm `/api/experiments/summary` is enabled before the run. The pipeline
creates 200–1000 distinct cookie-backed sessions and checks each assignment twice. Allocation is
50/50 probabilistically, not an exact sample quota. It checks the SHA, version, and **evaluated**
flags for persona `alice`; this does not prove all flag definitions stayed unchanged. The summary
is per instance and can include earlier sessions. After ingestion, run query 8 in the published
`experiment-kql` artifact or `observability\kql-queries.kql`; the pipeline does not query live KQL.
Restore the two original app settings manually, including whether each was absent or slot-sticky.

### Failure-to-Bug prerequisites

For `09`, an administrator must preinstall approved Azure CLI `azure-devops` and `log-analytics`
extensions with `AZURE_EXTENSION_DIR=/opt/az400/azure-cli-extensions` on every eligible Linux agent.
Use a local filesystem: the agent must be able to read the directory but must not be able to write
its ancestors, the directory, or any of its contents, including through ACLs or privilege escalation.
None may be owned by the agent, even if currently read-only: an owner can change permissions.
No component or content may be a symbolic link. Do not allow concurrent changes during the job. The
agent needs `/usr/bin/test`, `/usr/bin/id`, and GNU `/usr/bin/find`; the pipeline checks direct write
access, ownership, and links before `AzureCLI@2` starts, but cannot detect privilege escalation or
concurrent changes. The reserved `.disabled-dev-sources` path under the extension directory must
not exist. Network filesystems are unsupported because their permission checks may not reflect
server-side access.
Verify from the agent account, before the class:

```sh
(
  set -e
  export AZURE_EXTENSION_DIR=/opt/az400/azure-cli-extensions
  export AZURE_EXTENSION_SYS_DIR="$AZURE_EXTENSION_DIR"
  export AZURE_EXTENSION_DEV_SOURCES="$AZURE_EXTENSION_DIR/.disabled-dev-sources"
  export AZURE_EXTENSION_USE_DYNAMIC_INSTALL=no
  pwsh -NoProfile -File ./scripts/Test-TrustedExtensionDirectory.ps1 -Path "$AZURE_EXTENSION_DIR"
  az extension show --name azure-devops --output table
  az extension show --name log-analytics --output table
)
```

`AzureCLI@2` uses an isolated `AZURE_CONFIG_DIR`; the task explicitly passes this extension
directory for both user and system extensions and disables development sources and dynamic
installation. Extensions installed only in the agent's default `~/.azure/cliextensions` are not
enough. A hosted agent must meet this trust boundary in each job, including preventing privilege
escalation, or use a prepared self-hosted agent. See the
[Azure CLI extension documentation](https://learn.microsoft.com/en-us/cli/azure/azure-cli-extensions-overview).
Grant the service connection access to the named web app and workspace,
and grant the project Build Service permission to create Bugs in the supplied Area Path and
`Sprint 5` Iteration Path. The production URL must belong to that app, and the workspace and
Application Insights resource ID must describe its real telemetry. In an exclusive window, the
helper records the prior diagnostics value and sticky status, enables it, sends 1–10 real HTTP 500s,
then waits for matching W3C trace evidence before creating a Bug. Delayed ingestion or sampling can
cause an explicit timeout; no Bug is created without the expected evidence. The helper uses a
10-minute workflow deadline and a separate 3-minute cleanup budget by default (maximum 15 and
5 minutes), within a 35-minute job timeout. Individual Azure CLI calls are bounded; HTTP deadlines
cover DNS, connection, headers, and the complete response body. Finally it restores and verifies the
original setting. If the agent is forcibly terminated or a remote
mutation times out, inspect and restore the recorded app setting and slot-sticky status manually:
a submitted remote operation may still finish after a client timeout. If Bug creation returned an
error, check Boards before retrying to avoid duplicates.

For `08`, authenticate to the project-scoped feed and grant the job token package promotion access.
The pipeline pushes to `@Local`, optionally promotes to `@Release`, then verifies an isolated
restore from the selected view and a package-mode build; it does **not** deploy an app. Promotion
cannot be reversed, and an existing package version is not silently replaced—use a new version.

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
| `scripts\Manage-DemoFeatureFlags.ps1` | Snapshot, change and restore the three supported flags |
| `scripts\Generate-AbExperimentTraffic.ps1` | Exercise distinct, stable A/B shopper sessions |
| `scripts\Invoke-DemoBugFeedback.ps1` | Correlate controlled failures to live evidence and a Boards Bug |

## Infrastructure variants

- `infra\bicep\` is the Azure-first M05 comparison.
- `infra\k8s\` is the container/AKS M02-M04 comparison.
- `workflows-github\` and `azure-pipelines\` are exported to class repositories and demonstrate the
  same build, release, security, IaC, package, and monitoring paths on the two platforms.
