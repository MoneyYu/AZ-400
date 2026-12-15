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
預設使用專案參照。套件模式會將兩者切換為指定的 Core 套件，並使 `/api/info`
顯示 `pricingSource = NuGet package`；封裝指令使用隔離的 NuGet 快取。

自訂 OpenTelemetry instruments 包含 `eshop.experiment.impression`、
`eshop.experiment.conversion`、`eshop.order.value` 與
`eshop.experiment.checkout_duration_ms`；量測帶有實驗、variant、假名化
session、slot、版本及 Git SHA 標籤。session 屬高基數遙測，應限制其存取。

## 交付、匯出與復原

這些資產僅供課堂示範，不是正式環境的安全基準。Web 應用程式（包含管理、
訂單，以及啟用時的診斷功能）**沒有驗證機制**。請限制網路存取、使用虛構
資料，並保護儲存體連線資訊、Data Protection 金鑰環及管線成品。Azure 資源
會產生費用。未另行確認訂用帳戶、資源群組及應用程式的授權範圍前，請勿執行
部署、流量或清理指令。

### 匯出與封裝

從存放庫根目錄執行，目的地必須是 eShop 原始碼目錄以外的空目錄：

```powershell
$destination = '<empty-class-repository-directory>'
.\DEMO\ESHOP\scripts\Export-EShopDemoRepo.ps1 -Destination $destination
```

匯出結果為獨立的扁平目錄，包含種子資料與管線，不包含建置輸出（含編譯後的
Bicep JSON）或可變狀態，並保留參數 JSON；
來源與目的地路徑不可包含符號連結或 reparse point。
連接 Azure DevOps 前，請在匯出目錄初始化並提交獨立 Git 存放庫。下列 YAML
路徑以扁平匯出存放庫的 checkout 根目錄為基準，不是課程存放庫根目錄。

從乾淨的 checkout 建立 ZIP，使用該機器核准的 NuGet 來源：

```powershell
$sha = '<full-40-character-commit-sha>'
$source = '<approved-nuget-source>'
.\DEMO\ESHOP\scripts\Build-DeployPackage.ps1 -Version 1.1.0 -CommitSha $sha -Configuration Release -RestoreSource $source
```

`dist\contoso-eshop-1.1.0.zip` 的根目錄即為發佈內容；
`dist\package-manifest.json` 記錄版本、SHA、時間與 Core 來源。套件模式請
加上 `-UseNuGetCorePackage -CorePackageVersion 1.1.0`；使用既有 feed 時再
加上 `-CorePackageFeed <feed-url>`。未指定 feed 時，指令會將 Core 封裝至
自己的隔離本機 feed。使用私人 feed 前須先完成驗證，不要在 URL 中放入認證。
指定的精確 Core 版本來自該 feed，其他相依套件則使用 `-RestoreSource` 或已
設定的 NuGet 來源。Pipeline 08 預設從基底 feed 取得相依套件，該 feed 須透過
upstream 提供這些套件；也可指定核准的 `dependencySource`。

除非指定 `-SkipTests`，套件模式會在本機 loopback 連接埠執行解壓後的 ZIP，
驗證交付 Core 的雜湊、應用程式識別與優惠碼價格情境。manifest 的
`packageModeTest` 會記錄驗證證據；使用 `-SkipTests` 時狀態為 `skipped`。

### Azure 資源與 slot

`infra\bicep\main.bicep` 的目標範圍是訂用帳戶，會建立專用的
`AZ400-ESHOP-<postfix>` 資源群組、Linux App Service 與 staging/canary、
Storage、App Configuration、ACR 及監視資源。`enableAks` 預設為 false；
無論是否啟用 AKS 都會建立 ACR。產生的儲存體連線資訊放在 app setting，不會
作為輸出。重新部署範本會取代受管理的 app settings 集合並重新套用預設值
（包含停用實驗）；重新套用前請保留另外管理的設定。確認訂用帳戶、postfix、
區域、權限與費用範圍後，授權操作人員可
先檢視再部署：

