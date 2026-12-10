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
檔案，數量、關聯或金額有誤時會失敗；Northwind 也會檢查參照的發票與型錄圖片。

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
快照；產生器將其保留為前綴，包含 persona 客戶與發票連結。每份 backlog 有
5 個 Epic、15 個 Feature、60 個核心 Story、160 個核心 Task、45 個 Bug，以及
15 個跨領域 Story 或 Task。eShop 的替代圖片將由後續 Web 應用程式提供，
本資料集工作不包含該圖片。
