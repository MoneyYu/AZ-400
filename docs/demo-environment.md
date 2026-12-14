---
tags: AZ-400, Trainer, Demo
---

# AZ-400 Demo Environment

> **Trainer-only.** This document is the primary English version.
> [Traditional Chinese](demo-environment.zh-TW.md)
>
> **Dual-track classroom guide:** Use the [end-to-end walkthrough](e2e-demo-walkthrough.md)
> ([Traditional Chinese](e2e-demo-walkthrough.zh-TW.md)) for Track A Northwind OrderOps and
> [Track B Contoso eShop](../DEMO/ESHOP/). It uses
> [`DEMO\ADO-AUTOMATION\`](../DEMO/ADO-AUTOMATION/) for 300-item Azure DevOps provisioning and
> the `wslc`-first self-hosted sandbox agent kit. This runbook remains the Track A operational
> reference.

## Purpose

Northwind OrderOps is the active, end-to-end AZ-400 demonstration application. It gives the trainer
one coherent business scenario for all eight Learning Paths: a fictional industrial-parts company
that manages a product catalog, customer orders, invoices, and inspection images.

The demo is designed around visible classroom evidence:

- a real backlog that links work items, pull requests, builds, packages, deployments, and feedback;
- two deployable application revisions (`v1.0.0` baseline and `v1.1.0` candidate);
- real catalog, order, invoice, and inspection-image data;
- GitHub Actions and Azure Pipelines examples for the same workflow;
- production, staging, and canary App Service slots;
- live feature flags, traffic routing, package promotion, telemetry, dashboards, and alerts.

The application remains intentionally self-contained so the complete demo can be exported into a
clean class repository with `DEMO\APP\scripts\Export-ClassDemoRepo.ps1`.

Path convention: examples in this runbook start from the course `AZ-400` repository root. In an
exported class repository, replace `DEMO\APP\` with `.\` (for example, use
`.\scripts\Generate-DemoData.ps1`) and continue using the class repository's root `TERRAFORM\`.

## Demo architecture

For the Azure DevOps/CD overview from Boards through CI, package publication, deployment, and
feedback, follow the [dual-track end-to-end walkthrough](e2e-demo-walkthrough.md). Its
[`DEMO\ADO-AUTOMATION\`](../DEMO/ADO-AUTOMATION/) toolkit provisions the 300-item classroom backlog
and `wslc`-first self-hosted sandbox agent environment, while
[`DEMO\ESHOP\`](../DEMO/ESHOP/) supplies the Contoso eShop Track B application.

```mermaid
flowchart LR
    P[GitHub Projects / Azure Boards] --> G[Git branch and pull request]
    G --> CI[GitHub Actions / Azure Pipelines]
    CI --> PKG[GitHub Packages / Azure Artifacts]
    CI --> ZIP[Immutable app ZIP]
    CI --> IMG[Container image]
    ZIP --> STG[staging slot]
    ZIP --> CAN[canary slot]
    ZIP --> PRD[production slot]
    IMG --> AKS[Optional AKS demo]

    STG --> SWAP[Blue-green swap]
    CAN --> ROUTE[10% / 50% canary routing]
    PRD --> WEB[Northwind OrderOps UI and APIs]
    ROUTE --> WEB
    SWAP --> WEB

    WEB --> TABLE[Azure Table Storage]
    WEB --> BLOB[Azure Blob Storage]
    WEB --> CFG[Azure App Configuration]
    WEB --> KV[Key Vault]
    WEB --> AI[Application Insights / Log Analytics]
    AI --> ALERT[Azure Monitor alerts and KQL]
    ALERT --> P
```

## Why Northwind OrderOps instead of `SimpleWeb`

| Demo need | `SimpleWeb` limitation | Northwind OrderOps replacement |
| --- | --- | --- |
| Business realism | Welcome page, time, and host name | 120 industrial products, 240 sample orders, invoices, and inspection images |
| State and scale | Upload modifies `appsettings.json` at runtime | App-data records live in Table Storage and `App_Data\` local mode |
| Feature flags | Pipeline prints simulated success messages | Real App Configuration flags visibly change discounts and checkout UI |
| Observability | Configuration keys are inconsistent | OpenTelemetry metrics, traces, Application Map, Live Metrics, KQL, and alerts |
| Package management | No shared package project | `Northwind.Pricing` publishes to GitHub Packages and Azure Artifacts |
| Release patterns | Hard-coded endpoints and fragmented examples | One artifact flow supports slots, swap, canary routing, smoke tests, and rollback |
| IaC reliability | Older providers and `timestamp()`-based naming drift | `azurerm ~> 4.0` stack modeled after the AZ-104 reference `TERRAFORM\` layout |
| Work tracking | No seed backlog | GitHub Projects V2 and Azure Boards seed scripts |
| Zero downtime | Long-running script targets a personal URL | Parameterized traffic script reports slot/version/SHA and error rate |
| Clean repository | Historical and active demos are mixed | Old assets are preserved under root `legacy\`; active demo is `DEMO\APP\` |

## Realistic sample data

`DEMO\APP\sample-data\` is the single source of truth for the local application and the Terraform
data-plane scripts:

- `seed-catalog.json`: 120 industrial component SKUs with price, stock, and reorder information;
- `seed-orders.json`: 240 sample orders with line items, totals, customers, and attachments;
- `backlog-seed.json`: 2 Epics, 4 Features, and 10 Stories, including technical debt and a good first
  issue;
- `attachments\`: 3 fictional invoice PDFs and 3 product-inspection PNGs.

All names, customers, addresses, invoices, identifiers, and order data are fictional and intended
only for the classroom demonstration.
The first 12 products and 15 orders remain the original canonical fixtures. The offline
PowerShell 7 generator and read-only validation commands are documented in
`DEMO\APP\sample-data\README.md`.

## Deploying the backup environment

Use `TERRAFORM\` as the trainer backup/fallback. It follows the familiar shape used by
the AZ-104 reference `TERRAFORM\` layout.

```powershell
az login
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()
terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
terraform -chdir=TERRAFORM plan -var group_postfix=1208
terraform -chdir=TERRAFORM apply -var group_postfix=1208
```

Every taggable resource receives:

```hcl
default_tags = {
  environment     = local.group_name
  SecurityControl = "Ignore"
}
```

The active environment creates:

- one resource group (`AZ400-<postfix>`);
- Blob and Table Storage;
- App Configuration with real feature flags;
- Key Vault;
- Container Registry;
- App Service Plan and production/staging/canary slots;
- Log Analytics, Application Insights, diagnostic settings, alerts, and an action group;
- optional AKS when `enable_aks = true`.

Key-based authentication is supported because this is a course lab/demo environment. Managed
identity can still be used where it makes the teaching flow clearer.

## T-1 day ready check

1. Export a clean class repository with `DEMO\APP\scripts\Export-ClassDemoRepo.ps1`.
2. Create the GitHub and/or Azure DevOps backlog with the matching seed script.
3. Create the GitHub/Azure DevOps environments and configure the production approval and gate in
   the platform UI.
4. Prepare one completed green CI run, one published `Northwind.Pricing` package, and one open
   security/quality pull request.
5. Build a `v1.0.0` baseline ZIP and a `v1.1.0` candidate ZIP.
6. Deploy the baseline to production and the candidate to staging/canary.
7. Populate Application Insights:

   ```powershell
   $env:AZ400_RESOURCE_GROUP = "AZ400-<postfix>"
   $env:AZ400_APP_NAME = "<web-app>"
   $env:AZ400_DEMO_APP_PATH = (Resolve-Path .\DEMO\APP).Path
   pwsh -NoProfile -File .\TERRAFORM\scripts\03-warm-telemetry.ps1
   ```

   In an exported class repository, set `AZ400_DEMO_APP_PATH` to `(Get-Location).Path`.
8. Verify the following before class:
   - `/health/ready` returns `200` for all three slots;
   - `/api/info` shows the expected version and Git SHA;
   - the UI shows real products and orders;
   - both PDF and PNG attachments open correctly;
   - feature flags visibly change the UI after the configured refresh interval;
   - the canary and production responses have different version/SHA values.

## Module-by-module live demo

### M01 - Development for Enterprise DevOps

1. Open the seeded Q3 backlog and show the Epic → Feature → Story hierarchy.
2. From the class repository root, enable the demo hook once with
   `git config core.hooksPath DEMO\APP\githooks` (or `git config core.hooksPath githooks` after
   export).
3. Pick the technical-debt or good-first-issue item and create a branch.
4. Change a small pricing or UI string in the catalog.
5. Commit and let the sample `commit-msg` hook demonstrate work-item linking.
6. Open a pull request and show branch policy, required reviewer, and `CODEOWNERS`.
7. Compare merge commit, squash merge, and rebase using the resulting repository history.

**Visible proof:** a work item, a branch, a reviewed pull request, and a build linked to the same
change.

### M02 - Implement CI with Azure Pipelines and GitHub Actions

1. Push the M01 change.
2. Open `01-ci-build-test.yml` and show concurrency, caching, build, test, and artifact publication.
3. Open the test and coverage report.
4. Trigger the container workflow and show the commit-SHA image tag in ACR.
5. Show the corresponding other-platform YAML beside it, not as a replacement for the live run.

**Visible proof:** one immutable ZIP, test results, code coverage, and an ACR image tagged by Git SHA.

### M03 - Design and implement a release strategy

1. Start `03-cd-multistage-slots.yml`.
2. Deploy the same artifact to the staging slot.
3. Observe the semantic smoke test validate `/health/ready` and `/api/info`.
4. Show the production `deployment` job waiting at the Environment approval and pre-deployment
   gate.
5. Approve the release and swap or deploy the same artifact to production.

GitHub Actions demonstrates the equivalent Environment reviewer flow. Azure Pipelines demonstrates
a real `deployment` job with Environment approvals/checks.

**Visible proof:** one build artifact moves through environments without rebuilding.

### M04 - Implement a secure continuous deployment

#### Blue-green

Before class, point `AZ400_BASELINE_GIT_REF` and `AZ400_CANDIDATE_GIT_REF` at two real commits/tags
and let `TERRAFORM\scripts\02-deploy-demo-app.ps1` build distinct artifacts. `/api/info` on
production must report the baseline commit and staging/canary the candidate commit.

1. Start `Invoke-DemoTraffic.ps1` against the production hostname (not a slot hostname), for
   example:

   ```powershell
   .\DEMO\APP\scripts\Invoke-DemoTraffic.ps1 `
     -BaseUrl https://<production-host> `
     -DurationSeconds 120 `
     -FailUnderPercent 95
   ```
2. Confirm production reports `v1.0.0` and staging reports `v1.1.0`.
3. Swap slots.
4. Keep the traffic process open and point to the zero 5xx result and changed version/SHA.

#### Canary

1. Restore the baseline/candidate assignment after the blue-green demo.
2. Route 10% of production traffic to the canary slot.
3. Run `Invoke-DemoTraffic.ps1` against the production hostname with a bounded `-DurationSeconds`
   or `-MaxRequests` value, then increase routing to 50%.
4. Show production and canary response counts; explain that 100% routing is not a slot swap.

#### Feature flags and targeting

1. Turn on `BulkDiscountCalculator` in App Configuration.
2. Wait for the five-second refresh interval and refresh the order page.
3. Show that the same deployed code now applies a visible discount.
4. Use the UI's Demo Persona switcher (`alice` / `bob` / `beta`) to show different targeting
   buckets for `ExpressCheckoutUI` without implementing login.
5. Explain that `DarkLaunchRecommendations` changes only its telemetry metric, not the page.

#### Key Vault

1. Update the demo secret.
2. Show the `v1`/`v2` metadata change in the app.
3. Compare an App Configuration/`SecretClient` refresh with an App Service Key Vault reference and
   its refresh behavior.

**Visible proof:** live routing percentages, visible feature behavior changes, and different
slot/version telemetry without redeploying the app.

### M05 - Manage infrastructure as code

1. Compare `TERRAFORM\MOD.tf`, `DEMO\APP\infra\bicep\main.bicep`, and Bicep's generated ARM JSON.
2. Change one tag or App Setting in the portal.
3. Run `terraform plan` or `az deployment group what-if`.
4. Show the exact drift and explain how each tool detects it.
5. Briefly contrast Azure Machine Configuration with historical DSC.

**Visible proof:** the planner reports a manual change as actionable infrastructure drift.

### M06 - Security and compliance

1. Open the prepared demonstration pull request with a known vulnerable teaching dependency or
   harmless insecure IaC example.
2. Run or open the `07-sec-*` workflow results.
3. Show CodeQL, Trivy SCA/IaC, dependency-vulnerability, and license findings.
4. Apply the prepared fix commit and rerun the checks.

**Visible proof:** a pull request fails or reports findings and turns green after remediation.

### M07 - Dependency management

1. Change the `Northwind.Pricing` bulk-discount calculation.
2. Publish `1.1.0-beta.1`, promote it through the feed view, and publish `1.1.0`.
3. Show upstream source and feed views.
4. Build and deploy the package-mode revision. From the course repository root:

   ```powershell
   $feed = "https://<feed-host>/<feed-path>/index.json"
   # Local GitHub Packages: use a classic PAT with read:packages.
   # Local Azure Artifacts: use a PAT with Packaging (Read).
   # In CI, NuGetAuthenticate@1 / the GitHub workflow injects the job token instead.
   $env:NUGET_AUTH_TOKEN = "<short-lived-class-feed-token>"
   .\DEMO\APP\scripts\Build-DeployPackage.ps1 `
     -Version 1.1.0 `
     -UseNuGetPricingPackage `
     -PricingPackageVersion 1.1.0 `
     -PricingFeed $feed

   Get-Content .\DEMO\APP\dist\pricing-package-evidence.json

   .\DEMO\APP\scripts\Deploy-WebAppSlot.ps1 `
     -ResourceGroup <resource-group> `
     -WebAppName <web-app> `
     -Slot staging `
     -PackagePath .\DEMO\APP\dist\northwind-orderops-1.1.0.zip `
     -ExpectedVersion 1.1.0
   ```

5. Open staging `/api/info` and verify `pricing.source = "NuGet package"` and
   `pricing.version = "1.1.0"`. The deployed app, not just the build output, now proves package
   consumption. `Build-DeployPackage.ps1` uses an isolated `NUGET_PACKAGES` cache for remote feeds,
   writes the selected feed and installed package folder to `pricing-package-evidence.json`, and
   never reuses a package already present in the global cache. Use the same steps with the GitHub
   Packages or Azure Artifacts feed selected for that platform.

**Visible proof:** package version and feed source are traceable from package publication to the
running application.

### M08 - Continuous feedback

1. Open Application Insights Application Map, then Live Metrics.
2. Clear the M04 canary routing and confirm the production hostname receives only the production
   revision:

   ```powershell
   az webapp traffic-routing clear `
     --resource-group <resource-group> `
     --name <web-app>

   .\DEMO\APP\scripts\Invoke-DemoTraffic.ps1 `
     -BaseUrl https://<production-host> `
     -MaxRequests 20 `
     -ExpectedSlots production `
     -RequireSlot production `
     -FailUnderPercent 100
   ```

3. On the production App Service only, temporarily enable the diagnostics endpoint:

   ```powershell
   az webapp config appsettings set `
     --resource-group <resource-group> `
     --name <web-app> `
     --settings Diagnostics__EnableSimulation=true
   ```

4. Start normal traffic with:

   ```powershell
   .\DEMO\APP\scripts\Generate-DemoData.ps1 `
     -BaseUrl https://<production-host> `
     -Rounds 3
   ```

5. Confirm a live baseline, then repeat the command with `-Rounds 4 -SimulateFault`. The script
   verifies diagnostics is enabled and produces at least eight expected 5xx requests, matching the
   configured five-minute alert threshold.
6. Point out the latency/5xx spike and Azure Monitor alert, then immediately restore the setting:

   ```powershell
   az webapp config appsettings set `
     --resource-group <resource-group> `
     --name <web-app> `
     --settings Diagnostics__EnableSimulation=false
   ```

7. Run the six queries in `DEMO\APP\observability\kql-queries.kql`.
8. Create a blameless improvement item in the same seeded backlog.

**Visible proof:** the feedback loop moves from live telemetry to alert, query, retrospective, and
backlog improvement.

## Cleanup

```powershell
terraform -chdir=TERRAFORM destroy -var group_postfix=1208
```

Run cleanup only after confirming the resource group and `group_postfix` match the environment used
for this class.
