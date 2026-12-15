# AZ-400 端到端 Demo 操作手冊

> 繁體中文（臺灣）完整對照版。[English](e2e-demo-walkthrough.md)

本手冊依核准的課堂敘事，帶領講師從 Azure Boards、Repos、Pull Request、CI、六種持續交付策略、Application Insights/KQL，再回到 Boards Bug。下列名稱、Placeholder 與參數均對照此分支的實作；只能在經核准、使用虛構資料且可拋棄的課堂環境執行。

## 安全與記號

- 僅使用 `https://dev.azure.com/<org>` 與其他 `<...>` Placeholder。切勿將真實 PAT、Tenant ID、Subscription 或公司套件索引寫入文件、Pipeline 參數或 Git 歷程。
- 雲端部署、Slot 交換、流量產生、AKS 操作、診斷故障注入與 Project 刪除，皆須先取得明確核准，並確認指定的 Subscription 與資源範圍。
- 課程自動化使用 PowerShell 7、含 `azure-devops` extension 的 `az`，以及 `git`。
- 從課程 Repository 根目錄執行 `DEMO\ADO-AUTOMATION\` 指令。若指令沒有明示 `DEMO\...` 前綴，則應在匯出的課堂 Repository Clone 中執行 `scripts\`、`TERRAFORM\`、`infra\` 與 `azure-pipelines\` 路徑。
- 初始化工具不會把 `az devops login` 視為 Entra Token 來源。只有呼叫者事先設定時，process-local `AZURE_DEVOPS_EXT_PAT` 才會使用；Git 可使用既有 Credential Helper；只有 `az account get-access-token` 成功時才嘗試 Entra Bearer Token。

## 概觀

共用的 Azure DevOps 自動化會為任一 Track 建立相同教學骨架：300 筆 Seed 工作項目、6 個 Sprint、5 個 Area Path、3 個 Team、5 個 Shared Query、5 個已完成的歷史 PR、1 個綠色 Active PR、1 個紅色 Draft PR、13 支 YAML Pipeline、Environment、Project-scoped Feed 與 Self-Hosted Agent Pool。

每次授課選擇一個 Track。`-Scenario Both` 會刻意建立兩個隔離的 Project，而不是混合在同一個 Backlog。

## Track A 與 Track B 比較

| 項目 | Track A：Northwind OrderOps | Track B：Contoso eShop |
| --- | --- | --- |
| 業務情境 | Q4 採購高峰、批量定價正確性、B2B 工業零件 | Q4 假期高峰、購物車放棄、B2C 零售 |
| 應用程式 | `DEMO\APP` .NET 10 MVC/API | `DEMO\ESHOP` .NET 10 Clean Architecture |
| Scenario 值 | `NorthwindOrderOps` | `ContosoEShop` |
| Azure Repos Repository | `NorthwindOrderOps` | `ContosoEShop` |
| Seed 商業資料 | 120 個 SKU、240 筆歷史訂單 | 120 件商品、250 筆歷史訂單、300 則評論 |
| Runtime 基礎架構 | 根目錄 `TERRAFORM\`；Resource Group `AZ400-<postfix>` | `DEMO\ESHOP\infra\bicep\main.bicep`；Resource Group `AZ400-ESHOP-<postfix>` |
| 可打包 Library | `Northwind.Pricing` | `Contoso.eShop.Core` |
| Container Repository | `northwind-orderops` | `contoso-eshop` |
| AKS Deployment 名稱 | `northwind-orderops` | `contoso-eshop` |
| Runtime UI | `/Catalog`、`/Orders`、`/Flags`、`/Orders/New` | `/Catalog`、`/Basket`、`/Checkout`、`/Orders`、`/Experiments` |
| Banner Flag | `BulkDiscountCalculator` | `FreeShippingBanner` |
| Checkout Targeting Flag | `ExpressCheckoutUI` | `CheckoutV2Experiment` |
| Dark Launch | `DarkLaunchRecommendations` | `DarkLaunchSimilarItems` |
| Ring 行為 | `Beta`、決定性 `50`、再到 `100` | `Beta`、`All` 或 `Off`；目前是具名 Persona Targeting，並非 Percentage Ring |
| A/B Experiment 流量 Script | `scripts\Generate-AbExperimentTraffic.ps1` | `scripts\Generate-TrafficAndExperiments.ps1` |
| Azure Monitor 5xx Alert | 由 `TERRAFORM\MOD.tf` 建立 | 目前的 Bicep Stack 不會建立；若需此視覺畫面需另行佈建 |

使用 `-Scenario Both -Project AZ400-ClassDemo` 時，Initializer 會分別使用 `AZ400-ClassDemo-OrderOps` 與 `AZ400-ClassDemo-eShop`。不可把兩個 Project 合併成單一 Sprint 5。

## Pipeline 對照

`DEMO\APP\azure-pipelines\` 與 `DEMO\ESHOP\azure-pipelines\` 各包含相同的 13 個已註冊檔名。Pipeline 名稱就是 YAML 的 Base Name。

| Pipeline | 課堂用途 |
| --- | --- |
| `01-ci-build-test` | CI：只 Build/Test 一次，產生具版本的不可變 ZIP、Manifest 與 SHA |
| `01b-ci-selfhosted-agent-demo` | 以 `demands` 示範 Linux/Windows Carrier 路由 |
| `02-ci-container-acr` | Build/Scan/Push 不可變 ACR Image，並顯示 Digest |
| `03-cd-multistage-slots` | 部署 Staging、核准、交換到 Production 與 Swap Back |
| `03b-cd-blue-green-swap` | 在連續 Zero-Downtime Probe 下執行 Blue-Green Swap/Swap-Back |
| `04-cd-canary-progressive` | 將 CI ZIP 部署至 Canary，依序路由 10%、50%，並清除路由 |
| `04b-cd-feature-flags-ring` | Snapshot、Toggle、Ring Targeting、Dark Launch 與 Restore |
| `04c-cd-ab-testing-experiment` | 產生可量測的 A/B Checkout Session |
| `05-cd-aks-deploy` | AKS Rolling Rollout 或 Revision Undo |
| `06-iac-terraform-bicep` | IaC Validate/Plan/What-if Demo |
| `07-sec-devsecops` | Dependency、License 與 Trivy Filesystem Scan |
| `08-pkg-publish-artifacts` | 發布至 `@Local`、Promote 至 `@Release`，並驗證乾淨 Restore |
| `09-ci-test-bug-feedback` | 受控 5xx 證據、KQL 關聯、Boards Bug 與 Diagnostics Restore |

所有 Linux Run 預設使用 `AZ400-SelfHosted-Sandbox`，並要求 `Agent.OS -equals Linux`。選用 `agentPool=Hosted` 會改用 `ubuntu-latest`，且需要 Hosted Parallelism。

# Step 0 — 課前佈建與 Live Smoke Readiness

## 起始狀態

- 選定 Track A 或 B、未使用的 Project 名稱與唯一 Cloud Postfix。與授權人員確認確切 Azure Subscription/Resource Boundary。
- 安裝 PowerShell 7、Azure CLI、`azure-devops` extension 與 Git。確認執行者可建立指定 Azure DevOps Project、Org-level Agent Pool/Queue 以及必要的 Azure Runtime。
- 準備遮罩輸入的 Agent Pools PAT。此 PAT 只用於 Sandbox Agent 註冊/移除；不得當 Script Argument 傳入，也不得存入 Repository。
- Self-Hosted Sandbox Agent Online 時，不需要 Microsoft-hosted Parallelism。

## 精確動作與 CLI 指令

### 0.1 預覽並佈建 Azure DevOps

從課程 Repository 根目錄先執行無寫入預覽：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-ClassDemo `
  -Scenario Both `
  -DryRun
```

