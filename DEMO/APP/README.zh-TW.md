# Northwind OrderOps

> 本文為英文主版的繁體中文翻譯。[English](README.md)

Northwind OrderOps 是 AZ-400 課程目前使用的自包含 Demo 應用程式。它以一個虛構 B2B 工業零件
企業為例，讓工作追蹤、Git、CI/CD、Release Strategy、IaC、安全檢查、套件管理與 Continuous
Feedback 都能在同一商業情境中串起來。

## Demo 內容

- .NET 10 MVC 與 REST API；
- 可獨立打包的 `Northwind.Pricing` NuGet project；
- 120 筆商品、240 筆範例訂單，包含原有的 12 筆商品與 15 筆訂單；
- 3 份虛構 PDF 發票與 3 張檢驗 PNG；
- 可快速上課使用的本機檔案模式；
- Azure Table/Blob、App Configuration、Key Vault、Application Insights 整合；
- 真實的 `BulkDiscountCalculator`、`ExpressCheckoutUI`、`DarkLaunchRecommendations`；
- 免登入 Demo Persona（`alice`、`bob`、`beta`）供 Targeting 示範；
- Production、Staging、Canary App Service workflows；
- 對應的 GitHub Actions 與 Azure Pipelines 範例。

## 快速開始

先進入 Demo 根目錄。若在 `MoneyYu/AZ-400`，執行：

```powershell
Set-Location .\DEMO\APP
```

若使用已匯出的班級 repository，直接停留在其根目錄即可。接著執行：

```powershell
dotnet restore .\Northwind.OrderOps.sln
dotnet build .\Northwind.OrderOps.sln -c Release --no-restore
dotnet test .\Northwind.OrderOps.sln -c Release --no-build
dotnet run --project .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj
```

預設為 Local 模式。Seed 資料來自 `sample-data\`；本次課堂新增的訂單與上傳檔案寫入
`DEMO\APP\App_Data\`。

開啟 `dotnet run` 顯示的 URL，確認：

- `/` Dashboard；
- `/Catalog` 120 筆商品；
- `/Orders` 範例及新訂單；
- `/Attachments` 發票／檢驗附件；
- `/Flags` 即時旗標狀態；
- `/KeyVault` Demo secret metadata；
- `/health/live`、`/health/ready`；
- `/api/info` 的 version、commit SHA、slot、storage mode、pricing source、persona、flags。

## 示範 Feature Flags

本機模式會在 `featureflags.local.json` 變更時即時重新載入。

```json
{
  "feature_management": {
    "feature_flags": [
      { "id": "BulkDiscountCalculator", "enabled": false }
    ]
  }
}
```

把 `BulkDiscountCalculator` 改成 `true`，重整訂單表單，選同一 SKU 至少 10 件，即可看到折扣
變化。使用 UI 內的 Demo Persona 切換器展示 `ExpressCheckoutUI` 的 50% Targeting：

| Persona | 預期 Express UI |
| --- | --- |
| `alice` | 開啟 |
| `bob` | 關閉 |
| `beta` | 開啟（Beta 群組） |

`DarkLaunchRecommendations` 只記錄推薦工作與 metrics，不改變可見畫面。

## 分頁與結帳實驗

商品目錄與訂單頁分別預設每頁顯示 24、25 筆。`page`、`pageSize` 查詢參數會保留目前的
篩選條件；單頁上限分別為 96、100。`/api/catalog` 和 `/api/orders` 未指定 `page` 時仍不分頁；
`/api/orders?take=2` 仍回傳兩筆，且 `X-Total-Count: 2`。指定 `page` 後會忽略 `take`，
並以 `X-Page`、`X-Page-Size`、`X-Total-Pages`、`X-Total-Count` 回報篩選後結果；空結果為
第 1 頁，共 1 頁。

結帳實驗**預設關閉**；一般結帳維持原有 `ExpressCheckoutUI` 旗標行為。若要在本機啟用，
請先設定環境變數再啟動應用程式：

```powershell
$env:CheckoutExperiment__Enabled = 'true'
$env:CheckoutExperiment__RunId = 'q4-demo-01'
dotnet run --project .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj
```

應用程式以受保護的隨機第一方 session token 與 run ID，將每個瀏覽器工作階段分配至 Classic 或
Express，與選取的 Demo Persona 無關。在 `/Flags` 或 `/api/experiments/summary` 可比較不重複
工作階段的曝光、轉換、轉換率（API 為 0–1 小數）、平均訂單金額及可取得的耗時。每個工作階段
在同一 run 只計入第一筆成功訂單；未先開啟結帳頁的直接訂單不歸因於實驗。

講師可用 `/orders/new?variant=A` 預覽 Classic、用 `?variant=B` 預覽 Express。預覽從填寫、
審核到送出都不計入實驗 measurements，但送出表單**仍會建立真實的 Demo 訂單**，也會記錄一般
訂單與流量 metrics。切換 Persona、Start over，以及送出後訂單明細的結帳／Reorder 連結都會
保留預覽；前往不含 `variant` 的結帳網址即可退出。實驗啟用時，Reorder 會將來源訂單數量帶入
兩種結帳版本；單獨查看訂單明細不會計入實驗曝光。
摘要僅存於**各應用程式執行個體的記憶體**，重啟即重設，不會跨執行個體或 slot 共用；若轉換
被導向另一執行個體，可能無法歸因。`startedAtUtc` 是該執行個體首次看到此 run（包含開啟摘要）
的時間。實驗 metrics 包含假名化的 `session_id`，會產生高基數
telemetry；只適合課堂示範，不應當作正式身分或報表儲存。Slot 與 A/B 比較查詢見
`observability\kql-queries.kql`。Canary 查詢依 `itemCount` 加權採樣要求；A/B 查詢只納入
時間範圍內有曝光的工作階段，並歸屬至該期間首次曝光的部署版本。

若要恢復僅由旗標控制，請停止應用程式、移除該 shell 的兩個環境變數，然後重新啟動：

```powershell
Remove-Item Env:\CheckoutExperiment__Enabled, Env:\CheckoutExperiment__RunId
```

## 示範套件消費

預設使用 Project Reference：

```powershell
dotnet build .\Northwind.OrderOps.sln -c Release
```

若要示範 GitHub Packages 或 Azure Artifacts，先由相對應 workflow 發布 `Northwind.Pricing`，再於
每個命令傳相同的 MSBuild 屬性：

```powershell
dotnet restore .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj `
  -p:UseNuGetPricingPackage=true `
  -p:PricingPackageVersion=1.1.0

