# AZ-400 End-to-End Demo Walkthrough

> English primary trainer runbook. [繁體中文](e2e-demo-walkthrough.zh-TW.md)

This runbook drives the approved classroom narrative from Azure Boards through Repos, Pull Requests, CI, six continuous-delivery strategies, Application Insights/KQL, and back to a Boards Bug. All names, placeholders, and parameters below match the implemented files in this branch. Run this only in an approved, fictional, disposable classroom environment.

## Safety and notation

- Use `https://dev.azure.com/<org>` and `<...>` placeholders only. Never place a real PAT, tenant ID, subscription, or corporate package index in this document, a pipeline value, or Git history.
- Cloud deployment, slot swaps, traffic generation, AKS operations, diagnostic fault injection, and project deletion require explicit authorization for the named subscription and resource boundary.
- The course automation uses PowerShell 7, `az` with the `azure-devops` extension, and `git`.
- Run `DEMO\ADO-AUTOMATION\` commands from the course repository root. Run app-specific `scripts\`, `TERRAFORM\`, `infra\`, and `azure-pipelines\` paths from an exported classroom repository clone unless a command explicitly shows a `DEMO\...` prefix.
- The initializer does not use `az devops login` as an Entra token source. A process-local `AZURE_DEVOPS_EXT_PAT` is used only when supplied, Git may use an existing credential helper, and an Entra bearer token is attempted only when `az account get-access-token` succeeds.

## Overview

The shared Azure DevOps automation produces the same teaching shape for either track: 300 seeded work items, six sprints, five area paths, three teams, five shared queries, five completed historical PRs, one green active PR, one red draft PR, 13 YAML pipelines, environments, a project-scoped feed, and a self-hosted agent pool.

Choose one track per delivery. `-Scenario Both` is deliberately supported as two isolated projects, not one mixed backlog.

## Track A vs Track B

| Dimension | Track A: Northwind OrderOps | Track B: Contoso eShop |
| --- | --- | --- |
| Business story | Q4 procurement surge, bulk-pricing accuracy, B2B industrial parts | Q4 holiday peak, basket abandonment, B2C retail |
| Application | `DEMO\APP` .NET 10 MVC/API | `DEMO\ESHOP` .NET 10 Clean Architecture |
| Scenario value | `NorthwindOrderOps` | `ContosoEShop` |
| Azure Repos repository | `NorthwindOrderOps` | `ContosoEShop` |
| Seeded business data | 120 SKUs and 240 historical orders | 120 products, 250 historical orders, and 300 reviews |
| Runtime infrastructure | Root `TERRAFORM\`; resource group `AZ400-<postfix>` | `DEMO\ESHOP\infra\bicep\main.bicep`; resource group `AZ400-ESHOP-<postfix>` |
| Packable library | `Northwind.Pricing` | `Contoso.eShop.Core` |
| Container repository | `northwind-orderops` | `contoso-eshop` |
| AKS deployment name | `northwind-orderops` | `contoso-eshop` |
| Runtime UI | `/Catalog`, `/Orders`, `/Flags`, `/Orders/New` | `/Catalog`, `/Basket`, `/Checkout`, `/Orders`, `/Experiments` |
| Banner flag | `BulkDiscountCalculator` | `FreeShippingBanner` |
| Checkout targeting flag | `ExpressCheckoutUI` | `CheckoutV2Experiment` |
| Dark launch | `DarkLaunchRecommendations` | `DarkLaunchSimilarItems` |
| Ring behavior | `Beta`, deterministic `50`, then `100` | `Beta`, `All`, or `Off`; the implementation is named-persona targeting, not a percentage ring |
| A/B experiment traffic script | `scripts\Generate-AbExperimentTraffic.ps1` | `scripts\Generate-TrafficAndExperiments.ps1` |
| 5xx Azure Monitor alert | Provisioned by `TERRAFORM\MOD.tf` | Not provisioned by the current Bicep stack; provision separately if that visual is required |

With `-Scenario Both -Project AZ400-ClassDemo`, the initializer targets `AZ400-ClassDemo-OrderOps` and `AZ400-ClassDemo-eShop`. Never merge these projects into one Sprint 5.

## Pipeline map

Both `DEMO\APP\azure-pipelines\` and `DEMO\ESHOP\azure-pipelines\` contain the same 13 registered filenames. Registration uses each YAML basename as the pipeline name.

| Pipeline | Classroom purpose |
| --- | --- |
| `01-ci-build-test` | CI: build and test once, publish a versioned immutable ZIP plus manifest/SHA |
| `01b-ci-selfhosted-agent-demo` | Demonstrate Linux/Windows carrier routing by `demands` |
| `02-ci-container-acr` | Build/scan/push an immutable ACR image and report its digest |
| `03-cd-multistage-slots` | Stage, approval, production swap, and swap-back |
| `03b-cd-blue-green-swap` | Blue-green swap or swap-back under a continuous zero-downtime probe |
| `04-cd-canary-progressive` | Deploy the CI ZIP to canary, route 10% then 50%, and clear routing |
| `04b-cd-feature-flags-ring` | Snapshot, toggle, promote targeting, dark launch, and restore flags |
| `04c-cd-ab-testing-experiment` | Generate measured A/B checkout sessions |
| `05-cd-aks-deploy` | Rolling AKS rollout or revision undo |
| `06-iac-terraform-bicep` | IaC validate/plan/what-if demonstration |
| `07-sec-devsecops` | Dependency, license, and Trivy filesystem scan |
| `08-pkg-publish-artifacts` | Publish to `@Local`, promote to `@Release`, and prove clean restore |
| `09-ci-test-bug-feedback` | Controlled 5xx evidence, KQL correlation, Boards Bug, and diagnostics restore |

All Linux runs default to `AZ400-SelfHosted-Sandbox` and require `Agent.OS -equals Linux`. Choosing `agentPool=Hosted` selects `ubuntu-latest` and needs hosted parallelism.

# Step 0 — Pre-Class Provisioning and Live Smoke Readiness

## Starting State

- Pick Track A or Track B, an unused project name, and a unique cloud postfix. Confirm the exact Azure subscription/resource boundary with the authorized operator.
- Install PowerShell 7, Azure CLI, the `azure-devops` extension, and Git. Confirm the caller can create the selected Azure DevOps project, org-level agent pool/queue resources, and the required Azure runtime.
- Prepare a masked Agent Pools PAT. It is only for registering/removing the sandbox agent; never pass it on a script argument or store it in the repo.
- No Microsoft-hosted parallelism is required when the self-hosted sandbox agent is online.

## Exact Action & CLI Commands

### 0.1 Preview and provision Azure DevOps

From the course repository root, perform a no-write preview:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-ClassDemo `
  -Scenario Both `
  -DryRun
```