佈建單一 Track；以下以 Track B 為例：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -CreateProject `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

Track A 請改成 `AZ400-OrderOps` 與 `NorthwindOrderOps`。

已實作的 Initializer Switch：

- `-CreateProject`：不存在時建立 Managed Agile Project。
- `-AllowExistingProject`：允許明確指定的非 Marker Project 進行建立/調整；它永遠不能授權 `Reset-Az400Demo.ps1 -DeleteProject`。
- `-AgentPoolName <name>`：建立或重用該 Org-level Pool，並替換 13 支匯出 YAML 中的預設 Pool。
- `-DryRun`：驗證 Dataset 並列出計畫，不呼叫 Azure CLI，也不建立 Output Directory。
- `-SkipGitPush`：在本機匯出課堂 Repository，隨後在 Pipeline/Environment/Delivery 設定前停止。
- `-SkipPipelines`：Push Managed Repo，但略過 Pipeline、Environment、Feed、Branch Policy、Live PR 與交付後驗證。
- `-ThrottleLimit <1-64>`：控制工作項目建立的平行 Wave；預設為 `6`。

Initializer 完成後，Clone Managed Scenario Repository：

```powershell
git clone "https://dev.azure.com/<org>/AZ400-eShop/_git/ContosoEShop" "<class-repository-clone>"
Set-Location "<class-repository-clone>"
```

Track A 使用 Project `AZ400-OrderOps` 與 Repository `NorthwindOrderOps`。

### 0.2 佈建 Azure Runtime

**Track A — Terraform。** 從匯出的 Track A Clone 執行：

```powershell
az account show --query '{name:name,id:id,state:state}' -o table
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()
$postfix = '<unique-lowercase-id>'

terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
terraform -chdir=TERRAFORM plan -var "group_postfix=$postfix"

# 僅在課堂 Subscription/Resource Boundary 核准後執行。
terraform -chdir=TERRAFORM apply -var "group_postfix=$postfix"
# 僅當 Step 9 要 Live 執行時加入：-var enable_aks=true
```

預設 `enable_data_plane=true` 會執行 `scripts\01-seed-data-plane.ps1`、`scripts\02-deploy-demo-app.ps1` 與 `scripts\03-warm-telemetry.ps1`。這些 Script 會 Seed 120 SKU/240 筆 Track A 訂單，並部署 Baseline/Candidate Revision。若要真實兩 Revision 的 Blue-Green 課程，Apply 前請依 `TERRAFORM\README.md` 設定 `AZ400_BASELINE_GIT_REF` 與 `AZ400_CANDIDATE_GIT_REF`。

**Track B — Bicep。** 從匯出的 Track B Clone 執行：

```powershell
$subscription = '<subscription-id>'
$location = '<azure-region>'
$postfix = '<unique-class-postfix>'

az deployment sub what-if `
  --subscription $subscription `
  --location $location `
  --template-file .\infra\bicep\main.bicep `
  --parameters "groupPostfix=$postfix" enableAks=false

# 僅在課堂 Subscription/Resource Boundary 核准後執行。
az deployment sub create `
  --subscription $subscription `
  --location $location `
  --template-file .\infra\bicep\main.bicep `
  --parameters "groupPostfix=$postfix" enableAks=false
```

只有 Step 9 需要 AKS 時才設定 `enableAks=true`。即使 `enableAks=false`，仍會建立 ACR。

Bicep 完成後，從匯出的 Track B Clone 建置並部署 Baseline/Candidate ZIP：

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

不可在 `RestoreSource` 中放入 Credential。

### 0.3 啟動 Self-Hosted Sandbox Agent

返回課程 Repository 根目錄。以遮罩方式讀取 Agent Pools PAT，並保留 Start Script 回傳的確切 Container ID/Name：

```powershell
$env:AZP_TOKEN = Read-Host -MaskInput 'Agent Pools PAT with Agent Pools Read & manage'

$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier WSLC `
  -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox
$agent
$containerId = $agent.ContainerId
```

`WSLC` 是主要的本機 Carrier。它使用 Windows 內建的 `C:\Program Files\WSL\wslc.exe`，在本機 Build Agent Image 並立即註冊，不需要 Docker Desktop 或 ACI Image。若公司 Build 網路需要核准的 Python Index，可加入 `-PipIndexUrl 'https://<approved-python-index>'`；Script 會將它傳成暫時性 Build Secret 並於輸出指令中遮罩。不得在受版控 YAML 或文件中 Hardcode 內部 URL。

