# Contoso eShop 課堂示範

此 .NET 10 方案包含伺服器呈現的 Web 商店、可獨立執行的 Public API，以及
兩者共用的領域模型、定價、實驗分流與本機 JSON／Azure Table `IEshopStore`。
本專案僅供課堂示範：管理、訂單頁面與 API **沒有驗證機制**，請勿暴露於不受
信任的網路，也不要使用真實客戶資料。

`sample-data` 中不可變的 JSON 檔案是共用種子資料。商品修改、新增的訂單與
評論，以及購物籃均另行儲存，再與種子資料合併。Infrastructure 專案會將
種子資料複製至建置與發佈輸出。種子資料包含 120 筆商品、250 筆訂單及
300 筆評論。

## 本機執行

從存放庫根目錄依「本機驗證」完成還原及建置。在兩個 PowerShell 視窗中設定
相同的資料及狀態目錄，然後各自啟動一個主機：

```powershell
$env:EShop__DataPath = (Resolve-Path .\DEMO\ESHOP).Path
$env:EShop__StateDataPath = Join-Path $env:EShop__DataPath 'App_Data'

# 視窗 1：商店、API 及實驗儀表板
dotnet run --project .\DEMO\ESHOP\src\Contoso.eShop.Web\Contoso.eShop.Web.csproj -c Release --no-build -- --urls http://127.0.0.1:5210

# 視窗 2：獨立、唯讀的 Public API 主機
dotnet run --project .\DEMO\ESHOP\src\Contoso.eShop.PublicApi\Contoso.eShop.PublicApi.csproj -c Release --no-build -- --urls http://127.0.0.1:5211
```

商店網址為 `http://127.0.0.1:5210/Catalog`。Public API 提供
`/api/catalog`、`/api/catalog/{sku}`、`/api/brands`、`/api/types`、
`/api/orders`、`/api/orders/{id}`、`/api/reviews/{sku}` 與
`/api/experiments/summary`。商品及訂單回應包含 `X-Total-Count`、
`X-Page`、`X-Page-Size` 與 `X-Total-Pages`；商品 API 接受 `query`、
`brand`、`category`、`page` 及 `pageSize`。兩個主機均提供 `/api/info`、
`/openapi/v1.json`、`/health/live`、`/health/ready` 和 `/health`。
Readiness 會檢查種子資料及非空商品目錄，並依模式檢查本機狀態目錄是否可寫入
或 Azure Table 是否可連線。

使用相同本機狀態目錄的寫入程序會透過鎖定檔互相協調。多節點部署請使用
Azure 儲存體；本機鎖定仰賴所有寫入程序配合及共用檔案系統的鎖定語意。

## 課堂操作流程

- 商品目錄每頁 24 筆，商品評論每頁 10 筆。價格與總額均為美元，使用
  `en-US` 格式。商品可加入由私有 cookie 識別的
  購物籃；`FREESHIP10` 套用 Core 定價規則的九折優惠。雖然代碼名稱含有
  FREESHIP，它本身不會免運。啟用 `FreeShippingBanner` 時，折扣後滿 $150
  免運；否則運費為 $12。`FlashSaleDiscount` 自動套用相同的九折優惠，
  不與優惠代碼重複計算。
- `CheckoutExperiment:Enabled=false`（預設）時，`CheckoutV2Experiment`
  功能旗標決定是否使用快速結帳；預設本機目標對象為 `beta`。其他使用者採
  經典結帳，先填運送資料再確認訂單。啟用實驗後，Core allocator 依執行 ID
  及受保護的訪客 ID 分配至 Variant A（經典）或 B（快速）。購物籃或報價
  變更時須重新開始結帳。有效票券送出後，即使交由其他程序重試也會回傳同一筆
  訂單；相同內容若屬新的購物籃版本，則可再次購買。只有已購買的版本會被清空。
  Azure 會一起提交訂單與採購標記，再有條件地清空購物籃；若清空尚未完成，
  重試時會補做。票券兩小時後到期。升級前的結帳表單會失效；依賴新保證之前
  請先停止舊版 Web 程序。使用 Azure 時，也請依下方上線步驟部署，再啟用寫入。
