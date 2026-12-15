# Northwind OrderOps 範例資料

[English](README.md)

這些資料僅供課堂示範。Northwind Trading、客戶、聯絡人、街道地址、訂單與
發票皆為虛構。檢驗圖片只是示意圖，不是檢驗紀錄。請勿聯絡範例中的地址，
或將資料用於付款、採購或合規作業。

| 檔案 | 資料結構 |
| --- | --- |
| `seed-catalog.json` | 120 項零件，包含固定的 `id`、`sku`、`name`、`category`、`description`、`unitPrice`、整數 `stockOnHand`、`reorderPoint`、`leadTimeDays`，以及 `imageFile`。庫存為當下快照，不是根據歷史訂單計算。 |
| `seed-orders.json` | 240 筆訂單，包含 `id`、ISO `orderDate`（`YYYY-MM-DD`）、`customerName`、`status`、`contact`（`name`、`email`、`phone`）、`shippingAddress`（`line1`、`city`、`state`、`postalCode`、`country`）、`lineItems`、`subtotal`、`discount`、`tax`、`total` 及可為 `null` 的 `attachmentFile`。每個明細包含型錄的 `sku`、整數 `quantity`、`unitPrice` 與 `lineTotal`。 |
| `backlog-seed.json` | 2 個 Epic、4 個 Feature、10 個 Story。每筆包含 `type`、`id`、`title`、`description`、`parentId`、`labels`、`storyPoints`、`priority`、`acceptanceCriteria` 與相對於存放庫根目錄的 `linkedDemoPath`。Epic 無上層，Feature 隸屬 Epic，Story 隸屬 Feature。僅 Story 有點數。 |

金額以十進位美元表示。`lineTotal = quantity × unitPrice`，小計為各明細合計。
`discount` 為大於或等於零的折扣金額。教學用稅率為折扣後小計的 8.25%，
四捨五入至分，半分時進位。`total = subtotal − discount + tax`。取消訂單
保留原報價，不列為應收帳款。

`.png` 與非 `null` 的 `attachmentFile` 依檔名從 `attachments\` 取得。
每張發票合併同一客戶的兩筆已交貨訂單，並加總各訂單四捨五入後的金額。
`catalog-placeholder.svg` 是由應用程式提供的替代圖，不是附件。

重設課堂環境時，將這些版本化的資料載入全新的示範資料存放區，並保留同層的
`attachments\`。請勿匯入正式環境。

型錄前 12 筆及訂單前 15 筆保留原始標準資料。在來源 repository 根目錄可使用
PowerShell 7 於本機重新產生或驗證 Northwind 資料：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -Scenario NorthwindOrderOps
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -Scenario NorthwindOrderOps -ValidateOnly
```

預設 seed 為 `4002026`；產生時會覆寫所選情境的資料，`-ValidateOnly` 則只讀取
資料並檢查發票與圖片參照。
產生器與標準資料快照保留在來源 repository；匯出的班級 repository 包含產生後的資料。
