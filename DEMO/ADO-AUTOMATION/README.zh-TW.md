# 確定性 Demo 資料集

[English](README.md)

PowerShell 7 產生器會在本機建立虛構資料，不需要網路或雲端操作。請從來源
repository 根目錄執行：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -ValidateOnly
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\DatasetGenerator.Tests.ps1 -PassThru"
```

`-Scenario` 可選 `NorthwindOrderOps`、`ContosoEShop` 或預設的 `Both`。
`-Seed` 預設為 `4002026`；相同情境與 seed 無論分開或一起產生，輸出位元組
皆相同。與使用 seed 的 `System.Random` 一樣，不同的有號 seed（例如 `1` 與
`-1`）可能產生相同序列。產生時會覆寫所選情境的檔案；`-ValidateOnly` 只讀取
檔案，數量、關聯或金額有誤時會失敗。每筆訂單的 `lineItems` 必須是非空的
JSON 陣列。必要金額必須是非 null、可由
`.NET decimal` 精確表示的 JSON 數字；可選的明細折扣可以是 null。整數欄位
必須是符合各欄位 32 位元範圍的 JSON 整數字面值；非 Story 項目的
`storyPoints` 可以是 null。Northwind 也會檢查參照的發票與型錄圖片。

| 輸出 | 數量 |
| --- | ---: |
| `DEMO\APP\sample-data\seed-catalog.json` | 120 項零件 |
| `DEMO\APP\sample-data\seed-orders.json` | 240 筆訂單 |
| `DEMO\ADO-AUTOMATION\data\ado-backlog-northwind.json` | 300 筆工作項目 |
| `DEMO\ESHOP\sample-data\catalog.json` | 120 項商品 |
| `DEMO\ESHOP\sample-data\orders.json` | 250 筆訂單 |
| `DEMO\ESHOP\sample-data\reviews.json` | 300 筆評論 |
| `DEMO\ADO-AUTOMATION\data\ado-backlog-eshop.json` | 300 筆工作項目 |

`data\canonical-northwind-*.json` 是未修改的原始 12 筆型錄及 15 筆訂單
快照；產生器將其保留為前綴，包含 persona 客戶與發票連結。
新產生的 Northwind 訂單使用 `ORD-NW-SEED-0001` 到 `ORD-NW-SEED-0225`，與
應用程式依年份及序號產生的訂單 ID 不重疊。每份 backlog 有 5 個 Epic、
15 個 Feature、60 個核心 Story、160 個核心 Task、45 個 Bug，以及 15 個跨領域
Story 或 Task。eShop 的替代圖片將由後續 Web 應用程式提供，本資料集工作
不包含該圖片。

## 課堂 Project 與 Boards 設定

PowerShell 7 指令碼需要 Azure CLI、Azure DevOps 擴充、已驗證的帳戶，以及對
明確指定專案的建立或修改權限；指令碼不接受或儲存 PAT。以下預覽不會呼叫
Azure CLI，也不會寫入輸出檔：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/example -Project EXAMPLE -Scenario Both -DryRun
```

確認組織及專案後，若要建立**新的** Agile 專案，移除 `-DryRun` 並加上
`-CreateProject`。不加 `-CreateProject` 重跑時，只有帶有相符情境與 run
標記的專案會自動獲准；只有明確授權變更其他既有專案時才使用
`-AllowExistingProject`。`Both` 使用兩個獨立專案 `<Project>-OrderOps` 與
`<Project>-eShop`，避免 Sprint 5 backlog 混在一起。初始化只驗證已提交資料，
不會覆寫資料集。`-CreateProject` 會套用至兩個專案；若第一個成功而第二個
失敗，重跑前請先檢查兩個專案。

設定會建立團隊、區域、六個 14 天 Sprint、團隊對應與共用查詢。Sprint 5 從
建置當天開始，進行中的 Task 會設定八小時剩餘工時。工作項目依父項優先順序
序列建立（`-ThrottleLimit` 為上限，預設 6）。輸出 `work-item-map.json` 記錄
組織、專案、專案 ID、情境、run ID 與種子工作項目 ID 對應；`Both` 會分別寫入
`<OutputDir>\<Project>-OrderOps` 與 `<OutputDir>\<Project>-eShop`。
Git push 與 pipeline 目前尚未實作；`-SkipGitPush` 和
`-SkipPipelines` 可略過提示。
直接執行 `02-Seed-WorkItems.ps1` 也會將單一情境的對應表寫入 `-OutputDir`；
不同專案或單獨情境請使用不同輸出目錄，以免覆寫先前的對應表。
Windows MSI CLI 的包裝器會使用其內附的 Python 進入點，確保參數不變；其他
`.cmd` shim 遇到 shell 特殊字元時會安全停止、不做字串插值。若需要這些字元，
請使用 MSI CLI 或可執行檔進入點。
包裝器只有在指定專案的查詢確認 PR ID 屬於該專案後，才允許
`repos pr policy queue` 不帶 `--project`；不會重試 queue 操作，也不允許任意
未指定專案的指令。

若專案建立後中斷，請不加 `-CreateProject` 重跑。既有項目會依完全相符的
seed 標籤確認後重用；若建立回應不明且查無項目，指令碼會停止而不盲目重送。
請先檢查專案，待該項目可見後再重跑；不要為了重複 Demo 而刪除或挪用專案。

執行離線自動化測試：

```powershell
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\AzDoAutomation.Core.Tests.ps1 -PassThru"
```
