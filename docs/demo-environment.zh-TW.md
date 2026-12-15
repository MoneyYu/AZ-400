---
tags: AZ-400, 講師, Demo
---

# AZ-400 Demo 環境

> **講師專用。** 本文為英文主版的繁體中文翻譯。
> [English](demo-environment.md)
>
> **雙軌課堂指南：** Track A Northwind OrderOps 與
> [Track B Contoso eShop](../DEMO/ESHOP/) 的完整教學流程請使用
> [端到端 Demo 操作手冊](e2e-demo-walkthrough.md)
> （[Traditional Chinese](e2e-demo-walkthrough.zh-TW.md)）。其中以
> [`DEMO\ADO-AUTOMATION\`](../DEMO/ADO-AUTOMATION/) 自動建立 300 筆 Azure DevOps 工作項目，
> 並提供以 `wslc` 為主的 Self-hosted Sandbox Agent 套件；本文件仍是 Track A 的操作手冊。

## 目的

Northwind OrderOps 是目前 AZ-400 使用的端到端示範應用程式。它以一個連貫的虛構商業情境貫穿
八個 Learning Paths：一家管理工業零件目錄、客戶訂單、發票與檢驗圖片的公司。

此 Demo 將課堂重點放在可直接看見的證據：

- 真實 Backlog，串起工作項目、Pull Request、建置、套件、部署與回饋；
- 兩個可部署版本（基準版 `v1.0.0`、候選版 `v1.1.0`）；
- 真實型態的商品、訂單、發票與檢驗圖片；
- 對應同一流程的 GitHub Actions 與 Azure Pipelines；
- Production、Staging 與 Canary App Service slots；
- 即時 Feature Flags、流量分配、套件晉升、遙測、儀表板與 Alert。

整套 Demo 為自包含設計，可用 `DEMO\APP\scripts\Export-ClassDemoRepo.ps1` 匯出成乾淨的班級
repository。

路徑慣例：本手冊的範例從課程 `AZ-400` repository 根目錄開始。若使用已匯出的班級 repository，
請將 `DEMO\APP\` 改成 `.\`（例如使用 `.\scripts\Generate-DemoData.ps1`），並繼續使用班級
repository 根目錄的 `TERRAFORM\`。

## Demo 架構

若要從 Azure DevOps Boards一路展示到 Repos、PR、CI、套件、CD 與持續回饋，請參考
[雙軌端到端操作手冊](e2e-demo-walkthrough.zh-TW.md)。其中
[`DEMO\ADO-AUTOMATION\`](../DEMO/ADO-AUTOMATION/) 會建立 300 筆課堂 Backlog 與以 `wslc` 為主的
Self-hosted Sandbox Agent 環境，而 [`DEMO\ESHOP\`](../DEMO/ESHOP/) 提供 Track B 的 Contoso eShop
應用程式。

```mermaid
flowchart LR
    P[GitHub Projects / Azure Boards] --> G[Git branch 與 Pull Request]
    G --> CI[GitHub Actions / Azure Pipelines]
    CI --> PKG[GitHub Packages / Azure Artifacts]
    CI --> ZIP[不可變 App ZIP]
    CI --> IMG[Container image]
    ZIP --> STG[Staging slot]
    ZIP --> CAN[Canary slot]
    ZIP --> PRD[Production slot]
    IMG --> AKS[選用 AKS Demo]

    STG --> SWAP[Blue-green swap]
    CAN --> ROUTE[10% / 50% Canary routing]
    PRD --> WEB[Northwind OrderOps UI 與 APIs]
    ROUTE --> WEB
    SWAP --> WEB

    WEB --> TABLE[Azure Table Storage]
    WEB --> BLOB[Azure Blob Storage]
    WEB --> CFG[Azure App Configuration]
    WEB --> KV[Key Vault]
    WEB --> AI[Application Insights / Log Analytics]
    AI --> ALERT[Azure Monitor Alerts 與 KQL]
    ALERT --> P
```

## 為什麼從 `SimpleWeb` 改為 Northwind OrderOps

| Demo 需求 | `SimpleWeb` 限制 | Northwind OrderOps 改善 |
| --- | --- | --- |
| 商業真實度 | 歡迎頁、時間與 hostname | 120 個工業產品、240 筆範例訂單、發票與檢驗圖片 |
| 狀態與擴充性 | 上傳時修改 `appsettings.json` | 應用資料存於 Table Storage／本機 `App_Data\` |
| Feature Flags | Pipeline 只輸出模擬成功訊息 | App Configuration 真實改變折扣與結帳 UI |
| Observability | 設定鍵不一致 | OpenTelemetry、Application Map、Live Metrics、KQL 與 Alert |
| 套件管理 | 沒有共用套件專案 | `Northwind.Pricing` 發布至 GitHub Packages 與 Azure Artifacts |
| Release patterns | 寫死端點且範例分散 | 單一 artifact 流程涵蓋 slots、swap、canary、smoke test、rollback |
| IaC 可靠性 | 舊 provider 與 `timestamp()` 命名漂移 | 比照 AZ-104 參考 `TERRAFORM\` 的 `azurerm ~> 4.0` stack |
| 工作追蹤 | 沒有 seed backlog | GitHub Projects V2 與 Azure Boards seed scripts |
| 零停機驗證 | 長時間腳本打個人網址 | 參數化 traffic script 顯示 slot/version/SHA/error rate |
| Repository 清晰度 | 歷史與現行 Demo 混在一起 | 舊內容保留於根目錄 `legacy\`，現行 Demo 位於 `DEMO\APP\` |

## 真實範例資料

`DEMO\APP\sample-data\` 是本機應用程式與 Terraform data-plane scripts 的唯一資料來源：

- `seed-catalog.json`：120 筆工業零件 SKU（價格、庫存、再訂購點）；
- `seed-orders.json`：240 筆範例訂單（明細、總額、客戶、附件）；
- `backlog-seed.json`：2 個 Epics、4 個 Features、10 個 Stories，含 technical debt 與 good first
  issue；
- `attachments\`：3 份虛構 PDF 發票與 3 張零件檢驗 PNG。

所有姓名、公司、地址、發票編號與訂單內容皆為虛構，僅供課堂使用。
前 12 筆商品及 15 筆訂單保留原始標準資料。離線 PowerShell 7 產生器與唯讀驗證
指令見 `DEMO\APP\sample-data\README.zh-TW.md`。

## 建立備援環境

以 `TERRAFORM\` 作為講師的備援環境。其結構沿用
AZ-104 參考 `TERRAFORM\` 的熟悉模式。

```powershell
az login
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()
terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
terraform -chdir=TERRAFORM plan -var group_postfix=1208
terraform -chdir=TERRAFORM apply -var group_postfix=1208
```

所有可標記資源皆會套用：

```hcl
default_tags = {
  environment     = local.group_name
  SecurityControl = "Ignore"
}
```

環境會建立：

- 一個 Resource Group（`AZ400-<postfix>`）；
- Blob 與 Table Storage；
- Azure App Configuration 與真實 Feature Flags；
- Key Vault；
- Container Registry；
- App Service Plan 與 Production/Staging/Canary slots；
- Log Analytics、Application Insights、Diagnostic Settings、Alerts 與 Action Group；
- 當 `enable_aks = true` 時，建立選用 AKS。

此為課程 LAB / DEMO，可使用 Key-based authentication。若能讓教學流程更直觀，也可選用
Managed Identity。

## 開課前一天整備

1. 使用 `DEMO\APP\scripts\Export-ClassDemoRepo.ps1` 匯出乾淨班級 repository。
2. 以相對應 seed script 建立 GitHub 或 Azure DevOps Backlog。
3. 在平台 UI 建立 Environments 並設定 production approval / gate。
4. 準備一筆已通過的 CI run、一個已發布的 `Northwind.Pricing` 套件，以及一個品質／安全 PR。
5. 建置 `v1.0.0` 基準 ZIP 與 `v1.1.0` 候選 ZIP。
6. 將基準版部署至 production、候選版部署至 staging/canary。
7. 填入 Application Insights：

   ```powershell
   $env:AZ400_RESOURCE_GROUP = "AZ400-<postfix>"
   $env:AZ400_APP_NAME = "<web-app>"
   $env:AZ400_DEMO_APP_PATH = (Resolve-Path .\DEMO\APP).Path
   pwsh -NoProfile -File .\TERRAFORM\scripts\03-warm-telemetry.ps1
   ```

   若使用已匯出的班級 repository，請把 `AZ400_DEMO_APP_PATH` 設成 `(Get-Location).Path`。
8. 開課前確認：
   - 三個 slot 的 `/health/ready` 都回 `200`；
   - `/api/info` 顯示預期版本與 Git SHA；
   - UI 看得到真實商品與訂單；
   - PDF 與 PNG 附件都能正常開啟；
   - Feature Flag 切換後 UI 會改變；
   - Canary 與 Production 回傳不同 version/SHA。

## 逐 Learning Path 現場 Demo

### M01 - Development for Enterprise DevOps

1. 開啟 Q3 Backlog，展示 Epic → Feature → Story。
2. 在班級 repository 根目錄一次性啟用 Demo Hook：
   `git config core.hooksPath DEMO\APP\githooks`；若已匯出班級 repo，改用
   `git config core.hooksPath githooks`。
3. 選取 technical debt 或 good-first-issue，建立 branch。
4. 修改一小段商品折扣說明或 UI 文字。
5. Commit 時示範 `commit-msg` hook 連結工作項目。
6. 建立 PR，展示 branch policy、required reviewer、`CODEOWNERS`。
7. 比較 merge commit、squash merge、rebase 的 history。

**畫面證據：** 工作項目、branch、reviewed PR 與同一變更的 linked build。

### M02 - Implement CI with Azure Pipelines and GitHub Actions

1. Push M01 的變更。
2. 開啟 `01-ci-build-test.yml`，展示 concurrency、cache、build、test、artifact。
3. 開啟 test report 與 code coverage。
4. 執行 container workflow，展示 ACR 中的 commit-SHA tag。
5. 將另一平台 YAML 放在旁邊對照，而不是現場全部重跑。

**畫面證據：** 不可變 ZIP、測試結果、coverage、Git SHA container image。

### M03 - Design and implement a release strategy

1. 啟動 `03-cd-multistage-slots.yml`。
2. 將相同 artifact 部署至 staging。
3. 觀察 Smoke Test 驗證 `/health/ready` 與 `/api/info`。
4. 展示 production `deployment` job 停在 Environment approval 與 pre-deployment gate。
5. 核准後 swap 或部署同一 artifact。

GitHub Actions 展示對應 Environment reviewer；Azure Pipelines 展示真正的 `deployment` job 與
Approvals/Checks。

**畫面證據：** 一份 build artifact 在不重建的情況下走完整個 promotion。

### M04 - Implement a secure continuous deployment

#### Blue-green

課前請將 `AZ400_BASELINE_GIT_REF` 與 `AZ400_CANDIDATE_GIT_REF` 指向兩個真實 commits/tags，
讓 `TERRAFORM\scripts\02-deploy-demo-app.ps1` 建出不同 artifact。Production 的 `/api/info`
應顯示基準 commit，staging/canary 應顯示候選 commit。

1. 對 production hostname 啟動 `Invoke-DemoTraffic.ps1`（不要打 slot hostname），例如：

   ```powershell
   .\DEMO\APP\scripts\Invoke-DemoTraffic.ps1 `
     -BaseUrl https://<production-host> `
     -DurationSeconds 120 `
     -FailUnderPercent 95
   ```
2. 確認 production 是 `v1.0.0`、staging 是 `v1.1.0`。
3. 執行 slot swap。
4. 維持 traffic script 運作，指出 0 個 5xx 與 version/SHA 變化。

#### Canary

1. 還原 blue-green 後的基準／候選版本配置。
2. 將 10% production traffic 導至 canary。
3. 以明確 `-DurationSeconds` 或 `-MaxRequests` 對 production hostname 執行
   `Invoke-DemoTraffic.ps1`，再提高到 50%。
4. 展示 production/canary 命中數，並說明 100% routing 不等於 slot swap。

#### Feature Flags 與 Targeting

1. 在 App Configuration 開啟 `BulkDiscountCalculator`。
2. 等待 5 秒 refresh 後重整訂單頁。
3. 展示同一份已部署程式碼立即套用折扣。
4. 使用 UI 內的 Demo Persona 切換器（`alice` / `bob` / `beta`）展示不同 targeting bucket，
   不需要登入。
5. 說明 `DarkLaunchRecommendations` 只改變遙測 metric，不改變畫面。

#### Key Vault

1. 更新 demo secret。
2. 在 app 看到 version metadata 變化。
3. 比較 App Configuration / `SecretClient` refresh 與 App Service Key Vault Reference 的刷新方式。

**畫面證據：** 即時路由比例、可見 Feature Flag 差異、不同 slot/version 遙測，而且不需重新部署。

### M05 - Manage infrastructure as code

1. 比較 `TERRAFORM\MOD.tf`、`DEMO\APP\infra\bicep\main.bicep`、Bicep 產出的 ARM JSON。
2. 在 Portal 手動修改一個 Tag 或 App Setting。
3. 執行 `terraform plan` 或 `az deployment group what-if`。
4. 展示被抓出的 drift。
5. 簡要比較 Azure Machine Configuration 與舊 DSC。

**畫面證據：** Planner 清楚指出手動修改造成的 drift。

### M06 - Security and compliance

1. 開啟預先準備的示範 PR（已知舊版測試套件或無害的不安全 IaC 範例）。
2. 執行或開啟 `07-sec-*` workflow 結果。
3. 展示 CodeQL、Trivy SCA/IaC、dependency vulnerability、license findings。
4. 套用修復 commit，再次驗證轉綠。

**畫面證據：** PR checks 先出現 finding，修復後通過。

### M07 - Dependency management

1. 修改 `Northwind.Pricing` 批次折扣規則。
2. 發布 `1.1.0-beta.1`、晉升 feed view，再發布 `1.1.0`。
3. 展示 upstream source 與 feed views。
4. 建置並部署套件模式版本。由課程 repository 根目錄執行：

   ```powershell
   $feed = "https://<feed-host>/<feed-path>/index.json"
   # 本機 GitHub Packages：使用具 read:packages 的 classic PAT。
   # 本機 Azure Artifacts：使用具 Packaging (Read) 的 PAT。
   # CI 內由 NuGetAuthenticate@1 / GitHub workflow 注入 job token。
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

5. 開啟 staging `/api/info`，確認 `pricing.source = "NuGet package"` 與
   `pricing.version = "1.1.0"`。如此證明的是實際執行中的 Web app，而非只有 build output。
   `Build-DeployPackage.ps1` 會為遠端 feed 使用獨立 `NUGET_PACKAGES` cache，並把實際 feed 與
   installed package folder 寫入 `pricing-package-evidence.json`，不會沿用全域 cache 中同版套件。

**畫面證據：** package version 與 feed source 能從發佈一路追到執行中 app。

### M08 - Continuous feedback

1. 開啟 Application Map，再開啟 Live Metrics。
2. 清除 M04 的 canary routing，並確認 production hostname 只收到 production revision：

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

3. 只在 production App Service 暫時啟用 diagnostics：

   ```powershell
   az webapp config appsettings set `
     --resource-group <resource-group> `
     --name <web-app> `
     --settings Diagnostics__EnableSimulation=true
   ```

4. 執行：

   ```powershell
   .\DEMO\APP\scripts\Generate-DemoData.ps1 `
     -BaseUrl https://<production-host> `
     -Rounds 3
   ```

5. 先確認正常即時基準，再使用 `-Rounds 4 -SimulateFault`。腳本會先確認 diagnostics 已開啟，
   並送出至少八筆預期 5xx，對應目前五分鐘門檻。
6. 指出 latency / 5xx 飆升與 Azure Monitor Alert，然後立即還原：

   ```powershell
   az webapp config appsettings set `
     --resource-group <resource-group> `
     --name <web-app> `
     --settings Diagnostics__EnableSimulation=false
   ```

7. 執行 `DEMO\APP\observability\kql-queries.kql` 的六個查詢。
8. 以 Blameless Retrospective 建立改善項目回到同一 Backlog。

**畫面證據：** 從即時遙測走到 alert、KQL、retrospective、Backlog 改善項目。

## 清理

```powershell
terraform -chdir=TERRAFORM destroy -var group_postfix=1208
```

執行清理前，必須先確認 Resource Group 與 `group_postfix` 是本次課程使用的環境。