其他支援的 Carrier：

```powershell
# Local Docker；只有 Pipeline 02 使用 buildMode=docker 時才掛載 Socket。
$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier Docker -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox -MountDockerSocket

# ACI；私有 ACR Image 需要 Managed Identity Pull Auth，或完整三項 Registry Credential 參數。
$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier ACI -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox `
  -ResourceGroup '<agent-resource-group>' `
  -AgentImage 'az400-selfhosted-agent:latest' `
  -AcrName '<acr-name>' `
  -AcrPullIdentityId '<user-assigned-identity-resource-id>'

# 01b Agent.OS=Windows_NT 路徑的次要 Carrier。
$agent = .\DEMO\ADO-AUTOMATION\agent\Start-SelfHostedAgent.ps1 `
  -Carrier WindowsSandbox -Organization https://dev.azure.com/<org> `
  -Pool AZ400-SelfHosted-Sandbox
```

ACI 使用 Registry Username/Password Pull Auth 時，`-RegistryServer`、`-RegistryUsername` 與 `-RegistryPasswordEnvVar` 必須三者同時提供。不要直接把 Password 當 Argument 傳入。預設 WSLC/Docker Image 帶有 Linux Capability `AZ400_SANDBOX=true` 與 `OS_CARRIER=WSLC|Docker|ACI`；Docker 只有在掛載可用 Socket 時才報告 `DOCKER_DAEMON=true`。

### 0.4 Agent Online 時執行驗證

確認確切的 Pool Agent Online 後執行：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\05-Verify-AzDoDemo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

Track A 改用 `AZ400-OrderOps` 與 `NorthwindOrderOps`。Verifier 是唯讀的，但必須輸出 `Linux sandbox ready: True`；它也會驗證 `production` Approval 可由 Requester 核准，以及 Branch Control 只允許 `refs/heads/main`。

完成以下 **4 項課前 Live Smoke Checklist**：

1. 在 `AZ400-SelfHosted-Sandbox` 上執行 `01-ci-build-test` 與 `07-sec-devsecops`；兩者都不得等待 Microsoft-hosted Capacity。
2. 核准 Azure Service Connection，並確認 `02-ci-container-acr` 使用 `buildMode=acrBuild` 時可執行 ACR Tasks。
3. 確認 Project Build Service 能 Publish 至 `AZ400-Classroom` Feed，也能從中 Restore。
4. 確認 Active 綠色 PR #1 的 CI 01 與 Scan 07 為綠色；Draft PR #2 的 Scan 07 為紅色。不要 Merge PR #2。

列印以下 **一頁式講師狀態卡**，並在整堂課保持顯示：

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

## 預期證據

- 300 個 Scenario 工作項目、4 個 Hero ID、Sprint 5 Remaining Work、3 個 Team、5 個 Area、6 個 Sprint，以及 5 個實作的 Shared Query：`Active Sprint Work`、`High-Priority Bugs`、`Technical Debt Backlog`、`CD Strategy Readiness`、`Security and Quality Items`。
- 5 個完成的歷史 PR；Active 綠色 `PR #1: Show Q4 checkout banner`；Draft `PR #2: Demonstrate vulnerable dependency scan`。
- 13 支 Pipeline、`AZ400-Classroom` Project Feed、必要 Environment/Check，以及 Online Linux Sandbox Agent。
- Production 提供 Baseline `v1.0.0`；Staging 與 Canary 提供 Candidate；`/health/ready` 為 200，`/api/info` Identity 正確。
- UI 與 API 可看見 Track A 或 B 的 Seed 數量。

## 轉場或 Rollback 提示

保持 Agent Online，保護 `$containerId` 與狀態卡；註冊完成後才從 Shell 移除 PAT：

```powershell
Remove-Item Env:\AZP_TOKEN -ErrorAction SilentlyContinue
```

若此時必須停止，不要以廣泛 Process Name 手動刪除 Container。只停止確切擷取到的 Target：

```powershell
.\DEMO\ADO-AUTOMATION\agent\Stop-SelfHostedAgent.ps1 `
  -Carrier WSLC -ContainerId $containerId
```

# Step 1 — Azure Boards

## 起始狀態

選定 Project 已佈建、Agent Online，且講師狀態卡已有 4 個 Hero ID。

## 精確動作與 CLI 指令

1. 開啟 **Boards → Backlogs**。在 300 個工作項目的階層中，從 Epic 展開至 Feature、User Story、Task。
2. 開啟 **Boards → Sprints → Sprint 5**。顯示 Active 工作與預先 Seed 的 Remaining Work 以呈現 Burndown，接著對比 `Sprint 4` 已完成歷程與 `Sprint 6` Planned Backlog。說明 Velocity 會依實際關閉日期計算，不可承諾固定 Seed 日期能產生預設 Velocity。
3. 開啟 **Boards → Queries → Shared Queries**，執行 5 個實作的 Query：`Active Sprint Work`、`High-Priority Bugs`、`Technical Debt Backlog`、`CD Strategy Readiness`、`Security and Quality Items`。
4. 開啟 `HERO-FEATURE`、檢視 Acceptance Criteria，將狀態從 `New → Active`，使用 **Create a branch** 建立 `feature/q4-checkout-banner`。
5. 簡短指出其他 Hero：`HERO-HOTFIX`（`hotfix/tax-rounding`）、`HERO-TECHDEBT`（Azure Artifacts）與 `HERO-QUALITY`（Draft PR 紅色 Quality Gate）。

選定 Hero 的選用 CLI 證據：

```powershell
az boards work-item show `
  --organization https://dev.azure.com/<org> `
  --project <project> `
  --id <HERO-FEATURE-ID> --output table
```

## 預期證據