Provision one track, for example Track B:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -CreateProject `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

For Track A, replace the project/scenario with `AZ400-OrderOps` and `NorthwindOrderOps`.

The implemented initializer switches are:

- `-CreateProject`: create a managed Agile project if absent.
- `-AllowExistingProject`: allow an explicitly chosen nonmarker project for creation/reconciliation; it never authorizes `Reset-Az400Demo.ps1 -DeleteProject`.
- `-AgentPoolName <name>`: create/reuse that org-level pool and replace the default pool in all 13 exported YAML files.
- `-DryRun`: validate datasets and print the plan without Azure CLI calls or an output directory.
- `-SkipGitPush`: export the classroom repository locally, then intentionally stop before pipeline/environment/delivery setup.
- `-SkipPipelines`: push the managed repo, but skip pipelines, environments, feed, branch policies, live PRs, and post-delivery verification.
- `-ThrottleLimit <1-64>`: control the work-item creation parallel wave; default `6`.

When the initializer finishes, clone the managed scenario repository:

```powershell
git clone "https://dev.azure.com/<org>/AZ400-eShop/_git/ContosoEShop" "<class-repository-clone>"
Set-Location "<class-repository-clone>"
```

For Track A use project `AZ400-OrderOps` and repository `NorthwindOrderOps`.

### 0.2 Provision the Azure runtime

**Track A — Terraform.** From the exported Track A clone:

```powershell
az account show --query '{name:name,id:id,state:state}' -o table
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()
$postfix = '<unique-lowercase-id>'

terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
terraform -chdir=TERRAFORM plan -var "group_postfix=$postfix"

# Run only after the class subscription/resource boundary is approved.
terraform -chdir=TERRAFORM apply -var "group_postfix=$postfix"
# Add: -var enable_aks=true only when Step 9 will run live.
```

The default `enable_data_plane=true` runs `scripts\01-seed-data-plane.ps1`, `scripts\02-deploy-demo-app.ps1`, and `scripts\03-warm-telemetry.ps1`. They seed the 120-SKU/240-order Track A data and stage the baseline/candidate revisions. Before apply, set `AZ400_BASELINE_GIT_REF` and `AZ400_CANDIDATE_GIT_REF` when a true two-revision Blue-Green lesson is required, as documented in `TERRAFORM\README.md`.

**Track B — Bicep.** From the exported Track B clone:

```powershell
$subscription = '<subscription-id>'
$location = '<azure-region>'
$postfix = '<unique-class-postfix>'

az deployment sub what-if `
  --subscription $subscription `
  --location $location `
  --template-file .\infra\bicep\main.bicep `
  --parameters "groupPostfix=$postfix" enableAks=false

# Run only after the class subscription/resource boundary is approved.
az deployment sub create `
  --subscription $subscription `
  --location $location `
  --template-file .\infra\bicep\main.bicep `
  --parameters "groupPostfix=$postfix" enableAks=false
```

Set `enableAks=true` only for the optional Step 9 cluster. ACR is provisioned even when `enableAks=false`.

After Bicep, build and deploy the baseline/candidate ZIPs from the exported Track B clone:

```powershell
$baselineSha = (git rev-parse v1.0.0).Trim()
$candidateSha = (git rev-parse v1.1.0-rc.1).Trim()
$restoreSource = '<approved-nuget-source>'

.\scripts\Build-DeployPackage.ps1 -Version 1.0.0 -CommitSha $baselineSha `
  -Configuration Release -RestoreSource $restoreSource
.\scripts\Build-DeployPackage.ps1 -Version 1.1.0 -CommitSha $candidateSha `
  -Configuration Release -RestoreSource $restoreSource

.\scripts\Deploy-WebAppSlot.ps1 -ResourceGroup '<resource-group>' `
  -WebAppName '<webapp-name>' `
  -PackagePath .\dist\contoso-eshop-1.0.0.zip `
  -ExpectedVersion 1.0.0 -ExpectedSha $baselineSha

foreach ($slot in @('staging','canary')) {
  .\scripts\Deploy-WebAppSlot.ps1 -ResourceGroup '<resource-group>' `
    -WebAppName '<webapp-name>' -Slot $slot `
    -PackagePath .\dist\contoso-eshop-1.1.0.zip `
    -ExpectedVersion 1.1.0 -ExpectedSha $candidateSha
}
```

Do not supply credentials in `RestoreSource`.

### 0.3 Start the self-hosted sandbox agent

Return to the course repository root. Read the Agent Pools PAT interactively and capture the exact returned container ID/name:

```powershell
$env:AZP_TOKEN = Read-Host -MaskInput 'Agent Pools PAT with Agent Pools Read & manage'