- Azure 購物籃寫入發生衝突且結果不明時，應用程式會回傳 HTTP 409，不會自動
  重做；請先檢查購物籃再重試。
- `/Experiments` 顯示所選 persona 的旗標及每個程序獨立的即時實驗摘要。
  預覽連結 `?variant=A`、`?variant=B` 及其後續表單送出都不計入曝光與
  轉換指標；**預覽結帳仍會建立真實的示範訂單**。摘要在程序重新啟動時
  重設，也不會與獨立的 Public API 程序共用。
- Q4 Release Announcement 一律顯示。啟用 `DarkLaunchSimilarItems` 時，
  商品詳情會執行影子候選商品計算並輸出遙測，但不顯示推薦內容。

本機旗標定義位於 `src\Contoso.eShop.Web\featureflags.local.json`，修改後會
重新載入。除了針對 `beta` 的結帳行為外，預設均為關閉。`/api/info` 的旗標
快照會反映目前 persona。

## 組合與設定

使用標準 .NET 主機的應用程式可以如下註冊 store：

```csharp
using Contoso.eShop.Infrastructure;

builder.Services.AddEshopInfrastructure(builder.Configuration, builder.Environment);
```

| 設定鍵 | 說明 |
| --- | --- |
| `EShop:DataPath` | 選用的資料根目錄，必須包含 `sample-data`。未設定時依序搜尋內容根目錄與輸出目錄；設定後若缺少任一種子檔案，會明確失敗。 |
| `EShop:StateDataPath` | 選用的本機可變狀態目錄。預設為所設定資料根目錄下的 `App_Data`；未設定資料根目錄時，則位於內容根目錄下。相對路徑以內容根目錄為基準。 |
| `EShop:Storage:ConnectionString` | 非空白時選用 Azure Table 儲存，否則使用本機 JSON store。請透過主機的秘密設定提供機密，勿提交至檔案。 |
| `EShop:FeatureFlagsFile` | 選用的其他本機旗標 JSON 檔案路徑；相對路徑以主機內容根目錄為基準，設定後若檔案不存在會明確失敗。 |
| `FeatureFlags:<name>` | `FreeShippingBanner`、`FlashSaleDiscount`、`CheckoutV2Experiment` 或 `DarkLaunchSimilarItems` 的布林值；選用的 `FeatureTargets:<name>` 清單可對指定 persona 啟用。 |
| `CheckoutExperiment:Enabled`、`CheckoutExperiment:RunId` | 啟用 50/50 實驗並指定執行 ID（預設 `checkout-q4-demo`）。 |
| `Diagnostics:EnableSimulation` | 預設 `false`；設為 `true` 後 GET 或 POST `/api/diagnostics/simulate` 可接受 `fault=http500`、`delayMs`（0–5000）及 `statusCode`（200–599）。非受控示範環境請保持關閉。 |
| `App:SlotRole`、`App:CommitSha` | `/api/info`、頁尾及遙測用的部署標籤；建置時戳記的 Git SHA 優先於 `App:CommitSha`。 |
| `Telemetry:ConsoleExporter`、`APPLICATIONINSIGHTS_CONNECTION_STRING` | 選用的主控台或 Azure Monitor OpenTelemetry 匯出設定；兩者都未設定時不設定遠端匯出器。 |

使用標準環境變數設定提供者時，設定鍵中的分隔符號請改用雙底線，例如
`EShop__StateDataPath` 和 `EShop__Storage__ConnectionString`。

本機 store 以原子方式寫入 `eshop-state.json`，並拒絕格式錯誤或重複的狀態
（包括與種子資料重複的評論 ID），不會直接覆寫。訂單、採購標記與符合版本的
購物籃清空會一起提交。`.eshop-state.lock` 協調使用相同狀態目錄的配合程序；
寫入程序執行時請勿移除此檔。在 Unix 上鎖定屬協作式。備份或還原狀態時請保留
採購標記。