- Portfolio Backlog 含 300 個有意義階層的項目、5 個 Area、Sprint 5 Active Task 的 Remaining Work，以及 4 個容易找到的 Hero。
- `HERO-FEATURE` 已為 Active，且有 Remote `feature/q4-checkout-banner` Branch。

## 轉場或 Rollback 提示

把 Hero ID 記到狀態卡。若 Branch 尚未建立，Step 2 前先從 `main` 在 Azure Repos 建立；Live Path 不可重用預先 Seed 的 `feature/preseeded-q4-banner`。

# Step 2 — Azure Repos

## 起始狀態

Remote 已有 `feature/q4-checkout-banner`，並已準備好匯出 Repository 的 Local Clone。

## 精確動作與 CLI 指令

1. 開啟 **Repos → Branches**：展示 `main`、`release/1.0`、`hotfix/tax-rounding`、Pre-seeded Feature Branch 與 Live Feature Branch。
2. 展示 `main` Policy：至少 1 位 Approver、`creatorVoteCounts=true`、Linked Work Item、Comment Resolution、允許 Squash/Merge（不允許 Rebase）、CI 01 與 Scan 07 Build Validation。
3. 確認 Local Remote 是 Azure Repos，接著 Fetch 與切換 Branch：

```powershell
Set-Location '<class-repository-clone>'
git remote -v
git fetch origin
git switch feature/q4-checkout-banner
```

4. 修改一段可見的 Release Banner 文字，並補一個聚焦 Test。Stage 後使用 Azure Repos 原生工作項目 Mention 建立 Commit：

```powershell
$heroStoryId = '<HERO-FEATURE-ID>'
git add <changed-files>
git commit -m "feat: add Q4 checkout banner #$heroStoryId"
git push -u origin feature/q4-checkout-banner
```

`#<ID>` 是 Azure Repos 原生 Mention。`AB#<ID>` 用於 GitHub/Azure Boards 整合，不在此示範。

## 預期證據

- 直接 Push 到 `main` 被 Policy 阻擋。
- Feature Branch 有新 Commit。
- Commit 本身出現在 `HERO-FEATURE` → Development，而不只是未關聯的 Branch。

## 轉場或 Rollback 提示

保留 Feature Commit 與 Hero ID。若課程時間不足而改走 Fast-Track，不要同時 Push Live 與 Pre-seeded Branch；放棄 Live Edit，Step 3 改用 Pre-seeded 綠色 PR。

# Step 3 — Pull Request 與 Quality Gate

## 起始狀態

Live Feature Branch 已有 Commit，或講師已選擇 Pre-seeded Fast-Track Fallback。`main` Policy 與兩項 Build Validation 都已啟用。

## 精確動作與 CLI 指令

1. **Live Path：**從 `feature/q4-checkout-banner` 建立指向 `main` 的 PR，連結 `HERO-FEATURE`，留下並 Resolve 一個 Review Comment，Approve 後選擇 **Squash Merge**。勾選 **Complete associated work items after merging**。
2. **Fast-Track Path：**開啟已預先佈建、標題為 `PR #1: Show Q4 checkout banner` 的綠色 PR；Source Branch 是 `feature/preseeded-q4-banner`。其中已有 Hero Edit，且不會和 Live Branch 相撞。
3. 開啟 Draft `PR #2: Demonstrate vulnerable dependency scan`，Source Branch 是 `demo/vulnerable-dep-pr`。展示紅色 `Scan 07` Evaluation；保持 Draft，絕不 Merge。
4. 開啟 **Repos → Commits**，對比 5 個完成的歷史 PR：其中混有 Squash Merge 與 Merge Commit。
5. 回到選定的綠色 PR，確認 CI 01 與 Scan 07 為綠色；依 Solo-Trainer 規則（`creatorVoteCounts=true`）Approve，並以 Squash Merge Complete。

自動化中的 `PR #1` 與 `PR #2` 是 PR Title 的講師標籤。因為先建立 5 個歷史 PR，Azure 中真正的數字 PR ID 可能較大。

## 預期證據

- Live/Fast-Track 綠色 PR 以單一乾淨 Squash Commit 完成到 `main`。
- `HERO-FEATURE` 自動轉到 Agile 完成狀態。
- `main` 上觸發 Post-merge `01-ci-build-test` Run。
- Draft PR #2 仍被紅色 Scan 07 Gate 阻擋。

## 轉場或 Rollback 提示

不要 Revert 綠色 PR。若放棄 Live Route，只關閉那個未 Merge 的 PR，並在狀態卡註明改走 Pre-seeded Path。絕對不使用 Draft PR #2 交付。

# Step 4 — CI、Self-Hosted Agent、Artifact、Image 與 Package

## 起始狀態

綠色 PR 已 Merge；因此 Post-squash `main` 的 `01-ci-build-test` Run，是所有後續 App Service CD 步驟唯一的 Build-once Source。

## 精確動作與 CLI 指令

### 4.1 使用 `01` 只 Build 一次

開啟 Post-merge `01-ci-build-test` Run，不要使用較早的 PR Validation。展示：

- Release Build 與 NuGet Cache；
- Tests/TRX；
- Cobertura Coverage；
- `drop` 內的一個不可變 ZIP 與 Manifest；
- `version=auto` 時的版本 `1.1.<01-BuildId>`；
- 完整 40 字元 Source SHA 與 ZIP SHA-256。

把 01 Run ID、ZIP Version、完整 Source Commit 與 ZIP SHA 記到狀態卡。

### 4.2 使用 `01b` 聚焦 Sandbox Agent

執行 `01b-ci-selfhosted-agent-demo`：

- `targetCarrier=Linux` 要求 `Agent.OS -equals Linux`。
- `targetCarrier=WindowsSandbox` 同時要求 `Agent.OS -equals Windows_NT` 與 `OS_CARRIER -equals WindowsSandbox`。
- 使用 Step 0 選定的相同 `agentPool`。

開啟 **Project Settings → Agent Pools → `<pool>`**，比較 `AZ400_SANDBOX=true`、`OS_CARRIER`、`Agent.OS`，以及 Docker Socket 模式的 `DOCKER_DAEMON=true`。