$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier WSLC `
  -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox
$agent
$containerId = $agent.ContainerId
```

`WSLC` is the primary local carrier. It uses Windows built-in `C:\Program Files\WSL\wslc.exe`, builds the agent image locally, and registers immediately. It requires neither Docker Desktop nor an ACI image. If a corporate build network needs an approved Python index, add `-PipIndexUrl 'https://<approved-python-index>'`; the script forwards it as a temporary build secret and redacts it from displayed commands. Never hardcode an internal URL in tracked YAML or documentation.

Other supported carriers:

```powershell
# Local Docker; add socket only when pipeline 02 will use buildMode=docker.
$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier Docker -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox -MountDockerSocket

# ACI; the private ACR image requires managed identity pull auth OR all three registry credential parameters.
$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier ACI -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox `
  -ResourceGroup '<agent-resource-group>' `
  -AgentImage 'az400-selfhosted-agent:latest' `
  -AcrName '<acr-name>' `
  -AcrPullIdentityId '<user-assigned-identity-resource-id>'

# Alternative secondary carrier for the 01b Agent.OS=Windows_NT route.
$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier WindowsSandbox -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox
```

For ACI registry username/password pull auth, supply `-RegistryServer`, `-RegistryUsername`, and `-RegistryPasswordEnvVar` together. Do not pass the password itself as an argument. The default WSLC/Docker image carries Linux capabilities `AZ400_SANDBOX=true` and `OS_CARRIER=WSLC|Docker|ACI`; Docker additionally reports `DOCKER_DAEMON=true` only when a usable socket is mounted.

### 0.4 Verify while the agent is online

With the exact selected pool agent online, run:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\05-Verify-AzDoDemo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

For Track A use `AZ400-OrderOps` and `NorthwindOrderOps`. The verifier is read-only, but it must print `Linux sandbox ready: True`. It also verifies `production` Approval allows the requester to approve and Branch Control allows exactly `refs/heads/main`.

Complete this **four-item pre-class live smoke checklist**:

1. Run `01-ci-build-test` and `07-sec-devsecops` on `AZ400-SelfHosted-Sandbox`; neither may wait for Microsoft-hosted capacity.
2. Authorize the Azure service connection and confirm ACR Tasks can run when `02-ci-container-acr` uses `buildMode=acrBuild`.
3. Confirm the project Build Service can publish to and restore from the `AZ400-Classroom` feed.
4. Confirm active green PR #1 has CI 01 and Scan 07 green, while Draft PR #2 has Scan 07 red. Do not merge PR #2.

Print this **1-Page Trainer State Card** and keep it visible throughout the class:

```text
Track / Scenario:                 <Track A or B> / <Scenario>
ADO org/project/repo:             https://dev.azure.com/<org> / <project> / <repo>
Agent pool / carrier / ID:        <pool> / WSLC|Docker|ACI|WindowsSandbox / <id>
HERO-FEATURE / HOTFIX / TECHDEBT / QUALITY:  #<id> / #<id> / #<id> / #<id>
Baseline version / SHA:           v1.0.0 / <40-char-sha>
Candidate version / SHA:          <version> / <40-char-sha>
CI 01 run ID / ZIP / manifest SHA: <run-id> / <zip> / <sha>
ACR image / digest:               <server>/<repo>:<source-sha> / sha256:<digest>
Production / staging / canary:    <urls>
Canary routing:                   0% | 10% | 50%
04b snapshot run ID / flag state: <run-id> / default
AKS revision / baseline / digest: <revision> / <sha> / <digest> (or N/A)
Experiment run ID:                q4-demo-01
09 trace / Bug ID:                <trace-id> / #<bug-id>
```

## Expected Proof

- 300 scenario work items, four Hero IDs, Sprint 5 Remaining Work, 3 teams, 5 areas, 6 sprints, and all 5 implemented Shared Queries: `Active Sprint Work`, `High-Priority Bugs`, `Technical Debt Backlog`, `CD Strategy Readiness`, `Security and Quality Items`.
- 5 completed historical PRs; active green `PR #1: Show Q4 checkout banner`; Draft `PR #2: Demonstrate vulnerable dependency scan`.
- 13 pipelines, the `AZ400-Classroom` project feed, required environments/checks, and an online Linux sandbox agent.
- Production serves baseline `v1.0.0`; staging and canary serve the candidate; `/health/ready` is 200 and `/api/info` is identity-correct.
- The Track A or Track B seed volume is visible in the UI and API.

## Transition or Rollback Cue

Keep the agent online, protect `$containerId` and the state card, and remove the PAT from the shell only after registration is complete:

```powershell
Remove-Item Env:\AZP_TOKEN -ErrorAction SilentlyContinue
```

If a step must stop now, do not delete the container manually by broad process name. Stop the exact captured target:

```powershell
.\DEMO\ADO-AUTOMATION\agent\Stop-SelfHostedAgent.ps1 `
  -Carrier WSLC -ContainerId $containerId
