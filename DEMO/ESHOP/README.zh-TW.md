# Contoso eShop 基礎架構

此 .NET 10 方案提供課堂示範所需的領域模型、定價、實驗分流，以及使用
本機 JSON 或 Azure Table 儲存的 `IEshopStore`。目前尚未包含 Web 和
Public API 應用程式。

`sample-data` 中不可變的 JSON 檔案是共用種子資料。商品修改、新增的訂單與
評論，以及購物籃均另行儲存，再與種子資料合併。Infrastructure 專案會將
種子資料複製至建置與發佈輸出。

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

使用標準環境變數設定提供者時，設定鍵中的分隔符號請改用雙底線，例如
`EShop__StateDataPath` 和 `EShop__Storage__ConnectionString`。

本機 store 以原子方式寫入 `eshop-state.json`，並拒絕格式錯誤或重複的狀態
（包括與種子資料重複的評論 ID），不會直接覆寫。可從備份還原狀態檔，
或移開無效檔案以重新開始；種子檔案不會被修改。其鎖定可協調同一處理程序內的
store，無法協調共用狀態目錄的多個處理程序。

Azure store 會依需要建立 `products`、`orders`、`reviews` 與 `baskets` 資料表。
訂單流水號從種子資料接續，跨年度共用，達到 `9999` 後會明確失敗；
Azure 會在並行新增訂單時以原子方式保留流水號。若已提交的回應遺失，
且 SDK 重試時回報實體已存在，單次呼叫專屬的 token 可辨識原訂單，避免再次新增。
呼叫端自行重試則是新的呼叫，不會去重。新增評論時將 ID 留空即可產生 GUID。
若並行呼叫端自行指定相同評論 ID，且商品分割區不同，Azure 無法保證拒絕重複項目。

`Contoso.eShop.Core` 可獨立封裝，且不相依 Azure。`UseNuGetCorePackage`
已供後續使用端設定；使用套件模式的應用程式不屬於此基礎架構。

## 本機驗證

從存放庫根目錄執行，並使用該機器核准的 NuGet 來源：

```powershell
dotnet restore .\DEMO\ESHOP\Contoso.eShop.sln --source <approved-nuget-source>
dotnet build .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-restore
dotnet test .\DEMO\ESHOP\Contoso.eShop.sln -c Release --no-build
dotnet pack .\DEMO\ESHOP\src\Contoso.eShop.Core\Contoso.eShop.Core.csproj -c Release --no-build -o .\DEMO\ESHOP\dist\nupkg
```

測試不需要即時 Azure 帳戶。