### 4.3 使用 `02` Build/Scan Container

針對確切已 Merge 的 `main` Commit 執行 `02-ci-container-acr`，設定：

- `azureServiceConnection=<azure-service-connection>`；
- `acrName=<acr-name>`；
- `acrLoginServer=<acr-login-server>`；
- `version=<the-01-ZIP-version>`，使 Image Metadata 與 Package Version 一致；
- 主要 Carrier 使用 `buildMode=acrBuild`；只有具備 `DOCKER_DAEMON=true` 的 Agent 才選 `docker`；
- 僅 Track B：`restoreSource=auto` 或核准且不含 Credential 的 NuGet Source。

`acrBuild` 使用 `az acr build`，取得確切 Digest，並以原生 Trivy Scan Remote Digest；不需要 Local `docker` 或 `az acr login`。記錄已 Push 的 `sha256:<digest>` Image Reference。

### 4.4 使用 `08` Publish/Consume Versioned Package

執行 `08-pkg-publish-artifacts`，設定：

- `feedName=AZ400-Classroom`；
- `organizationUrl=https://dev.azure.com/<org>`；
- `project=<project>`；
- `version=<unused-semver>`（只有尚未存在時，才可使用預設 `1.1.0-beta.1`）；
- `promoteToRelease=true`。

Track A 打包 `Northwind.Pricing`；Track B 打包 `Contoso.eShop.Core`。Pipeline 將 Package Push 到 `@Local`、加入 `@Release` View、建立乾淨隔離 NuGet Cache、從選定 View Restore，並 Build Package-mode Consumption。它不會部署應用程式。Promotion 無法復原，既有版本也不會被靜默取代。

## 預期證據

- 有一個 01 Run ID 與一個確切 ZIP/Version/Source SHA 供 CD 使用，不進行後續 Rebuild。
- 01b 路由至預期 Carrier，且不等待 Hosted Agent。
- 02 產生通過 Trivy Scan、以 Digest Pin 的 ACR Image。
- 08 展示 `@Local → @Release` 與 Clean-cache Package Restore/Build。
- 狀態卡記錄對應相同 Source SHA 的 ZIP Identity 與 Container Digest Identity。

## 轉場或 Rollback 提示

Step 5–7 不得 Rebuild。每次 CD 都必須使用已記錄的 01 Run。若 02 或 08 失敗，不要把未驗證的 CI ZIP/Digest 寫入狀態卡；修正 Permission 或 Input 後只重跑該 Manual Pipeline。

# Step 5 — CD Strategy 1：Multi-Stage Environment 與 Approval

## 起始狀態

Production 是 Baseline `v1.0.0`，Staging 已有 Step 4 Candidate，且已知道 Step 4 確切的 01 Run ID。

## 精確動作與 CLI 指令

1. 以 `action=deploy` 與指定 App 的 Resource 值執行 `03-cd-multistage-slots`。
2. 在 `ciBuild` Resource Picker 中，選擇 Step 4 確切的 `01-ci-build-test` Run。YAML 宣告 `source: 01-ci-build-test`；不要接受較新的不相關 Run。
3. 觀察 `DeployStaging` 下載並驗證 ZIP。Template 要求 `/health/ready` 為 200，且 `/api/info` 符合所選 Run 的完整 `sourceCommit` 與 Manifest Version。
4. 觀察 `PromoteProduction` 暫停在 `production` Environment Approval。Solo-Trainer 設定為 `requesterCannotBeApprover=false`，Branch Control Task Check 只允許 `refs/heads/main`。
5. Live Approve。Pipeline 將 `staging` 交換到 `production`，再執行 Post-swap Smoke Test。
6. 開啟 Production 網站，指出不受 Gate 控制的 Q4 Release Announcement Banner。

## 預期證據

- 相同 Step 4 ZIP 先到 Staging、通過 Semantic Gate，再在 Manual Approval 後到 Production。
- Production `/api/info` 顯示 Candidate SHA/Version；Staging 顯示前一版 Production Baseline。
- Production 立即顯示 Hero Banner。

## 轉場或 Rollback 提示

**5 → 6：**先 Swap Back，恢復 Blue-Green 所需起始狀態，再驗證兩個 Slot：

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

在 Production 是 Baseline SHA、Staging 是 Step 4 Candidate SHA 之前，不要開始 Step 6。

# Step 6 — CD Strategy 2：Blue-Green Slot Swap

## 起始狀態

Production/Blue 是 Baseline；Staging/Green 是 Step 4 確切 Candidate。完整 SHA 與 Baseline/Candidate Version 已記在狀態卡。

## 精確動作與 CLI 指令

執行 `03b-cd-blue-green-swap`，設定：

- `action=deploy`；
- 在 `ciBuild` Picker 選擇 Step 4 的 `01-ci-build-test` Run；
- `azureServiceConnection`、`resourceGroup`、`webAppName`、`productionBaseUrl`；
- `expectedBaselineSha=<baseline-full-sha>`；
- `expectedBaselineVersion=<baseline-version>`；
- `expectedCandidateSha=<Step-4-candidate-full-sha>`。

Deployment Job 會先驗證兩個 Slot，才啟動背景 `scripts\Invoke-DemoTraffic.ps1` Probe；Job 會確認 Probe Ready 後才執行：

```text
az webapp deployment slot swap --slot staging --target-slot production
```

Cutover 後，使用相同 01 Run，以 `action=rollback` 再跑同一 Pipeline。Rollback 會驗證 Staging 現在持有確切 Baseline，再啟動 Probe、Swap Back，最後驗證 Production Baseline。

## 預期證據

- Live Probe 在 Response 切換時只觀察到 Baseline/Candidate 的 SHA/Version Pair。
- Probe 回報 100% 成功的 Validated Traffic，沒有 Failed Request、Timeout 或 5xx。
- `action=rollback` 以相同 Zero-Failure Probe 從 Candidate 切回 Baseline，並恢復舊 Staging Identity。