```

# Step 1 — Azure Boards

## Starting State

The selected project is provisioned, the agent is online, and the Trainer State Card has the four Hero IDs.

## Exact Action & CLI Commands

1. Open **Boards → Backlogs**. Drill from Epic to Feature to User Story to Task across the 300-item hierarchy.
2. Open **Boards → Sprints → Sprint 5**. Show active work and seeded Remaining Work for Burndown, then contrast `Sprint 4` completed history and `Sprint 6` planned backlog. Explain that Velocity uses actual close dates; do not promise deterministic Velocity from static seed dates.
3. Open **Boards → Queries → Shared Queries** and run all five implemented queries: `Active Sprint Work`, `High-Priority Bugs`, `Technical Debt Backlog`, `CD Strategy Readiness`, and `Security and Quality Items`.
4. Open `HERO-FEATURE`, review its Acceptance Criteria, move it `New → Active`, and use **Create a branch** with `feature/q4-checkout-banner`.
5. Briefly point to the other Hero items: `HERO-HOTFIX` (`hotfix/tax-rounding`), `HERO-TECHDEBT` (Azure Artifacts), and `HERO-QUALITY` (Draft PR red quality gate).

Optional CLI proof for the selected Hero:

```powershell
az boards work-item show `
  --organization https://dev.azure.com/<org> `
  --project <project> `
  --id <HERO-FEATURE-ID> --output table
```

## Expected Proof

- A portfolio backlog with 300 items, meaningful hierarchy, five areas, Sprint 5 active tasks with Remaining Work, and four easy-to-find Hero items.
- `HERO-FEATURE` is Active and has a remote `feature/q4-checkout-banner` branch.

## Transition or Rollback Cue

Record the Hero ID in the state card. If the branch was not created, create it now from `main` in Azure Repos before Step 2; do not reuse the pre-seeded `feature/preseeded-q4-banner` branch for the live path.

# Step 2 — Azure Repos

## Starting State

`feature/q4-checkout-banner` exists remotely, and the exported repository clone is available locally.

## Exact Action & CLI Commands

1. Show **Repos → Branches**: `main`, `release/1.0`, `hotfix/tax-rounding`, the pre-seeded feature branches, and the live feature branch.
2. Show `main` policies: minimum 1 approver with `creatorVoteCounts=true`, linked work item, comment resolution, allowed Squash/Merge (not Rebase), CI 01, and Scan 07 build validation.
3. Confirm the local remote is Azure Repos, fetch, and switch:

```powershell
Set-Location '<class-repository-clone>'
git remote -v
git fetch origin
git switch feature/q4-checkout-banner
```

4. Make one visible release-banner text change plus a focused test update. Stage and commit with the native Azure Repos work-item mention:

```powershell
$heroStoryId = '<HERO-FEATURE-ID>'
git add <changed-files>
git commit -m "feat: add Q4 checkout banner #$heroStoryId"
git push -u origin feature/q4-checkout-banner
```

`#<ID>` is the native Azure Repos mention. `AB#<ID>` is for GitHub/Azure Boards integration and is not used here.

## Expected Proof

- A direct push to `main` is blocked by policy.
- The feature branch has the new commit.
- The commit itself appears in `HERO-FEATURE` → Development, not merely as an unlinked branch.

## Transition or Rollback Cue

Keep the feature commit and Hero ID. If a class needs the fast-track path, do not keep pushing to both live and pre-seeded branches; abandon the live edit and use the pre-seeded green PR in Step 3 instead.

# Step 3 — Pull Request and Quality Gate

## Starting State

The live feature branch has a commit, or the trainer has chosen the pre-seeded fast-track fallback. `main` policies and both build validations are active.

## Exact Action & CLI Commands

1. **Live path:** open a PR from `feature/q4-checkout-banner` to `main`, link `HERO-FEATURE`, leave one review comment, resolve it, approve, and choose **Squash Merge**. Select **Complete associated work items after merging**.
2. **Fast-track path:** open the already provisioned green PR titled `PR #1: Show Q4 checkout banner`, sourced from `feature/preseeded-q4-banner`. It already contains the Hero edit and does not collide with the live branch.
3. Open Draft `PR #2: Demonstrate vulnerable dependency scan` from `demo/vulnerable-dep-pr`. Show its red `Scan 07` evaluation. Keep it Draft and do not merge it.
4. Open **Repos → Commits** and contrast the five completed history PRs: some used Squash Merge and others Merge Commit.
5. Back on the selected green PR, confirm CI 01 and Scan 07 are green, approve with the solo-trainer rule (`creatorVoteCounts=true`), and complete it with Squash Merge.

The automation's `PR #1` and `PR #2` are trainer labels in the titles. The actual numeric Azure PR IDs may be higher because the five historical PRs were created first.

## Expected Proof

- The live/fast-track green PR is completed into `main` with one clean Squash commit.
- `HERO-FEATURE` transitions to its completed Agile state.
- A post-merge `01-ci-build-test` run starts on `main`.
- Draft PR #2 visibly remains blocked by the red Scan 07 gate.

## Transition or Rollback Cue

Do not revert the green PR. If the live route was abandoned, close only that unmerged PR and state card which pre-seeded path was used. Never use Draft PR #2 for delivery.

# Step 4 — Continuous Integration, Self-Hosted Agent, Artifact, Image, and Package

## Starting State

The green PR is merged, so the post-squash `main` run of `01-ci-build-test` is the authoritative build-once source for all downstream App Service CD steps.

## Exact Action & CLI Commands

### 4.1 Build once with `01`

Open the post-merge `01-ci-build-test` run, not the earlier PR validation. Show:

