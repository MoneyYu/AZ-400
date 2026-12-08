# Northwind OrderOps Terraform Backup Environment

> English is the primary version. [Traditional Chinese](README.zh-TW.md)

`TERRAFORM\` provisions the trainer backup environment for the active Northwind OrderOps demo. It
uses the familiar layout from `MoneyYu/AZ-104/TERRAFORM`: `MAIN.tf` owns providers, variables,
locals, shared tags, and the resource group; `MOD.tf` contains the lab resources and data-plane
hooks; `OUTPUT.tf` exposes the classroom endpoints.

## What it creates

- Resource group `AZ400-<group_postfix>` with `SecurityControl = "Ignore"`;
- Storage Account, private `attachments` container, and `products` / `orders` tables;
- Standard Azure App Configuration store;
- Key Vault;
- Standard Azure Container Registry;
- Linux App Service Plan and production, staging, and canary slots;
- Log Analytics, workspace-based Application Insights, diagnostic settings, action group, and 5xx
  alert;
- optional one-node AKS cluster when `enable_aks = true`.

All taggable resources use `local.default_tags` from `MAIN.tf`:

```hcl
default_tags = {
  environment     = local.group_name
  SecurityControl = "Ignore"
}
```

This is a course LAB / DEMO environment. Key-based access is intentionally supported for a
straightforward instructor setup; managed identity is also used where it improves the deployment
story.

## Prerequisites

- Terraform `>= 1.5.0`;
- Azure CLI signed in with `az login`;
- PowerShell 7;
- .NET 10 SDK for building the two demo revisions;
- access to create resources in the selected subscription/resource-group boundary.

Choose a unique lowercase `group_postfix` of 1-10 letters or digits. Names such as `1208`, `1208a`,
and `coursea` are valid.

## Validate

Run from the repository root:

```powershell
terraform -chdir=TERRAFORM fmt -check
terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
```

Do not recursively format `legacy\`; it contains intentionally preserved historical examples.

## Preview and deploy

```powershell
az account show --query '{name:name, id:id, state:state}' -o table
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()

terraform -chdir=TERRAFORM plan `
  -var group_postfix=1208

terraform -chdir=TERRAFORM apply `
  -var group_postfix=1208
```

With the default `enable_data_plane = true`, Terraform runs three ordered PowerShell hooks:

1. `scripts\01-seed-data-plane.ps1`
   - uploads invoice and inspection assets;
   - inserts the 12 catalog records and 15 order records;
   - writes App Configuration settings and feature flags;
   - creates the Key Vault demo secret.
2. `scripts\02-deploy-demo-app.ps1`
   - creates a `v1.0.0` baseline package for production;
   - creates a `v1.1.0` candidate package for staging/canary;
   - verifies the deployed versions and Git SHAs through `/api/info`.

   For a full Blue-Green/Canary lesson, set the two real revision inputs before apply:

   ```powershell
   $env:AZ400_BASELINE_GIT_REF = "az400-demo-v1"
   $env:AZ400_CANDIDATE_GIT_REF = "HEAD"
   ```

   The script creates detached temporary worktrees, builds each ref, validates distinct commit
   SHAs, and removes only those temporary worktrees. Without both variables, it still produces a
   working backup from the current revision and clearly warns that the fallback is not a
   two-revision lesson.
3. `scripts\03-warm-telemetry.ps1`
   - waits for `/health/ready` on all three slots;
   - calls `DEMO\APP\scripts\Generate-DemoData.ps1`;
   - creates visible Application Map, KQL, and dashboard data before class.

The hooks use the same sample-data source under `DEMO\APP\sample-data\`; no duplicate JSON data is
maintained in this folder.

## Variables

| Variable | Default | Purpose |
| --- | --- | --- |
| `group_postfix` | required | Unique suffix for `AZ400-<postfix>` and globally named resources |
| `location` | `japaneast` | Classroom region |
| `app_service_sku` | `S1` | Use `P0v3` or `P1v3` if three deployment slots need more capacity |
| `enable_aks` | `false` | Create the optional AKS + AcrPull teaching example |
| `enable_data_plane` | `true` | Seed, deploy, and warm the environment during apply |
| `alert_email` | `""` | Optional email receiver; empty means no email notification |

Example with the optional AKS demo:

```powershell
terraform -chdir=TERRAFORM apply `
  -var group_postfix=1208 `
  -var enable_aks=true
```

## Classroom verification

After apply:

```powershell
terraform -chdir=TERRAFORM output
curl.exe -i https://<production-host>/health/ready
curl.exe https://<production-host>/api/info
curl.exe https://<staging-host>/api/info
curl.exe https://<canary-host>/api/info
```

Expected evidence:

- three slots return `200` from `/health/ready`;
- production `/api/info` reports `v1.0.0`;
- staging and canary `/api/info` report `v1.1.0`;
- the catalog page shows 12 products;
- the order page shows the seeded historical orders;
- invoice PDFs and inspection PNGs open;
- App Configuration flags change UI behavior after refresh;
- Application Insights already contains normal request data.

## Re-run only the data plane

You can call the scripts directly with the Terraform environment names when a cloud apply has already
created the resources:

```powershell
$env:AZ400_RESOURCE_GROUP = "AZ400-1208"
$env:AZ400_APP_NAME = "az400-orderops-1208-ops"
$env:AZ400_DEMO_APP_PATH = if (Test-Path .\DEMO\APP\Northwind.OrderOps.sln) {
  (Resolve-Path .\DEMO\APP).Path
}
else {
  (Get-Location).Path
}

pwsh -NoProfile -File .\TERRAFORM\scripts\01-seed-data-plane.ps1
pwsh -NoProfile -File .\TERRAFORM\scripts\02-deploy-demo-app.ps1
pwsh -NoProfile -File .\TERRAFORM\scripts\03-warm-telemetry.ps1
```

Use `terraform output` to obtain the exact resource names and URLs rather than assuming the suffix.

## Cleanup

```powershell
terraform -chdir=TERRAFORM destroy `
  -var group_postfix=1208
```

Confirm the resource group and postfix before destruction. If a service name remains in soft-delete
state, use a new `group_postfix` for the next class deployment.
