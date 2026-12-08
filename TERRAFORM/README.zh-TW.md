# Northwind OrderOps Terraform 備援環境

> 本文為英文主版的繁體中文翻譯。[English](README.md)

`TERRAFORM\` 會建立目前 Northwind OrderOps Demo 使用的講師備援環境，檔案結構沿用
`MoneyYu/AZ-104/TERRAFORM`：`MAIN.tf` 管理 provider、variables、locals、共用 tags 與 Resource
Group；`MOD.tf` 放實際資源與 data-plane hooks；`OUTPUT.tf` 輸出課堂會用到的端點。

## 會建立的資源

- Resource Group `AZ400-<group_postfix>`，套用 `SecurityControl = "Ignore"`；
- Storage Account、私人 `attachments` container、`products` / `orders` tables；
- Standard Azure App Configuration；
- Key Vault；
- Standard Azure Container Registry；
- Linux App Service Plan、production、staging 與 canary slots；
- Log Analytics、workspace-based Application Insights、diagnostic settings、action group 與 5xx
  alert；
- `enable_aks = true` 時建立選用單節點 AKS。

所有可標記資源都使用 `MAIN.tf` 的 `local.default_tags`：

```hcl
default_tags = {
  environment     = local.group_name
  SecurityControl = "Ignore"
}
```

此為課程 LAB / DEMO，刻意支援 Key-based access 以降低講師設定成本；在有助於教學時仍可使用
Managed Identity。

## 前置需求

- Terraform `>= 1.5.0`；
- Azure CLI，並已完成 `az login`；
- PowerShell 7；
- 用於建置兩個 Demo 版本的 .NET 10 SDK；
- 有權在指定 subscription/resource-group 邊界建立資源。

`group_postfix` 必須是 1–10 個小寫英數字，例如 `1208`、`1208a`、`coursea`。

## 驗證

由 repository 根目錄執行：

```powershell
terraform -chdir=TERRAFORM fmt -check
terraform -chdir=TERRAFORM init -backend=false
terraform -chdir=TERRAFORM validate
```

不要遞迴格式化 `legacy\`；其中保存的是故意保留的歷史範例。

## 預覽與部署

```powershell
az account show --query '{name:name, id:id, state:state}' -o table
$env:ARM_SUBSCRIPTION_ID = (az account show --query id -o tsv).Trim()

terraform -chdir=TERRAFORM plan `
  -var group_postfix=1208

terraform -chdir=TERRAFORM apply `
  -var group_postfix=1208
```

預設 `enable_data_plane = true` 時，Terraform 會依序執行三支 PowerShell hook：

1. `scripts\01-seed-data-plane.ps1`
   - 上傳發票與檢驗圖片；
   - 寫入 12 筆商品與 15 筆訂單；
   - 寫入 App Configuration 設定與 Feature Flags；
   - 建立 Key Vault demo secret。
2. `scripts\02-deploy-demo-app.ps1`
   - 建立 production 使用的 `v1.0.0` 基準版；
   - 建立 staging/canary 使用的 `v1.1.0` 候選版；
   - 透過 `/api/info` 驗證部署版本與 Git SHA。

   若要完整示範 Blue-Green/Canary 的兩個真實 revision，請在 apply 前設定：

   ```powershell
   $env:AZ400_BASELINE_GIT_REF = "az400-demo-v1"
   $env:AZ400_CANDIDATE_GIT_REF = "HEAD"
   ```

   Script 會建立臨時 detached worktrees，各自建置兩個 ref，確認 commit SHA 不同，最後只清理
   這些暫存 worktrees。若未同時設定兩個變數，仍會以目前 revision 建立可用備援，但會明確提示
   這不是兩 revision 教學。
3. `scripts\03-warm-telemetry.ps1`
   - 等待三個 slot 的 `/health/ready`；
   - 呼叫 `DEMO\APP\scripts\Generate-DemoData.ps1`；
   - 在開課前產生 Application Map、KQL 與 dashboard 資料。

資料平面直接讀取 `DEMO\APP\sample-data\`，本目錄不維護第二份重複 JSON。

## Variables

| Variable | 預設值 | 用途 |
| --- | --- | --- |
| `group_postfix` | 必填 | `AZ400-<postfix>` 與全域唯一資源名稱尾碼 |
| `location` | `japaneast` | 課堂 Azure 區域 |
| `app_service_sku` | `S1` | 三個 slots 需要更多容量時可改 `P0v3` / `P1v3` |
| `enable_aks` | `false` | 建立選用 AKS + AcrPull Demo |
| `enable_data_plane` | `true` | apply 時執行 seed、deploy、warm-up |
| `alert_email` | `""` | 選用信箱；空字串代表不寄信 |

啟用 AKS 範例：

```powershell
terraform -chdir=TERRAFORM apply `
  -var group_postfix=1208 `
  -var enable_aks=true
```

## 課堂驗證

部署後執行：

```powershell
terraform -chdir=TERRAFORM output
curl.exe -i https://<production-host>/health/ready
curl.exe https://<production-host>/api/info
curl.exe https://<staging-host>/api/info
curl.exe https://<canary-host>/api/info
```

預期畫面：

- 三個 slots 的 `/health/ready` 都回 `200`；
- production `/api/info` 顯示 `v1.0.0`；
- staging/canary `/api/info` 顯示 `v1.1.0`；
- 商品頁有 12 筆商品；
- 訂單頁有 seed 的歷史訂單；
- PDF 發票與 PNG 檢驗圖可正常開啟；
- App Configuration Feature Flags 會在 refresh 後改變 UI；
- Application Insights 已有正常請求資料。

## 只重跑 Data Plane

雲端資源已建立時，可直接重跑：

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

請以 `terraform output` 取得精確資源名稱與 URL，不要只靠自行推算。

## 清理

```powershell
terraform -chdir=TERRAFORM destroy `
  -var group_postfix=1208
```

執行前確認 Resource Group 與 postfix 是本次課程使用的環境。若服務名稱仍處於 soft-delete
狀態，下一場請改用新的 `group_postfix`。