- Release build and NuGet cache;
- Tests/TRX;
- Cobertura coverage;
- `drop` containing one immutable ZIP and its manifest;
- version `1.1.<01-BuildId>` when `version=auto`;
- full 40-character source SHA and ZIP SHA-256.

Record the exact 01 run ID, ZIP version, full source commit, and ZIP SHA on the state card.

### 4.2 Spotlight the sandbox agent with `01b`

Run `01b-ci-selfhosted-agent-demo`:

- `targetCarrier=Linux` requires `Agent.OS -equals Linux`.
- `targetCarrier=WindowsSandbox` requires both `Agent.OS -equals Windows_NT` and `OS_CARRIER -equals WindowsSandbox`.
- Use the same `agentPool` chosen at Step 0.

Open **Project Settings → Agent Pools → `<pool>`** and compare `AZ400_SANDBOX=true`, `OS_CARRIER`, `Agent.OS`, and, for Docker socket mode, `DOCKER_DAEMON=true`.

### 4.3 Build and scan the container with `02`

Run `02-ci-container-acr` against the exact merged `main` commit. Set:

- `azureServiceConnection=<azure-service-connection>`;
- `acrName=<acr-name>`;
- `acrLoginServer=<acr-login-server>`;
- `version=<the-01-ZIP-version>` so the image metadata matches the package version;
- `buildMode=acrBuild` for the primary carrier, or `docker` only on an agent with `DOCKER_DAEMON=true`;
- Track B only: `restoreSource=auto` or an approved credential-free NuGet source.

`acrBuild` uses `az acr build`, obtains an exact digest, and scans that remote digest with native Trivy; it does not require local `docker` or `az acr login`. Record the pushed `sha256:<digest>` image reference.

### 4.4 Publish and consume the versioned package with `08`

Run `08-pkg-publish-artifacts` with:

- `feedName=AZ400-Classroom`;
- `organizationUrl=https://dev.azure.com/<org>`;
- `project=<project>`;
- `version=<unused-semver>` (default `1.1.0-beta.1` is suitable only when not already present);
- `promoteToRelease=true`.

Track A packs `Northwind.Pricing`; Track B packs `Contoso.eShop.Core`. The pipeline pushes the package to `@Local`, adds the `@Release` view, creates a clean isolated NuGet cache, restores from the selected view, and builds package-mode consumption. It does not deploy an application. Promotion cannot be undone and an existing version is not silently replaced.

## Expected Proof

- One 01 run ID and one exact ZIP/version/source SHA selected for CD; no downstream rebuild.
- 01b routed to the intended carrier and ran without hosted wait.
- 02 produced a Trivy-scanned ACR image pinned by digest.
- 08 showed `@Local → @Release` and a clean-cache package restore/build.
- The two-stage state for the class is recorded: one ZIP identity and one container digest identity for the same source SHA.

## Transition or Rollback Cue

Do not rebuild for Steps 5–7. Every CD run must consume the recorded 01 run. If 02 or 08 fails, keep the previously verified CI ZIP/digest off the state card; rerun that manual pipeline only after correcting permissions or inputs.

# Step 5 — CD Strategy 1: Multi-Stage Environments and Approval

## Starting State

Production is baseline `v1.0.0`, staging contains the Step 4 candidate, and the exact Step 4 01 run ID is known.

## Exact Action & CLI Commands

1. Run `03-cd-multistage-slots` with `action=deploy` and resource values for the selected app.
2. In the `ciBuild` resource picker, select the exact Step 4 `01-ci-build-test` run. The YAML declares `source: 01-ci-build-test`; do not accept a newer unrelated run.
3. Watch `DeployStaging` download and verify the ZIP. The template requires `/health/ready` 200 and `/api/info` to match the selected run's full `sourceCommit` and manifest version.
4. Watch `PromoteProduction` pause on the `production` Environment Approval. The solo-trainer setting uses `requesterCannotBeApprover=false` and a Branch Control Task Check allowing exactly `refs/heads/main`.
5. Approve live. The pipeline swaps `staging` into `production`, then runs the post-swap smoke test.
6. Open the production website and point to the ungated Q4 release announcement banner.

## Expected Proof

- The same Step 4 ZIP reached staging, passed its semantic gate, and then reached production after manual approval.
- Production `/api/info` reports the candidate SHA/version; staging now reports the previous production baseline.
- The Hero banner is immediately visible on production.

## Transition or Rollback Cue

**5 → 6:** restore the expected Blue-Green starting state by swapping back, then verify both slots:

```powershell
az webapp deployment slot swap `
  --resource-group '<resource-group>' `
  --name '<webapp-name>' `
  --slot staging --target-slot production