## 轉場或 Rollback 提示

若 Deploy 或 Rollback 失敗，在 Step 7 前先停下，檢查 Production 與 Staging 的 `/api/info`。Pipeline 不會猜測哪個 SHA 是 Baseline；確認 Staging 的 Baseline 後，再以明確 `expectedBaselineSha`/Version 執行 Rollback Action。

Step 6 應以 Production=Baseline、Staging=Candidate 結束，供 Canary 使用。

# Step 7 — CD Strategy 3：Canary 漸進式曝露

## 起始狀態

Production 是 Baseline，Staging 仍是 Candidate，Canary Routing 已清除，Step 4 的 01 Run 仍是 Build-once Source。

## 精確動作與 CLI 指令

1. 使用 `action=route` 及 Step 4 確切 01 Run，執行 `04-cd-canary-progressive`。
2. 輸入 Baseline/Candidate 完整 SHA、`expectedBaselineVersion`、Resource 值與 `productionBaseUrl`。
3. `DeployCanary` 驗證 Baseline，將選定 ZIP 部署到 `canary` Slot。
4. `Canary10` 路由 10%，`Canary50` 路由 50%。內附 Traffic Script 會依 Slot/SHA 輸出 Histogram。
5. 以 `action=rollback` 示範立即復原。Automatic Failure Rollback 與 Manual Rollback 都使用未受保護的 `canary-rollback` Environment。

等價的直接清除指令：

```powershell
az webapp traffic-routing clear `
  --resource-group '<resource-group>' --name '<webapp-name>'
```

清除後會立即恢復 100% Production Routing。

## 預期證據

- `canary` 出現 Step 4 確切 Candidate。
- 加權觀測 Histogram 約從 90% Baseline/10% Candidate 移動至 50%/50%。
- Rollback 回到 0% Canary、100% Production。

## 轉場或 Rollback 提示

**7 → 8：**清除 Routing、證明只由 Production 提供流量，再 Promote 相同 Candidate，讓 Step 8 與 10 使用 Production 上最新 Build：

```powershell
az webapp traffic-routing clear `
  --resource-group '<resource-group>' --name '<webapp-name>'

.\scripts\Invoke-DemoTraffic.ps1 `
  -BaseUrl 'https://<production-host>' -MaxRequests 15 `
  -ExpectedSlots production -RequireSlot production -FailUnderPercent 100

# Canary 目前持有 Step 4 確切 Candidate。
az webapp deployment slot swap `
  --resource-group '<resource-group>' --name '<webapp-name>' `
  --slot canary --target-slot production
Invoke-RestMethod 'https://<production-host>/api/info'
```

若 Identity 不符合狀態卡，以 `04` 的 `action=rollback` 復原；不要帶著陳舊 Mixed Routing 繼續。

# Step 8 — CD Strategy 4：Feature Flag、Ring Targeting 與 Dark Launch

## 起始狀態

Canary Routing 已清除，Production URL 提供 Step 4 Candidate，課堂正處於獨占的 App Configuration 維護時段。

## 精確動作與 CLI 指令

### 延後前置條件：Data-plane RBAC

課前先將 **Azure App Configuration Data Owner** 角色授予 Pipeline/Service Connection Principal，Scope 是確切的課堂 App Configuration Store。`04b` 使用登入驗證執行 `az appconfig kv` Read/Write，無法自行建立此 Role Assignment。App Runtime Identity 需要 IaC 已佈建的 Data Reader。

1. 在任何 Portal 或 Pipeline 修改前，先以 `action=snapshot` 執行 `04b-cd-feature-flags-ring`。記錄 Pipeline Run ID 作為 Recovery Snapshot。Track B Live Demo 必須明確選 `slot=production`。
2. 開啟 Runtime Flags Page：Track A 使用 `/Flags`，Track B 使用 `/Experiments`。確認 Banner/Discount、Experiment Flag 與 Dark Launch 初始為 Off。
3. 以 `action=toggle-banner`、`targetState=enabled` 執行：
   - Track A：`BulkDiscountCalculator`；
   - Track B：`FreeShippingBanner`。
4. 以 `action=promote-ring` 示範 Targeting：
   - Track A：`ring=Beta`、接著 `50`、再到 `100`；使用免登入 Persona Switcher 展示 `beta`、`alice`、`bob` 行為。
   - Track B：`ring=Beta`、再到 `All`；`Off` 是明確 Rollback Target。實作是針對具名 `beta` Persona 或全部使用者，勿描述成 Percentage Rollout。
5. 以 `action=dark-launch`、`targetState=enabled` 執行：
   - Track A：`DarkLaunchRecommendations`；
   - Track B：`DarkLaunchSimilarItems`。
   開啟商品/訂單 Detail Path，顯示可見 UI 不變，但 `/api/info` 與 Telemetry 記錄 Shadow Work。
6. 以 `action=restore`、`snapshotRunId=<snapshot-run-id>` 恢復原始 Snapshot。Track B 變更/Restore 後會 Restart 選定的 Production Slot，因為 App Configuration 值由 Platform Reference 注入；輪詢 `/api/info` 前要等待 Restart Ready。

## 預期證據

- Pipeline Artifact 記錄 Before-state。
- Banner/Discount 在沒有新 ZIP 或 Container Build 的情況下 Live 變更。
- Targeting 依 Persona/Ring 明顯改變。
- Dark Launch 執行，但使用者可見流程不變。
- Restore 讓 `/api/info` 回到已知預設值。

## 轉場或 Rollback 提示

原始 Snapshot 尚未 Restore 並驗證前，絕不開始 Step 10。Flag Mutation 不是多 Key Atomic Transaction；若部分失敗，必須使用 Saved Artifact、獨占時段及明確 Restore。Track B Restore 後還要做最後的 Production Slot Readiness Check。

# Step 9 — CD Strategy 5：AKS Rolling Deployment 與 Undo

## 起始狀態