取代狀態檔時會使用同目錄備份。失敗時會保留存在的 `.eshop-state-*.bak` 與
`.eshop-state-*.tmp` 復原檔，並嘗試還原舊檔。若主要狀態檔遺失且復原檔仍在，
store 會回報錯誤，不會回傳只有種子資料的結果。請停止所有主機、保留復原檔，
並將確認完整的備份還原為 `eshop-state.json`；暫存的 `.tmp` 可能包含尚未確認
或不完整的寫入。重新啟動並驗證資料後，才移除復原檔。若確定要重新開始，請先
備份，再將無效狀態檔與所有復原檔移出狀態目錄。

Web 主機將 ASP.NET Core Data Protection 金鑰儲存在本機狀態目錄的 `keys`
子目錄。設定 Azure 儲存體後，主機會在需要時建立 `eshop-dataprotection`
Blob 容器並共用 `keys.xml`；連接資訊必須同時允許 Blob 與 Table 存取。
應用程式不會額外加密這些課堂金鑰：請限制目錄或容器的存取，正式環境設計
應設定適當的金鑰加密。遺失金鑰環會使現有訪客 cookie 與進行中的結帳表單失效。

Azure store 會依需要建立 `products`、`orders`、`reviews` 與 `baskets` 資料表。
訂單流水號從種子資料接續，跨年度共用，達到 `9999` 後會明確失敗；
Azure 會在並行新增訂單時以原子方式保留流水號。若已提交的回應遺失，
且 SDK 重試時回報實體已存在，單次呼叫專屬的 token 可辨識原訂單，避免再次新增。
直接呼叫 `AddOrderAsync` 時，呼叫端自行重試不會去重；結帳改用帶有穩定採購鍵的
`PlaceOrderOnceAsync`。新增評論時將 ID 留空即可產生 GUID。
若並行呼叫端自行指定相同評論 ID，且商品分割區不同，Azure 無法保證拒絕重複項目。

### Azure 訂單讀取器上線與回滾

`orders` partition 同時包含 `sequence-*` 訂單列與 `purchase-*` 標記。本版
Web 與 PublicApi 的讀取器會略過標記；`71dece2` 讀取器則會將每一列反序列化
為訂單，出現標記後便會失敗。

1. 暫停並排空結帳寫入，包括每個 Web 入口的 `POST /Checkout/Place`，以及直接
   呼叫 `PlaceOrderOnceAsync` 的程式。系統沒有內建的標記寫入關閉開關；部署
   期間請持續暫停寫入。
2. 將 Task 3B fix round 2 或更新版本的標記感知讀取器部署至**所有 Web 與
   PublicApi 執行個體**。不要建立測試訂單；逐一驗證 `/api/info`、
   `/health/ready` 與 `/api/orders`。
3. 確認每個讀取器均已更新後，才恢復結帳寫入。升級前的表單請重新開始結帳。

任一主機最低支援的回滾版本為 **Task 3B fix round 2**（提交
`fix(eshop): preserve state during replacement failure`）或更新版本；只要可能
仍有採購標記，就不要回滾到更舊的版本。還原更早的無標記快照可能丟失較新的
訂單，不能視為一般回滾作業。

`Contoso.eShop.Core` 可獨立封裝，且不相依 Azure。Web 與 Infrastructure
目前使用專案參照。`UseNuGetCorePackage` 屬於保留給後續套件模式使用端的
屬性，目前不會切換這些參照。

自訂 OpenTelemetry instruments 包含 `eshop.experiment.impression`、
`eshop.experiment.conversion`、`eshop.order.value` 與
`eshop.experiment.checkout_duration_ms`；量測帶有實驗、variant、假名化
session、slot、版本及 Git SHA 標籤。session 屬高基數遙測，應限制其存取。

## 本機驗證

從存放庫根目錄執行，並使用該機器核准的 NuGet 來源：

```powershell
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source <approved-nuget-source>
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
dotnet pack .\DEMO\ESHOP\src\Contoso.eShop.Core\Contoso.eShop.Core.csproj -c Release --no-build -o .\DEMO\ESHOP\dist\nupkg
```

測試不需要即時 Azure 帳戶。