dotnet build .\src\Northwind.OrderOps.Web\Northwind.OrderOps.Web.csproj `
  -c Release --no-restore `
  -p:UseNuGetPricingPackage=true `
  -p:PricingPackageVersion=1.1.0
```

Feed URL 與驗證由 `Build-DeployPackage.ps1`、GitHub Actions 或 `NuGetAuthenticate@1`
產生的班級專用設定提供。

## 建立部署 ZIP

```powershell
.\scripts\Build-DeployPackage.ps1 `
  -Version 1.0.0 `
  -CommitSha baseline-sha

.\scripts\Build-DeployPackage.ps1 `
  -Version 1.1.0 `
  -CommitSha candidate-sha
```

輸出位於 `dist\`；publish 內容直接在 ZIP 根目錄，Linux App Service 可用 Run From Package 部署。

## Azure Pipelines 課堂操作

以下路徑以匯出的班級 repository 根目錄為準。將 `azure-pipelines\` 下的 YAML 註冊成 Azure
Pipelines；`01-ci-build-test.yml` 的 Pipeline 名稱必須是 **`01-ci-build-test`**。授權 CD
Pipeline 使用 `ciBuild` 資源，並在資源選擇器選擇成功的 `01` run。其 `drop` 包含單一 ZIP
及記錄 version、完整 source SHA、ZIP SHA-256 的 manifest。`03`、`03b`、`04` 驗證選定成品，
每次下載前只清除該 drop，不會重新建置。

所有 Linux Pipeline 預設使用 `AZ400-SelfHosted-Sandbox`，並要求 `Agent.OS=Linux`。
明確設定 `agentPool: Hosted` 才會使用 `ubuntu-latest`，且需要 hosted parallelism。
`01b` 也可選擇具有 `OS_CARRIER=WindowsSandbox` 的 Windows agent。它只顯示允許清單中的
已註冊 capabilities；工作身分需要 agent pool 的 View 權限才能讀取。若查詢遭拒，會說明限制並
顯示排程器已符合的 demands。請在選定 agent 準備 .NET 10、PowerShell 7、Azure CLI 及必要
網路與 RBAC 權限。

| Pipeline | 課堂操作 |
| --- | --- |
| `01-ci-build-test` | 建置及測試一次，發布帶版本的 ZIP 與 manifest。 |
| `01b-ci-selfhosted-agent-demo` | 檢視 Linux 或 WindowsSandbox 的路由並執行測試。 |
| `02-ci-container-acr` | 建置、掃描並記錄不可變 image tag 與 digest。 |
| `03-cd-multistage-slots` | 部署 staging、核准 production、swap 或手動復原。 |
| `03b-cd-blue-green-swap` | 在 swap 或 swap-back 期間持續探測 production。 |
| `04-cd-canary-progressive` | 部署 canary、依序導流 10% 與 50%，或清除導流。 |
| `04b-cd-feature-flags-ring` | 快照、修改、推進與還原 feature flags。 |
| `04c-cd-ab-testing-experiment` | 產生穩定的實驗工作階段並檢視摘要。 |
| `05-cd-aks-deploy` | 部署 image digest，或還原已記錄的 rollout revision。 |
| `06-iac-terraform-bicep` | 驗證；可選 plan 與 Bicep what-if，絕不 apply。 |
| `07-sec-devsecops` | 使用原生 Trivy 掃描相依套件及檔案。 |
| `08-pkg-publish-artifacts` | 發布、選擇性升級並還原 pricing 套件。 |
| `09-ci-test-bug-feedback` | 驗證真實失敗遙測、建立 Bug 並還原診斷設定。 |

`01` 與 `02` 的 `version=auto` 會產生 `1.1.<該 Pipeline 的 BuildId>`。若 image 要對應
先前選定的 `01` ZIP，請將 manifest 的 version 明確傳給 `02`；兩次 run 的 BuildId 不同。
明確版本使用正規化 `major.minor.patch[-prerelease]`；數字識別碼不可有前導零，亦拒絕
`+buildmetadata`，因為應用程式的 informational-version metadata 保留給 source SHA。
數字組件須容納於有號 32-bit 整數；若組件大於 65534，numeric assembly/file version 為
`0.0.0.0`，但 informational version 與 SHA 仍維持指定值。

`02` 的 `docker` 模式若使用 self-hosted agent，需要已註冊的 `DOCKER_DAEMON=true`
capability；`acrBuild` 使用 ACR Tasks，不需要本機 daemon 或 `az acr login`。依模式授予
service connection ACR Tasks、push/pull 與 repository metadata 更新權限。原生 Trivy 必須能
驗證及取得弱點資料庫；離線課堂應預先準備可用 binary 與資料庫／mirror，否則掃描會失敗而非
略過。掃描成功後會鎖定並驗證 SHA tag 與 digest，禁止寫入／刪除。`acrBuild` 掃描失敗時，
ACR 可能留下未驗證、未鎖定的 image；清除或重試前請先檢查。若其他人同時移動 tag，也可能留下
需要人工檢查的鎖定參照。`07` 的原生檔案掃描同樣需要可用的 Trivy binary 與弱點資料庫。

`03` 的 `production` Environment 核准與 branch-control checks 必須在 Azure DevOps UI
設定，YAML 不會建立。`slot-rollback`、`blue-green`、`canary-rollback` 應不設保護，或以
可立即復原的方式設定。執行 `03b` 前先將選定 candidate 放上 staging，並記錄完整 baseline、
candidate SHA 與 baseline version。`03b` 和 `04` 都需設定 `expectedBaselineSha`、
`expectedBaselineVersion`、`expectedCandidateSha`，並選擇 candidate 對應的成功 CI run；
swap-back 時也須選同一個 candidate run。每個 swap 與導流工作都從 manifest 取得預期的 candidate
version；探測在 Environment checks 之後於同一個 swap job 啟動，並與 canary histogram 一樣
拒絕不相符的 version/SHA 配對。`04` 部署 ZIP 前會驗證 baseline version，並比對 production
app 與指定的 version、SHA 配對；缺少、佔位或不相符的 baseline 會阻止部署。
`04` 失敗時自動清除導流，`action: rollback` 則手動清除；兩種路徑都會抽樣驗證只有
production 回應。`05` 在部署 digest 前須記錄現有 AKS deployment
revision 與 baseline SHA；復原時使用該 revision，並在 `aksBaseUrl` 驗證 baseline。兩種動作
皆需要 agent 上的 `kubectl`，部署還需要 `kustomize`。
`06` 預設 `validate` 不會編譯需要 service connection 的 Plan stage；僅明確選擇 `plan` 才會
編譯，且 PR run 仍不會執行。

### 旗標與實驗復原

執行 `04b` 前，請授予 service connection App Configuration 資料讀寫權限。先執行
`snapshot` 並記錄 run ID；`feature-flags` artifact 屬營運設定，應妥善保護。快照只包含
null-label 的 `BulkDiscountCalculator`、`ExpressCheckoutUI`、`DarkLaunchRecommendations`。
`toggle-banner` 修改 `BulkDiscountCalculator`，`promote-ring` 設定 `ExpressCheckoutUI`
的 Beta/50/100 targeting ring，`dark-launch` 修改 `DarkLaunchRecommendations`。執行
`restore` 時，將 `snapshotRunId` 設為快照 run，並使用預設 `snapshotPath`；Pipeline 會將
artifact 下載至該路徑。若使用自訂路徑，須自行確保檔案位於 agent 的指定位置。請保留獨占課堂
時段：並行修改不會合併，部分還原失敗時須依快照人工復原。

`04c` 執行前，先記錄 production 原有 app settings，再手動設定
`CheckoutExperiment__Enabled=true` 與 `CheckoutExperiment__RunId` 為所選
`experimentRunId`；確認 `/api/experiments/summary` 已啟用。Pipeline 建立 200–1000 個
不同的 cookie 工作階段，並各驗證兩次指派。分流機率為 50/50，實際樣本不保證恰好各半。
它會檢查 SHA、version 與 persona `alice` 的**已評估**旗標，不能證明所有旗標定義都未變。
摘要依執行個體分開，且可能包含先前工作階段。資料擷取完成後，執行已發布的 `experiment-kql`
artifact 或 `observability\kql-queries.kql` 中的 query 8；Pipeline 不會即時查詢 KQL。
最後手動還原兩個 app settings 的原始值，包括原先不存在或設定為 slot-sticky 的狀態。

### 失敗轉 Bug 的前置條件

執行 `09` 前，請管理員在每個可用 Linux agent 設定
`AZURE_EXTENSION_DIR=/opt/az400/azure-cli-extensions`，將已核准的 Azure CLI `azure-devops`、
`log-analytics` extensions 預先安裝至該固定路徑。請使用本機檔案系統：agent 必須能讀取目錄，但
不可寫入任何上層目錄、該目錄或其內容，包括透過 ACL 或權限提升寫入；路徑組件與內容均不可
由 agent 擁有，即使目前為唯讀亦然，因為擁有者可以變更權限；也不可為符號連結，執行期間
不可並行變更。Agent 需要 `/usr/bin/test`、`/usr/bin/id` 與 GNU `/usr/bin/find`；pipeline
會在 `AzureCLI@2` 啟動前檢查直接寫入權限、擁有權與連結，但無法偵測權限提升或並行變更。
extension 目錄下保留的 `.disabled-dev-sources` 路徑不可存在。網路檔案系統的權限檢查
可能無法反映伺服器端存取，因此不支援。課前以 agent 帳號驗證：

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

`AzureCLI@2` 使用隔離的 `AZURE_CONFIG_DIR`；此 task 明確指定上述目錄供 user 與 system
extensions 使用，並停用 development sources 與動態安裝，因此只安裝在 agent 預設
`~/.azure/cliextensions` 並不足夠。若使用 hosted agent，每次 job 均須符合此信任邊界，包括
防止權限提升；否則請使用已準備好的 self-hosted agent。
請參考 [Azure CLI extension 文件](https://learn.microsoft.com/en-us/cli/azure/azure-cli-extensions-overview)。
授予 service connection 存取指定 web app 與 workspace 的權限，
並授予專案 Build Service 在指定 Area Path 與 `Sprint 5` Iteration Path 建立 Bug 的權限。
Production URL 必須屬於該 app，workspace 與 Application Insights resource ID 必須對應其
真實遙測。在獨占時段中，helper 會記錄原診斷值與 sticky 狀態、啟用診斷、送出 1–10 次真實
HTTP 500，並等待相同 W3C trace 的證據後才建立 Bug。擷取延遲或 sampling 可能導致明確逾時；
沒有預期證據就不會建立 Bug。Helper 預設有 10 分鐘 workflow deadline 與獨立的 3 分鐘 cleanup
預算（上限分別為 15 與 5 分鐘），涵蓋於 35 分鐘的 job timeout 中。每次 Azure CLI 呼叫皆有
上限；HTTP deadline 涵蓋 DNS、連線、標頭及完整回應本文。最後會還原並驗證原設定。
若 agent 被強制終止或遠端變更逾時，請檢查 app setting 與
slot-sticky 狀態並依記錄人工還原：已送出的遠端操作可能在 client 逾時後才完成。若 Bug 建立動作
回報錯誤，重試前先檢查 Boards，避免重複 Bug。

`08` 使用 project-scoped feed 驗證，並授予 job token 套件升級權限。Pipeline 推送至
`@Local`、可選擇升級至 `@Release`，再由選定 view 執行隔離還原及 package-mode build；
它**不會**部署應用程式。Promotion 無法撤回，既有套件版本也不會靜默取代；請使用新版本。

## 匯出乾淨班級 Repository

```powershell
.\scripts\Export-ClassDemoRepo.ps1 `
  -Destination C:\Temp\AZ400-ClassDemo
```

