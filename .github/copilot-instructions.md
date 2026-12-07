# Repository instructions

## Architecture

This is an AZ-400 course reference and collection of independent Azure teaching
demos. The root `README.md` is the HackMD-style attendee course reference and
tracks the current eight-learning-path AZ-400T00-A structure. `AZ-400.md` is a
preserved historical reference snapshot; do not update it as the current course
page. `LAB.md` contains the current `mslearn-devops` entry points plus historical
lab links and troubleshooting. `docs\teaching-guide.md` is the trainer-only
preparation guide for the public repository and must not contain private tenant,
subscription, credential, or internal courseware details.

- `TERRAFORM\MAIN.tf` supplies the provider, variables, shared locals and resource
  group for the top-level `MOD*.tf` files. Together they provision storage, a
  Windows VM with IIS and networking, App Service, and AKS with ACR. In
  `MOD09C.tf`, the AKS kubelet identity receives `AcrPull` on the registry.
- `TERRAFORM\TEMP` holds additional lab configurations that reference the parent
  stack's locals and resource group. They are neither standalone modules nor
  automatically loaded by the parent. Integrating them requires checking missing
  locals and duplicate resource addresses, then validating the combined stack.
- `DEMO\Mxx` and `AKSDEMO` contain independently run teaching snippets.
  `DEMO\M07\TERRAFORM.tf` is a separate Terraform root using AzureRM `~>2.0`;
  the main `TERRAFORM` stack uses `~>3.0`. Keep their provider contexts separate.
- `PULUMI` is an independent Azure Native C# stack, not an application frontend.
  `Program.cs` calls `Deployment.RunAsync<MyStack>()`; `MyStack.cs` creates its
  own resource group, App Service plan and web app. The project targets
  `netcoreapp3.1` and references `Pulumi.AzureNative` 1.31.0.

## Build and validation commands

Run these commands from the repository root in PowerShell.

### Terraform

Check formatting for the active stack, or just one changed file:

```powershell
terraform -chdir=TERRAFORM fmt -check
terraform fmt -check .\TERRAFORM\MOD08.tf
```

Initialize providers before validating configuration:

```powershell
terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
```

Initialization downloads providers. For changes to the standalone
`DEMO\M07\TERRAFORM.tf`, run initialization and validation with
`-chdir=DEMO\M07` instead. Keep formatting scoped to changed files; recursive
formatting also reaches the inactive `TEMP` examples.

### Pulumi

```powershell
dotnet build .\PULUMI\AZ-400.csproj
```

Building requires an SDK that supports the target framework and access to NuGet
dependencies on first restore. Use the Pulumi project directly:
`DEMO\AZ400.sln` references an absent `SimpleWeb\SimpleWeb.csproj`.

### Course links

Prepare `urls.txt` with one `label | url` or URL per line, then run:

```powershell
uv run --no-project .github\skills\course-prep\scripts\link_check.py urls.txt
```

For a single-link check, supply a file containing only that entry. The checker
uses Python's standard library and makes network requests. Inspect the reported
status, final URL, title and video channel; HTTP failures do not produce a
failing process exit code.

## Conventions

- Course `Mxx` headings, `DEMO\Mxx` folders and Terraform `labXX` labels are
  separate numbering schemes. Match by topic, not number: `M07` denotes
  dependency management in `README.md`, IaC in `DEMO`, and storage in Terraform.
- The main stack shares `local.labXX_name`, `local.random_str` and
  `environment = local.group_name` tags. Preserve the existing
  `azurerm_resource_group.az104` resource address when editing dependent labs;
  its Azure name is derived from `group_postfix`, despite the historical label.
  The name suffix currently comes from a fixed local, not the declared random
  resources; check global name availability before a deployment.
- The VM consumes `local.user_name` and `local.user_passowrd` from `MAIN.tf`.
  Changing the similarly named input variables alone does not change its
  credentials. Preserve the `user_passowrd` spelling across dependent references.
- Read snippets before executing them: `.azcli` files mix Bash continuations
  and PowerShell variables, and deployment targets are often hardcoded.
  `DEMO\TestifyZeroDowntime.ps1` is a long-running HTTP polling demo against a
  hardcoded website, not a test-suite entry point. Obtain explicit authorization
  for cloud deployments or teardown rather than using them as static checks.
- Preserve HackMD YAML frontmatter (`image`, `tags`, `GA`) in `README.md`,
  `AZ-400.md`, and `LAB.md`. Keep the original course-instance metadata
  (`Date`, `Course ID`, survey, Skillable training key, personal course images,
  Whiteboard, OneNotes, and contact details) unchanged unless the user requests
  a new delivery-specific refresh.
- Keep the attendee Lab `### Instruction` section limited to the current hosted
  index plus its single archive. Put historical lab sites in a separate legacy
  section. Comment retired or dead links with `<!-- ... -->` instead of deleting
  their history, and never nest HTML comments.
- The current course uses eight `M01`-`M08` Learning Paths. `DEMO\Mxx`,
  `TERRAFORM\MODxx`, and historical lab numbers are separate numbering schemes;
  match by topic rather than number.
- For course refreshes or demo preparation, load
  `.github\skills\course-prep\SKILL.md` and the reference for the phase being
  performed. Adapt its templates to this checkout rather than incidentally
  restructuring files or upgrading providers. Its course-document workflow
  separates attendee material from trainer deployment details and verifies link
  destinations, titles, locales and official Microsoft video channels.