```powershell
$subscription = '<subscription-id>'
$location = '<azure-region>'
$postfix = '<unique-class-postfix>'
az deployment sub what-if --subscription $subscription --location $location --template-file .\DEMO\ESHOP\infra\bicep\main.bicep --parameters "groupPostfix=$postfix"
# 只有另行取得部署授權後才能執行：
az deployment sub create --subscription $subscription --location $location --template-file .\DEMO\ESHOP\infra\bicep\main.bicep --parameters "groupPostfix=$postfix"
```

使用 `scripts\Deploy-WebAppSlot.ps1` 將 ZIP 部署至指定 slot，傳入
`-ResourceGroup`、`-WebAppName`、`-Slot staging`、`-PackagePath`、
`-ExpectedVersion` 與 `-ExpectedSha`；只有在首次正式站部署已明確獲准時才
省略 `-Slot`。逐一驗證各 slot 的 `/health/ready` 與 `/api/info`。允許寫入
或交換前，請先遵循上方「Azure 訂單讀取器上線與回滾」，並記錄相容的基準
版本及 SHA，以供復原。

App Service 身分需要 App Configuration Data Reader；角色指派可能需要時間
傳播。App Service 將純量 `FeatureFlags:*` 與
`FeatureTargets:CheckoutV2Experiment:0` 參照解析成環境變數。這是平台參照，
並非程序內即時重新整理提供者：變更後請重新啟動受影響的站台或 slot，再檢查
`/api/info`。若參照無法解析或 readiness 失敗，請先檢查身分、權限與設定，
再重試。其他 slot 共用相同 store，之後也可能讀到變更；請明確協調。參考：
https://learn.microsoft.com/en-us/azure/app-service/app-service-configuration-references。

### Azure Pipelines