$prod = 'https://<production-host>'
$stagingHost = (az webapp show -g '<resource-group>' -n '<webapp-name>' `
  --slot staging --query defaultHostName -o tsv).Trim()
Invoke-RestMethod "$prod/api/info"
Invoke-RestMethod "https://$stagingHost/api/info"
```

Do not start Step 6 until production is the baseline SHA and staging is the Step 4 candidate SHA.

# Step 6 — CD Strategy 2: Blue-Green Slot Swap

## Starting State

Production/Blue is the baseline; staging/Green is the exact Step 4 candidate. The full SHAs and baseline/candidate versions are on the state card.

## Exact Action & CLI Commands

Run `03b-cd-blue-green-swap` with:

- `action=deploy`;
- the Step 4 `01-ci-build-test` run in the `ciBuild` picker;
- `azureServiceConnection`, `resourceGroup`, `webAppName`, and `productionBaseUrl`;
- `expectedBaselineSha=<baseline-full-sha>`;
- `expectedBaselineVersion=<baseline-version>`;
- `expectedCandidateSha=<Step-4-candidate-full-sha>`.

The deployment job validates both slots before it starts a background `scripts\Invoke-DemoTraffic.ps1` probe. The probe is ready before the job runs:

```text
az webapp deployment slot swap --slot staging --target-slot production
```

After cutover, run the same pipeline with `action=rollback` and the same selected 01 run. Rollback validates that staging now holds the exact baseline, starts the probe again, swaps back, and verifies the baseline on production.

## Expected Proof

- The live probe observes only the baseline and candidate SHA/version pairs while their responses switch cleanly.
- The probe reports 100% successful validated traffic with 0 failed requests, 0 timeouts, and 0 5xx.
- `action=rollback` flips candidate → baseline with the same zero-failure probe and the old staging identity restored.

## Transition or Rollback Cue

If deploy or rollback fails, stop before Step 7 and inspect `/api/info` on production and staging. The pipeline never guesses which SHA is baseline. Run the rollback action with explicit `expectedBaselineSha`/version after confirming staging contains baseline.

Step 6 should finish at production=baseline and staging=candidate, ready for canary.

# Step 7 — CD Strategy 3: Canary Progressive Exposure

## Starting State

Production is baseline, staging remains candidate, canary routing is clear, and the Step 4 01 run remains selected as the build-once source.

## Exact Action & CLI Commands

1. Run `04-cd-canary-progressive` with `action=route` and the exact Step 4 01 run.
2. Supply baseline/candidate full SHAs, `expectedBaselineVersion`, resource values, and `productionBaseUrl`.
3. `DeployCanary` validates the baseline and deploys the selected ZIP to the `canary` slot.
4. `Canary10` routes 10%, then `Canary50` routes 50%. The included traffic scripts print a histogram by slot/SHA.
5. Demonstrate immediate recovery in a manual `action=rollback` run. Both automatic failure rollback and manual rollback use the unprotected `canary-rollback` environment.

Equivalent direct clear operation:

```powershell
az webapp traffic-routing clear `
  --resource-group '<resource-group>' --name '<webapp-name>'
```

The clear operation restores 100% production routing immediately.

## Expected Proof

- The exact Step 4 candidate appears at `canary`.
- The observed weighted histogram moves approximately from 90% baseline/10% candidate to 50%/50%.
- Rollback returns to 0% canary and 100% production.

## Transition or Rollback Cue

**7 → 8:** clear routing, prove production-only traffic, then promote the same candidate so Steps 8 and 10 use the latest build on production:

```powershell
az webapp traffic-routing clear `
  --resource-group '<resource-group>' --name '<webapp-name>'

.\scripts\Invoke-DemoTraffic.ps1 `
  -BaseUrl 'https://<production-host>' -MaxRequests 15 `
  -ExpectedSlots production -RequireSlot production -FailUnderPercent 100

# Canary currently contains the exact Step 4 candidate.
az webapp deployment slot swap `
  --resource-group '<resource-group>' --name '<webapp-name>' `
  --slot canary --target-slot production
Invoke-RestMethod 'https://<production-host>/api/info'
```

If the identities do not match the state card, run `04` with `action=rollback`; do not continue with stale mixed routing.

# Step 8 — CD Strategy 4: Feature Flags, Ring Targeting, and Dark Launch

## Starting State

Canary routing is cleared, the production URL serves the Step 4 candidate, and the class is in an exclusive App Configuration maintenance window.

## Exact Action & CLI Commands

### Deferred prerequisite: data-plane RBAC

Before class, grant the pipeline/service-connection principal the **Azure App Configuration Data Owner** role on the exact classroom App Configuration store. `04b` performs `az appconfig kv` reads/writes with login auth and cannot create this role assignment. App runtime identities need Data Reader as provisioned by the IaC.

1. Run `04b-cd-feature-flags-ring` with `action=snapshot` **before any portal or pipeline edit**. Record the pipeline run ID as the recovery snapshot. Track B must explicitly select `slot=production` for the live demo.
2. Open the runtime flags page: `/Flags` (Track A) or `/Experiments` (Track B). Confirm the banner/discount, experiment flag, and dark launch start off.
3. Run `action=toggle-banner` with `targetState=enabled`:
   - Track A: `BulkDiscountCalculator`;
   - Track B: `FreeShippingBanner`.
4. Demonstrate targeting with `action=promote-ring`:
   - Track A: `ring=Beta`, then `50`, then `100`; use the no-login persona switcher and show `beta`, `alice`, and `bob` behavior.
   - Track B: `ring=Beta`, then `All`; `Off` is the explicit rollback target. The implementation targets the named `beta` persona or all users, so do not describe it as a measured percentage rollout.
5. Run `action=dark-launch` with `targetState=enabled`:
   - Track A: `DarkLaunchRecommendations`;
   - Track B: `DarkLaunchSimilarItems`.
   Open a product/order detail path and show that visible UI remains unchanged while `/api/info` and telemetry record the shadow work.
6. Restore clean defaults with `action=restore` and the original snapshot run ID (`snapshotRunId=<snapshot-run-id>`). Track B restarts the selected production slot after mutation/restore because its App Configuration values enter the app through platform references; allow for restart readiness before polling `/api/info`.

## Expected Proof

- A pipeline artifact records the before-state.
- The banner/discount changes live without a new ZIP or container build.
- Targeting visibly changes by persona/ring.
- Dark launch executes while the user-visible flow remains unchanged.
- Restore returns `/api/info` to the known default values.

## Transition or Rollback Cue

Never start Step 10 until the original snapshot is restored and verified. Flag mutations are not an atomic multi-key transaction, so a partial failure requires the saved artifact, an exclusive window, and a deliberate restore. Track B also requires a final production-slot readiness check after restore.

# Step 9 — CD Strategy 5: Rolling Deployment and Undo on AKS

## Starting State

This step is optional. AKS is enabled, the cluster has a Ready prior deployment revision and reachable Service, and the state card contains that revision, baseline SHA, and Step 4 image digest. If AKS was not provisioned, show `infra\k8s\deployment.yaml` and a rehearsed log; do not queue a failing deployment.

## Exact Action & CLI Commands

1. Inspect `infra\k8s\deployment.yaml`: `RollingUpdate`, `maxSurge: 1`, `maxUnavailable: 0`, startup/readiness/liveness probes.
2. Connect to the approved cluster and record the current deployment revision:

```powershell
az aks get-credentials -g '<resource-group>' -n '<aks-name>' --overwrite-existing
$deployment = if ('<track>' -eq 'A') { 'northwind-orderops' } else { 'contoso-eshop' }
kubectl get deployment $deployment -o jsonpath='{.metadata.annotations.deployment\.kubernetes\.io/revision}'
```

3. Run `05-cd-aks-deploy` with `action=deploy`, `image=<registry>/<repository>@sha256:<digest>`, the full candidate/baseline SHAs, `previousRevision=<recorded-revision>`, and an approved reachable `aksBaseUrl`.
4. The pipeline runs `kustomize edit set image`, applies `infra\k8s`, waits for `kubectl rollout status`, and verifies `/api/info`.
5. Keep traffic against the AKS Service URL while the rollout occurs. Then run the same pipeline with `action=rollback`; it executes `kubectl rollout undo --to-revision=<previousRevision>` and rechecks the baseline SHA.

## Expected Proof

- Pods are replaced under `maxSurge: 1` / `maxUnavailable: 0` with no probe failures.
- `/api/info` changes baseline SHA → candidate SHA → baseline SHA.
- The revision undo is visibly different from App Service slot swapping and from canary traffic routing.

## Transition or Rollback Cue

A failed rollout stays on the AKS track. Use the recorded compatible revision and `action=rollback`, verify readiness, and return to the App Service production URL for Step 10. Never roll back to an incompatible eShop order-reader revision.

# Step 10 — CD Strategy 6: A/B Testing and Closed-Loop Feedback

## Starting State

- App Service production, not AKS/canary, serves the Step 4 candidate SHA.
- Canary routing is 0% and Step 8 has restored the flag snapshot.
- Application Insights/Log Analytics is connected and the state card identifies the same production origin, SHA, and version.

## Exact Action & CLI Commands

### 10.1 Enable the experiment and preview A vs B

Record the current experiment app settings first. Then set the same run ID used by `04c-cd-ab-testing-experiment`:

```powershell
az webapp config appsettings list `
  -g '<resource-group>' -n '<webapp-name>' `
  --query "[?name=='CheckoutExperiment__Enabled' || name=='CheckoutExperiment__RunId']"

az webapp config appsettings set `
  -g '<resource-group>' -n '<webapp-name>' `
  --settings CheckoutExperiment__Enabled=true CheckoutExperiment__RunId=q4-demo-01
```

Open these **trainer previews**:

- Track A: `/Orders/New?variant=A` and `/Orders/New?variant=B`.
- Track B: `/Checkout?variant=A` and `/Checkout?variant=B`.

Preview requests are marked `isPreview=true` and are excluded from experiment impressions/conversions, even though a submitted preview order is still a real fictional demo order.

### 10.2 Generate measured traffic with `04c`

Run `04c-cd-ab-testing-experiment` with:

- `productionBaseUrl=https://<production-host>`;
- `experimentRunId=q4-demo-01`;
- `sessions=200` or more;
- Track B: `completeEvery=5` (the pipeline parameter); Track A uses the implemented `Generate-AbExperimentTraffic.ps1` completion pattern.

The scripts generate distinct cookie-backed sessions on the same production SHA and flag configuration. This traffic validates the telemetry/event/summary/KQL wiring; it is synthetic scripted traffic and is not scientific evidence of user uplift.

Track A writes the committed `observability\kql-queries.kql` as the pipeline's `experiment-kql` artifact. Run query 8 after ingestion and compare distinct sessions, conversions, conversion %, average order value, and checkout duration by variant.

Accuracy notes for the current implementation:

- Track A's committed query #8 currently reports **average** checkout duration; it does not calculate checkout P95. Add an explicitly reviewed percentile query if P95 is part of the chosen lesson, rather than claiming query #8 already supplies it.
- Track B emits `eshop.experiment.impression`, `eshop.experiment.conversion`, `eshop.order.value`, and `eshop.experiment.checkout_duration_ms`, and `/api/experiments/summary` is available. The current `DEMO\ESHOP` tree does not contain an equivalent committed KQL file; do not report a Track B KQL artifact as ready. Prepare/approve the equivalent KQL separately before promising that portal comparison.

### 10.3 Close Telemetry → Boards with `09`

**Deferred prerequisite — trusted, pre-baked CLI extensions.** Pipeline 09 hardcodes:

```text
AZURE_EXTENSION_DIR=/opt/az400/azure-cli-extensions
AZURE_EXTENSION_SYS_DIR=/opt/az400/azure-cli-extensions
AZURE_EXTENSION_DEV_SOURCES=/opt/az400/azure-cli-extensions/.disabled-dev-sources
AZURE_EXTENSION_USE_DYNAMIC_INSTALL=no
```

That directory must already exist on every eligible Linux agent, contain approved `azure-devops` and `log-analytics` extensions, be readable but not writable by the agent, contain no symbolic-link component, and be controlled by an immutable build/reimage process. The current agent `Dockerfile` instead sets `/opt/az-extensions` and adds only `azure-devops`; therefore Step 10's `09` is not live-ready until the WSLC agent image is amended/rebuilt to pre-bake both extensions under the exact `/opt/az400/azure-cli-extensions` path. This is a deferred agent-image prerequisite, not a runtime pipeline switch.

Also grant the service connection access to the named Web App and Log Analytics workspace, and grant the project's Build Service permission to create Bugs in the selected Area and `Sprint 5`.

Run `09-ci-test-bug-feedback` with valid:

- `azureServiceConnection`, `resourceGroup`, `webAppName`, `productionBaseUrl`;
- `organizationUrl=https://dev.azure.com/<org>` and `project=<project>`;
- `areaPath=<project>\<team-area>`;
- `iterationPath=<project>\Sprint 5`;
- `workspaceId=<log-analytics-workspace-guid>`;
- `appInsightsResourceId=<full-application-insights-resource-id>`;
- `faultCount=6` to exceed five controlled 5xx requests in the demonstration window.

The script records the original `Diagnostics__EnableSimulation` value/sticky state, temporarily sets it true, waits for `/health/ready` and production diagnostics readiness, sends exactly `faultCount` controlled 500s, waits for exact correlated KQL evidence, and only then creates a Bug by `az boards work-item create`. It restores and verifies the original diagnostics setting in a separate cleanup budget.

Open the printed Bug URL and then **Boards → Queries → Shared Queries → High-Priority Bugs**. Track A can also show the Terraform-provisioned metric alert (`>5` HTTP 5xx in 5 minutes, evaluated every minute); Track B requires a separately provisioned alert for that visual.

## Expected Proof

- Same-SHA, variant-tagged A/B sessions are visible in `/api/experiments/summary` and, where the KQL artifact is available, the portal query.
- `?variant=A|B` previews do not contribute to measured experiment totals.
- Pipeline 09 reports the exact W3C operation/trace evidence count, a new Boards Bug ID/URL in Sprint 5, and verified diagnostics restoration.
- The infinity loop is visibly closed: deployment → live telemetry → KQL evidence → Boards Bug.

## Transition or Rollback Cue

After A/B evidence, restore the original `CheckoutExperiment__Enabled` and `CheckoutExperiment__RunId` values, including whether either setting was absent or slot-sticky. Do not leave Experiment Mode enabled.

If `09` times out or the agent is forcibly terminated, inspect the app setting before retrying:

```powershell
az webapp config appsettings list `
  -g '<resource-group>' -n '<webapp-name>' `
  --query "[?name=='Diagnostics__EnableSimulation']"
```

Restore the previously logged value manually and inspect Boards before retrying; remote work may still have completed and the Bug may already exist.

# Cleanup and Reset

## Starting State

Capture the final state card, stop live traffic, and confirm which exact Azure DevOps project/scenario and which exact sandbox agent container belong to this class.

## Exact Action & CLI Commands

### Preview and recycle only exact seed work items

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -CleanWorkItems -WhatIf
```

To perform the scoped recycle after review:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -CleanWorkItems
```

The WIQL selects the project and the `az400-demo`/`az400-seed:<Scenario>:` tags, then recycles those exact items. `-DeleteProject` and `-CleanWorkItems` are mutually exclusive.

### Stop the exact WSLC sandbox agent

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -StopSandboxAgent WSLC -ContainerId '<captured-container-id>'
```

Or stop it directly:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\agent\Stop-SelfHostedAgent.ps1 `
  -Carrier WSLC -ContainerId '<captured-container-id>'
```

For Docker, substitute `-Carrier Docker`. For ACI, the direct stop command requires `-ResourceGroup` and `-ContainerGroupName`. For Windows Sandbox, `-ContainerId` is the exact host process ID returned by the start script.

Stopping the agent container/process causes its clean unregister logic to run. Do not use broad name-based process killing.

### Preview and then delete a managed project

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -DeleteProject -WhatIf
```

After separate destructive authorization, run the same command without `-WhatIf`:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -DeleteProject
```

`-DeleteProject` requires the project description marker `[AZ400-DEMO-MANAGED]` for the exact scenario. `-AllowExistingProject` never bypasses that protection for deletion. `-WhatIf` is the mandatory preview; normal execution still uses `SupportsShouldProcess`/`ConfirmImpact=High`.

For `-Scenario Both`, reset `<Project>-OrderOps` with `NorthwindOrderOps` and `<Project>-eShop` with `ContosoEShop` as two separate operations.

## Expected Proof

- Scoped cleanup recycled only the matching tagged scenario work items, or project deletion removed only the managed project reviewed by `-WhatIf`.
- The captured sandbox agent is offline/unregistered; no other same-pool agent was stopped.
- No class PAT, real org name, tenant ID, or internal package index was written to the repo.

## Transition or Rollback Cue

If deletion is still pending or the scope is uncertain, stop. Keep the project and use only `-WhatIf` until the organization, project, scenario marker, and resource ID are independently confirmed. Azure resources require separate Terraform/Bicep cleanup authorization; Reset does not own them.