匯出程序會：

- 將 `workflows-github\` 對應到 `.github\workflows\`；
- 將 `github-meta\` 對應到 `.github\`；
- 將其他 `DEMO\APP\` 內容搬到班級 repo 根目錄；
- 包含現行 `TERRAFORM\` stack；
- 排除 `legacy\`、`bin\`、`obj\`、`dist\`、`App_Data\`、Terraform state 與 `*.tfvars`。

匯出後依各 Pipeline 說明設定班級 repo variables 與 service connections，不要把講師實際的
subscription、tenant、registry 或 feed ID 寫回公開參考 repository。

## Azure 備援環境

在班級匯出 repo 使用根目錄 `TERRAFORM\`；在 `MoneyYu/AZ-400` 的 `DEMO\APP` 目錄則使用
`..\..\TERRAFORM\`。

```powershell
$terraformRoot = if (Test-Path .\TERRAFORM) { '.\TERRAFORM' } else { '..\..\TERRAFORM' }
az login
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()
terraform -chdir=$terraformRoot init -backend=false
terraform -chdir=$terraformRoot validate
terraform -chdir=$terraformRoot plan -var group_postfix=1208
```

Apply、destroy 與所有資料產生都會改變雲端狀態，僅能針對明確選定的班級
subscription/resource group 執行。

M01–M08 完整現場操作步驟在匯出 repo 位於 `docs\demo-environment.zh-TW.md`；在
`MoneyYu/AZ-400` 則請見
[`docs\demo-environment.zh-TW.md`](..\..\docs\demo-environment.zh-TW.md)。

## 主要課堂腳本

| Script | 用途 |
| --- | --- |
| `scripts\Seed-GitHubBacklog.ps1` | 由 `sample-data\backlog-seed.json` 建立 Issues 與 GitHub Projects V2 |
| `scripts\Seed-AzDoBacklog.ps1` | 建立 Azure Boards Epic → Feature → Story → Task |
| `scripts\Generate-DemoData.ps1` | 送出真實請求／訂單／附件，可選擇模擬故障 |
| `scripts\Invoke-DemoTraffic.ps1` | 持續顯示 slot/version/SHA 與零停機錯誤率 |
| `scripts\Build-DeployPackage.ps1` | Restore、test、publish 並建立 App Service ZIP |
| `scripts\Deploy-WebAppSlot.ps1` | 部署並語意化驗證 Production 或指定 slot |
| `scripts\Manage-DemoFeatureFlags.ps1` | 快照、修改及還原三個支援的旗標 |
| `scripts\Generate-AbExperimentTraffic.ps1` | 測試不同且穩定的 A/B 購物工作階段 |
| `scripts\Invoke-DemoBugFeedback.ps1` | 將受控失敗關聯至真實證據與 Boards Bug |

## Infrastructure variants

- `infra\bicep\`：Azure-first 的 M05 對照。
- `infra\k8s\`：Container / AKS 的 M02–M04 對照。
- `workflows-github\` 與 `azure-pipelines\`：匯出至班級 repo 後，在兩平台示範相同的 build、
  release、security、IaC、package、monitoring 路徑。