在匯出存放庫中，從 `azure-pipelines\` 建立管線。CI 管線命名為
`01-ci-build-test`，供 CD 的 pipeline resource 參照。預設集區是
`AZ400-SelfHosted-Sandbox`；可選 `Hosted`，或依所選示範設定 Linux/Windows
能力、核准的 feed、原生 Trivy、service connection 與 environment 檢查。

| 管線 | 操作與復原 |
| --- | --- |
| `01`、`01b`、`02` | 建置及測試一次 SHA 戳記 ZIP、檢查 agent 能力，或建置及掃描具 digest 的映像。 |
| `03`、`03b` | 將所選 CI 成品部署至 staging、核准並交換，或在同一 job 中持續探測交換與換回。設定 `production` 核准檢查及不受保護的 `slot-rollback` 復原 environment。 |
| `04` | 驗證基準版本/SHA，將精確的 CI ZIP 部署至 canary，再分流 10% 與 50%；失敗時清除分流。`canary-rollback` 不應設定核准關卡。 |
| `04b` | 更改共用純量旗標前先發佈快照；可切換 banner、dark launch，或選擇結帳的 `Beta`、`All`、`Off`。還原時指定**先前**的 `snapshotRunId`，並保留其成品。 |
| `04c` | 產生至少 200 個真實訪客工作階段，顯示 `/api/experiments/summary`。先啟用 `CheckoutExperiment__Enabled` 並設定 `CheckoutExperiment__RunId`；完成後還原原設定。 |
| `05`、`06`、`07` | 推進或還原不可變 AKS 映像、Bicep build／經授權的 what-if，或掃描相依套件與檔案。 |
| `08`、`09` | 發佈／升級 Core 並驗證隔離 feed 還原，或暫時啟用診斷、驗證遙測、建立 Boards Bug，最後還原診斷設定。 |

`02` 管線的 `restoreSource` 請指定無憑證、且供實際建置映像的機器使用之核准
NuGet URL：`docker` 看 Docker daemon，`acrBuild` 看 ACR。`auto` 會使用映像中
SDK 的預設來源，只有這些來源獲准時才能使用。直接執行 `docker build` 時可加上
`--build-arg RESTORE_SOURCE=<approved-nuget-url>`。建置參數不是秘密，禁止放入
憑證、權杖、query string 或 fragment。需要驗證的 feed 必須另外使用安全的建置
憑證機制；此範例未提供該機制。

`04b` 的 ring 使用指定 persona，**不是百分比分流**：Beta 指向 `beta`、
All 設定全域旗標，Off 使用不屬於任何 persona 的目標。受量測的結帳實驗是
另一項設定；Off 假設其他設定來源沒有額外的
`FeatureTargets:CheckoutV2Experiment` 項目。啟用實驗時會覆蓋此旗標對
variant 的選擇。跨多個鍵的旗標操作不是
原子的，也不會鎖住其他寫入者，請使用獨占示範時段。若部分操作失敗，請還原
已發佈快照並重新啟動目標 slot。新變更前會拒絕過期快照；明確執行 restore
仍可能覆寫後續變更，因此請先確認 store 與快照。

### 流量與 Kubernetes

僅可使用已授權、可重建的示範目標。下列指令會實際建立購物籃、評論及／或
訂單；`-SimulateFault` 另會刻意要求一個 HTTP 500，且必須先設
`Diagnostics:EnableSimulation=true`。

```powershell
$base = '<approved-demo-https-origin>'
.\DEMO\ESHOP\scripts\Invoke-DemoTraffic.ps1 -BaseUrl $base -MaxRequests 25 -FailUnderPercent 100
.\DEMO\ESHOP\scripts\Generate-DemoData.ps1 -BaseUrl $base -Rounds 3
.\DEMO\ESHOP\scripts\Generate-TrafficAndExperiments.ps1 -BaseUrl $base -Sessions 200 -CompleteEvery 5 -ExpectedRunId '<enabled-run-id>'
```

實驗使用應用程式的 50/50 雜湊分配；有限樣本不保證每個 variant 都恰為
100 個工作階段。每次完成結帳都是真實寫入的合成訂單，不是推估轉換；不要將
產生的轉換率當成客戶行為證據。摘要屬程序本機資料，重新啟動時會重設，也不
與 Public API 共用。若要在課堂看到完整摘要，請使用單一 Web 執行個體並停用
canary 分流；多執行個體可能只顯示部分數量。

AKS 的非 root .NET 10 映像使用 port 8080。套用前請在 `infra\k8s` 的副本中，
將刻意設為無效的映像位置換成已驗證的
`registry/repository@sha256:<digest>`；使用 `05` 管線前先建立初始部署，
並記錄 revision 與基準 SHA。Service 為 `ClusterIP`，請提供受控 ingress 或
port-forward 供探測使用。映像將 `TMPDIR` 指向可寫入的 `App_Data`，供
.NET diagnostic socket 使用；以唯讀根檔案系統執行時請掛載該目錄。
透過選用的 `contoso-eshop-config` Secret 或核准的
秘密管理機制提供 `EShop__Storage__ConnectionString`、
`APPLICATIONINSIGHTS_CONNECTION_STRING` 及所需的旗標／實驗環境變數；
Kubernetes **不會**自動載入 App Configuration。兩個本機 `emptyDir` replica
的可變狀態與金鑰環彼此獨立；有意義的多 replica 流量須使用共用 Azure
Table/Blob 儲存體。若 rollout 失敗，以記錄的 revision 執行
`kubectl rollout undo`，再驗證 rollout 狀態與 `/api/info`；切勿回滾至不相容
的訂單讀取器。

## 本機驗證

從存放庫根目錄執行，並使用該機器核准的 NuGet 來源：

```powershell
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source <approved-nuget-source>
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
dotnet pack .\DEMO\ESHOP\src\Contoso.eShop.Core\Contoso.eShop.Core.csproj -c Release --no-build -o .\DEMO\ESHOP\dist\nupkg
az bicep build --file .\DEMO\ESHOP\infra\bicep\main.bicep --stdout | Out-Null
Invoke-Pester -Script .\DEMO\ESHOP\tests\PipelineContract.Tests.ps1
```

測試不需要即時 Azure 帳戶。
