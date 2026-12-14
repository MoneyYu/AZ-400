# Azure DevOps classroom automation

[繁體中文](README.zh-TW.md)

This PowerShell 7 toolkit creates the Boards, Repos, pipeline, environment, feed,
and self-hosted-agent resources used by the AZ-400 classroom demo. All commands
must name the intended `-Organization` and `-Project`.

## Prerequisites

- PowerShell 7
- Azure CLI with the `azure-devops` extension
- `git`
- Azure DevOps permissions for the explicitly selected project

The scripts do not accept a PAT argument or persist one. If
`AZURE_DEVOPS_EXT_PAT` is already set, repository fetch/push passes it only
through the process environment using
`git --config-env=http.extraheader=AZ400_GIT_AUTH_HEADER`. Otherwise Git may use
an existing credential helper; an Entra bearer token is attempted only when
`az account get-access-token` succeeds. `az devops login` is not treated as
Entra authentication.

## Preview before writing

Run from the repository root:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/example `
  -Project EXAMPLE `
  -Scenario Both `
  -DryRun
```

Dry-run performs no Azure CLI process call and writes no output directory.
`-Scenario Both` uses separate projects named `<Project>-OrderOps` and
`<Project>-eShop`.

## Provision

Confirm the empty target first, then create the managed Agile project:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -CreateProject `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

The initializer:

1. validates the committed 300-item scenario dataset;
2. creates or reconciles teams, areas, six sprints, and shared queries;
3. hydrates existing work items in 200-ID batches, then creates each dependency
   wave in parallel: Epics, Features, Stories, Tasks/Bugs;
4. exports the classroom source, creates five historical PRs, and completes them
   before any blocking `main` policy is enabled;
5. provisions the org-level self-hosted pool, this project's queue, pipelines,
   environments, checks, policies, feed, and two live PRs; and
6. runs the read-only verification report.

Use an isolated name for concurrent E2E runs:

```powershell
-AgentPoolName AZ400-E2E-20261214-Pool
```

When overridden, repository setup rewrites the exported
`default: AZ400-SelfHosted-Sandbox` parameter in every pipeline YAML. The
organization pool is created with `autoProvision: false`; only the selected
project queue is authorized.

The five historical PRs are completed before policy setup. The green classroom
feature becomes active PR #1; the draft vulnerable-dependency branch becomes
PR #2, whose Scan 07 evaluation is explicitly queued.

Commit mention linking is an Azure Repos default-on repository setting. The
automation relies on that supported default rather than invoking an
undocumented `repositorySettings` REST location.

## Verify

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\05-Verify-AzDoDemo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

Verification is read-only. It reports counts, PR states, policies, feeds,
pipelines, queue authorization, and online agent capabilities. It fails if the
`production` Branch Control Task Check does not allow exactly
`refs/heads/main`, or if its solo-trainer Approval no longer allows the
requester to approve.

## Reset

Preview always happens before any write:

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -CleanWorkItems `
  -WhatIf

pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -DeleteProject `
  -WhatIf
```

`-DeleteProject` is guarded by the project description marker
`[AZ400-DEMO-MANAGED]`. `-AllowExistingProject` never bypasses that marker for
deletion. Without `-WhatIf`, `SupportsShouldProcess` still honors `-Confirm`.

## Datasets and tests

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -ValidateOnly
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\DatasetGenerator.Tests.ps1 -PassThru"
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\AzDoAutomation.Core.Tests.ps1 -PassThru"
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\AzDoAutomation.Delivery.Tests.ps1 -PassThru"
```

The datasets are deterministic and fictional. Each backlog has 300 items. The
Northwind fixtures preserve the original 12 catalog rows and 15 orders while
generating 120 SKUs and 240 orders; the eShop fixtures contain 120 products,
250 orders, 300 reviews, and 300 backlog items.
