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

## Infrastructure variants

- `infra\bicep\`：Azure-first 的 M05 對照。
- `infra\k8s\`：Container / AKS 的 M02–M04 對照。
- `workflows-github\` 與 `azure-pipelines\`：匯出至班級 repo 後，在兩平台示範相同的 build、
  release、security、IaC、package、monitoring 路徑。