此步驟為選用。AKS 已啟用，Cluster 有一個 Ready 的既有 Deployment Revision 與可達 Service，狀態卡也已有該 Revision、Baseline SHA 與 Step 4 Image Digest。若未佈建 AKS，只展示 `infra\k8s\deployment.yaml` 與預演 Log；不要排入必然失敗的 Deployment。

## 精確動作與 CLI 指令

1. 檢查 `infra\k8s\deployment.yaml`：`RollingUpdate`、`maxSurge: 1`、`maxUnavailable: 0`、Startup/Readiness/Liveness Probe。
2. 連線至核准的 Cluster，記錄目前 Deployment Revision：

```powershell
az aks get-credentials -g '<resource-group>' -n '<aks-name>' --overwrite-existing
$deployment = if ('<track>' -eq 'A') { 'northwind-orderops' } else { 'contoso-eshop' }
kubectl get deployment $deployment -o jsonpath='{.metadata.annotations.deployment\.kubernetes\.io/revision}'
```

3. 使用 `action=deploy` 執行 `05-cd-aks-deploy`，輸入 `image=<registry>/<repository>@sha256:<digest>`、完整 Candidate/Baseline SHA、`previousRevision=<recorded-revision>` 與核准且可達的 `aksBaseUrl`。
4. Pipeline 執行 `kustomize edit set image`、套用 `infra\k8s`、等待 `kubectl rollout status`，並驗證 `/api/info`。
5. Rollout 期間持續對 AKS Service URL 送流量。接著以 `action=rollback` 再跑相同 Pipeline；它會執行 `kubectl rollout undo --to-revision=<previousRevision>`，再檢查 Baseline SHA。

## 預期證據

- Pod 依 `maxSurge: 1` / `maxUnavailable: 0` 替換，Probe 無失敗。
- `/api/info` 從 Baseline SHA → Candidate SHA → Baseline SHA。
- Revision Undo 的運作方式，與 App Service Slot Swap、Canary Traffic Routing 明顯不同。

## 轉場或 Rollback 提示

失敗的 Rollout 只處理 AKS Track。使用已記錄且相容的 Revision、`action=rollback`，驗證 Readiness，接著回到 App Service Production URL 執行 Step 10。不可 Rollback 至不相容的 eShop Order-reader Revision。

# Step 10 — CD Strategy 6：A/B Testing 與 Closed-Loop Feedback

## 起始狀態

- App Service Production（不是 AKS/Canary）提供 Step 4 Candidate SHA。
- Canary Routing 為 0%，且 Step 8 已 Restore Flag Snapshot。
- Application Insights/Log Analytics 已連線；狀態卡中的 Production Origin、SHA 與 Version 一致。

## 精確動作與 CLI 指令

### 10.1 啟用 Experiment 並預覽 A/B

先記錄目前的 Experiment App Settings，再設定與 `04c-cd-ab-testing-experiment` 相同的 Run ID：

```powershell
az webapp config appsettings list `
  -g '<resource-group>' -n '<webapp-name>' `
  --query "[?name=='CheckoutExperiment__Enabled' || name=='CheckoutExperiment__RunId']"

az webapp config appsettings set `
  -g '<resource-group>' -n '<webapp-name>' `
  --settings CheckoutExperiment__Enabled=true CheckoutExperiment__RunId=q4-demo-01
```

開啟以下 **講師 Preview**：

- Track A：`/Orders/New?variant=A` 與 `/Orders/New?variant=B`。
- Track B：`/Checkout?variant=A` 與 `/Checkout?variant=B`。

Preview Request 會標為 `isPreview=true`，排除於 Experiment Impression/Conversion；但送出 Preview Order 仍會建立真實的虛構 Demo Order。

### 10.2 使用 `04c` 產生 Measured Traffic

執行 `04c-cd-ab-testing-experiment`，設定：

- `productionBaseUrl=https://<production-host>`；
- `experimentRunId=q4-demo-01`；
- `sessions=200` 或更多；
- Track B 使用 Pipeline 參數 `completeEvery=5`；Track A 使用已實作的 `Generate-AbExperimentTraffic.ps1` Completion Pattern。

Script 會在相同 Production SHA 與 Flag Configuration 上，產生不同 Cookie-backed Session。這份流量用來驗證 Telemetry/Event/Summary/KQL Wiring；它是 Synthetic Scripted Traffic，不能當作使用者 Uplift 的科學證據。

Track A 會把已提交的 `observability\kql-queries.kql` 寫成 Pipeline 的 `experiment-kql` Artifact。Ingestion 後執行 Query 8，依 Variant 比較 Distinct Session、Conversion、Conversion %、Average Order Value 與 Checkout Duration。

目前實作的準確度注意事項：

- Track A 已提交的 Query #8 目前只報告 **Average** Checkout Duration，沒有 Checkout P95。若課程選定 P95，應另建並審核 Percentile Query，不能宣稱 Query #8 已提供。
- Track B 會發出 `eshop.experiment.impression`、`eshop.experiment.conversion`、`eshop.order.value`、`eshop.experiment.checkout_duration_ms`，且 `/api/experiments/summary` 可用。目前 `DEMO\ESHOP` Tree 沒有相同用途、已提交的 KQL 檔案；因此不可宣稱 Track B 已有 KQL Artifact。若要展示 Portal Comparison，需先另行準備並核准對應 KQL。

### 10.3 使用 `09` 關閉 Telemetry → Boards Loop

**延後前置條件 — 可信且預先烘焙的 CLI Extension。** Pipeline 09 固定使用：

```text
AZURE_EXTENSION_DIR=/opt/az400/azure-cli-extensions
AZURE_EXTENSION_SYS_DIR=/opt/az400/azure-cli-extensions
AZURE_EXTENSION_DEV_SOURCES=/opt/az400/azure-cli-extensions/.disabled-dev-sources
AZURE_EXTENSION_USE_DYNAMIC_INSTALL=no
```

