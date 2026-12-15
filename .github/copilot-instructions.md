# Repository instructions

## Architecture

This repository is the AZ-400 course reference and a self-contained, end-to-end trainer demo.

- `README.md` is the attendee-facing HackMD page for the current eight-learning-path course.
  `AZ-400.md` is a preserved historical snapshot and must not become the current course page.
- `LAB.md` contains the current `mslearn-devops` instruction index plus historical links and
  troubleshooting.
- `docs\demo-environment.md` is the primary English Northwind OrderOps operational runbook;
  `docs\demo-environment.zh-TW.md` is its Traditional Chinese translation. The dual-track
  classroom sequence lives in `docs\e2e-demo-walkthrough.md` and
  `docs\e2e-demo-walkthrough.zh-TW.md`.
- `docs\teaching-guide.md` is the trainer-only course-preparation guide. It must not contain
  private tenant, subscription, credential, or internal courseware details.
- `DEMO\APP\` is the active Northwind OrderOps demo:
  - `src\Northwind.OrderOps.Web` is the .NET 10 MVC/API application;
  - `src\Northwind.Pricing` is the separately packable NuGet project;
  - `sample-data\` is the single source of truth for catalogs, orders, backlog data, invoices, and
    inspection images;
  - `workflows-github\` and `azure-pipelines\` are parallel GitHub/Azure DevOps examples;
  - `scripts\Export-ClassDemoRepo.ps1` exports this material into a clean independent class repo.
- `DEMO\ESHOP\` is Track B, the Contoso eShop .NET 10 Clean Architecture demo:
  - `Contoso.eShop.sln` is the solution entry point;
  - `infra\bicep\main.bicep` defines its Azure infrastructure;
  - `scripts\Build-DeployPackage.ps1` and `scripts\Export-EShopDemoRepo.ps1` build the classroom
    deployment package and export a clean independent class repo.
- `DEMO\ADO-AUTOMATION\` is the shared, automated Azure DevOps classroom-provisioning engine:
  - `00-Generate-DemoDatasets.ps1` creates the fictional seed data;
  - `Initialize-Az400Demo.ps1`, `01-Setup-ProjectAndBoards.ps1`, `02-Seed-WorkItems.ps1`,
    `03-Setup-ReposAndPRs.ps1`, `04-Setup-PipelinesAndEnvs.ps1`, `05-Verify-AzDoDemo.ps1`, and
    `Reset-Az400Demo.ps1` provision, verify, and reset the project;
  - `lib\AzDoCli.ps1` centralizes the Azure DevOps CLI wrapper, while `agent\` contains the
    WSLC-first self-hosted sandbox agent kit;
  - `tests\` contains the lean Pester 3.4 dataset, core, delivery, and agent suites.
- `TERRAFORM\` is the active AZ-104-style backup stack. `MAIN.tf` defines provider inputs, shared
  locals, the resource group, and `local.default_tags`. Every taggable Azure resource must use
  `local.default_tags`, including `SecurityControl = "Ignore"`.
- `legacy\` preserves the previous `TERRAFORM\`, `DEMO\`, `AKSDEMO\`, and `PULUMI\` content. Treat
  these files as historical reference only and do not move them back to the active roots.
- The old module numbers under `legacy\DEMO` and `legacy\TERRAFORM` do not match the current
  eight `M01`-`M08` Learning Paths. Match by topic, not by number.

## Build and validation

Run commands from the repository root in PowerShell.

### Northwind OrderOps

```powershell
dotnet restore .\DEMO\APP\Northwind.OrderOps.sln
dotnet build .\DEMO\APP\Northwind.OrderOps.sln -c Release --no-restore
dotnet test .\DEMO\APP\Northwind.OrderOps.sln -c Release --no-build
```

On this workstation, package-manager commands must use the approved local registry through a
command-line `--source` or temporary configuration outside the repository. Never add the internal
proxy URL to tracked files and never change global NuGet/Python configuration. Cloud-hosted runners
use the official public registries.

Build the classroom deployment ZIP through the shared script:

```powershell
.\DEMO\APP\scripts\Build-DeployPackage.ps1 -Version 1.0.0
```

### Contoso eShop

```powershell
# Set $source locally on the workstation; never commit internal registry URLs.
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source $source
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
.\DEMO\ESHOP\scripts\Build-DeployPackage.ps1 -Version 1.0.0 -RestoreSource $source
az bicep build --file .\DEMO\ESHOP\infra\bicep\main.bicep --stdout | Out-Null
```

### PowerShell contract and automation tests

```powershell
$r = Invoke-Pester -Script @(
  '.\DEMO\ADO-AUTOMATION\tests\*.Tests.ps1',
  '.\DEMO\APP\tests\PipelineContract.Tests.ps1',
  '.\DEMO\ESHOP\tests\PipelineContract.Tests.ps1'
) -PassThru
if ($r.FailedCount) { throw "Pester failed: $($r.FailedCount) test(s)." }
```

Validate PowerShell scripts without executing Azure operations:

```powershell
Get-ChildItem .\DEMO\APP\scripts, .\DEMO\ESHOP\scripts, .\DEMO\ADO-AUTOMATION, .\TERRAFORM\scripts `
  -Recurse -Filter *.ps1 |
  ForEach-Object {
    $errors = $null
    [System.Management.Automation.Language.Parser]::ParseFile(
      $_.FullName, [ref]$null, [ref]$errors
    ) | Out-Null
    if ($errors.Count) { throw "$($_.FullName): $errors" }
  }
```

### Terraform

```powershell
terraform -chdir=TERRAFORM fmt -check
terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
```

Never run recursive formatting across `legacy\`; validate only the active `TERRAFORM\` root.
Actual `plan`, `apply`, and `destroy` require separate execution authorization and the target
resource-group/subscription boundary must be explicit.

### Pulumi

Pulumi is now historical reference material under `legacy\PULUMI\`. It targets
`netcoreapp3.1` and is not part of the active demo validation suite.

### Course links

```powershell
uv run --no-project .github\skills\course-prep\scripts\link_check.py urls.txt
```

## Content and documentation conventions

- Preserve HackMD frontmatter (`image`, `tags`, `GA`) in `README.md`, `AZ-400.md`, and `LAB.md`.
- Keep delivery-specific metadata unchanged unless a new course-instance refresh is requested.
- Keep attendee-facing Lab `### Instruction` links limited to the hosted instruction index plus
  one archive. Place historical sites in a separate legacy section and comment retired/dead links.
- New trainer documents are English-primary and have a sibling `*.zh-TW.md` translation.
  `demo-environment.md` must stay operational: include the action, expected screen/result, and
  rollback or recovery cue.
- Keep sample data fictional. Do not copy customer/tenant data into the seed files.
- Binary sample assets require explicit `.gitattributes` entries before they are committed.
- `DEMO\APP\scripts\Generate-DemoData.ps1` and `TERRAFORM\scripts\` use real endpoints and may
  produce cloud traffic. Inspect parameters first and never execute them as static checks.
- For the current demo, `DEMO\APP\` is the one source of truth. Do not duplicate its sample-data JSON
  into `TERRAFORM\`; data-plane scripts should read or copy from that active source.
