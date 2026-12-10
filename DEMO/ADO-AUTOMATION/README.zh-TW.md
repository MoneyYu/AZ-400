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