每個合格 Linux Agent 都必須預先存在此 Directory，內含核准的 `azure-devops` 與 `log-analytics` Extension；Agent 必須可讀但不可寫，路徑元件不得含 Symbolic Link，且整體由不可變 Build/Reimage 程序控制。目前 Agent `Dockerfile` 實際設定 `/opt/az-extensions`，且只加入 `azure-devops`；因此，除非修改並重建 WSLC Agent Image，在確切 `/opt/az400/azure-cli-extensions` 路徑 Pre-bake 兩個 Extension，否則 `09` 尚未達到 Live-ready。這是 Agent Image 的延後前置條件，不是 Runtime Pipeline Switch。

另外，將 Service Connection 授權至指定 Web App 與 Log Analytics Workspace，並授予 Project Build Service 在選定 Area 與 `Sprint 5` 建立 Bug 的權限。

以有效值執行 `09-ci-test-bug-feedback`：

- `azureServiceConnection`、`resourceGroup`、`webAppName`、`productionBaseUrl`；
- `organizationUrl=https://dev.azure.com/<org>`、`project=<project>`；
- `areaPath=<project>\<team-area>`；
- `iterationPath=<project>\Sprint 5`；
- `workspaceId=<log-analytics-workspace-guid>`；
- `appInsightsResourceId=<full-application-insights-resource-id>`；
- `faultCount=6`，讓示範時段明確超過 5 次受控 5xx Request。

Script 會記錄原始 `Diagnostics__EnableSimulation` 值與 Sticky State，暫時設為 true，等待 `/health/ready` 與 Production Diagnostics Readiness，送出確切 `faultCount` 次受控 500，等待完全關聯的 KQL Evidence，最後才以 `az boards work-item create` 建立 Bug。它會在獨立 Cleanup Budget 內 Restore 並驗證原始 Diagnostics Setting。

開啟輸出的 Bug URL，再開啟 **Boards → Queries → Shared Queries → High-Priority Bugs**。Track A 還可顯示由 Terraform 佈建的 Metric Alert（5 分鐘內 `>5` 次 HTTP 5xx、每分鐘評估）；Track B 若要此視覺畫面，需另外佈建 Alert。

## 預期證據

- `/api/experiments/summary` 與可用的 Portal KQL 顯示同一 SHA 的 Variant-tagged A/B Session。
- `?variant=A|B` Preview 不計入 Measured Experiment Total。
- Pipeline 09 報告確切 W3C Operation/Trace Evidence Count、Sprint 5 的新 Boards Bug ID/URL，以及已驗證的 Diagnostics Restore。
- Infinity Loop 完整閉環：Deployment → Live Telemetry → KQL Evidence → Boards Bug。

## 轉場或 Rollback 提示

A/B 證據完成後，恢復原本的 `CheckoutExperiment__Enabled` 與 `CheckoutExperiment__RunId`，包括原本是否不存在或是否 Slot-sticky。不要把 Experiment Mode 留在啟用狀態。

若 `09` Timeout 或 Agent 被強制終止，重跑前先檢查 App Setting：

```powershell
az webapp config appsettings list `
  -g '<resource-group>' -n '<webapp-name>' `
  --query "[?name=='Diagnostics__EnableSimulation']"
```

手動恢復先前記錄的值，並在重跑前檢查 Boards；Remote Work 可能已完成，Bug 也可能已存在。

# 清理與 Reset

## 起始狀態

保存最終狀態卡、停止 Live Traffic，並確認這場課程確切對應的 Azure DevOps Project/Scenario，以及確切 Sandbox Agent Container。

## 精確動作與 CLI 指令

### 預覽並只回收確切 Seed 工作項目

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -CleanWorkItems -WhatIf
```

檢閱後執行 Scoped Recycle：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -CleanWorkItems
```

WIQL 會限定 Project 與 `az400-demo`/`az400-seed:<Scenario>:` Tag，再回收那些確切項目。`-DeleteProject` 與 `-CleanWorkItems` 互斥。

### 停止確切的 WSLC Sandbox Agent

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -StopSandboxAgent WSLC -ContainerId '<captured-container-id>'
```

或直接停止：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\agent\Stop-SelfHostedAgent.ps1 `
  -Carrier WSLC -ContainerId '<captured-container-id>'
```

Docker 改用 `-Carrier Docker`。ACI 的直接停止指令必須提供 `-ResourceGroup` 與 `-ContainerGroupName`。Windows Sandbox 的 `-ContainerId` 是 Start Script 回傳的確切 Host Process ID。

停止 Agent Container/Process 會觸發乾淨的 Unregister Logic。不得使用廣泛的 Name-based Process Termination。

### 預覽後刪除 Managed Project

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -DeleteProject -WhatIf
```

取得獨立破壞性操作核准後，才執行不含 `-WhatIf` 的相同指令：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project <project> -Scenario <NorthwindOrderOps-or-ContosoEShop> `
  -DeleteProject
```

`-DeleteProject` 要求 Project Description 含指定 Scenario 的 `[AZ400-DEMO-MANAGED]` Marker。`-AllowExistingProject` 永遠不能繞過刪除保護。`-WhatIf` 是強制 Preview；正常執行仍使用 `SupportsShouldProcess`/`ConfirmImpact=High`。

`-Scenario Both` 時，分兩次 Reset：`<Project>-OrderOps` 使用 `NorthwindOrderOps`，`<Project>-eShop` 使用 `ContosoEShop`。

## 預期證據

- Scoped Cleanup 只回收符合 Tag 的 Scenario 工作項目，或 Project Deletion 只移除經 `-WhatIf` 檢閱的 Managed Project。
- 擷取的 Sandbox Agent 已 Offline/Unregistered，沒有停止其他同 Pool Agent。
- Repo 中沒有課程 PAT、真實 Org 名稱、Tenant ID 或內部 Package Index。

## 轉場或 Rollback 提示

若刪除仍 Pending 或 Scope 不確定，立即停止。保留 Project 並只使用 `-WhatIf`，直到 Organization、Project、Scenario Marker 與 Resource ID 均被獨立確認。Azure Resource 需要另行取得 Terraform/Bicep Cleanup 授權；Reset 不擁有這些資源。
