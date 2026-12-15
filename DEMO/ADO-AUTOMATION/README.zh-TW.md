# Azure DevOps 課堂自動化

[English](README.md)

此 PowerShell 7 工具會建立 AZ-400 課堂 Demo 所需的 Boards、Repos、Pipeline、
Environment、Feed 與 Self-Hosted Agent Pool。每次執行都必須明確指定
`-Organization` 與 `-Project`。

## 必要條件

- PowerShell 7
- Azure CLI 及 `azure-devops` 擴充
- `git`
- 對明確指定 project 的 Azure DevOps 權限

指令碼不接受 PAT 參數，也不會將 PAT 存入檔案。若已設定
`AZURE_DEVOPS_EXT_PAT`，repository fetch/push 只會透過 process environment 的
`AZ400_GIT_AUTH_HEADER`，搭配
`git --config-env=http.extraheader=AZ400_GIT_AUTH_HEADER` 傳遞。否則可使用
既有 Git credential helper；只有 `az account get-access-token` 成功時才嘗試
Entra bearer token。`az devops login` 不會被假設為 Entra 驗證。

## 寫入前預覽

從 repository 根目錄執行：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/example `
  -Project EXAMPLE `
  -Scenario Both `
  -DryRun
```

Dry-run 不會啟動 Azure CLI process，也不會建立輸出目錄。`-Scenario Both`
會分別建立 `<Project>-OrderOps` 與 `<Project>-eShop`，避免 backlog 混用。

## 建置

先確認目標為空白或明確要重用的 Demo project，再建立 managed Agile project：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Initialize-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -CreateProject `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

Initializer 會：

1. 驗證已提交的 300 筆情境資料；
2. 建立或調整團隊、區域、六個 Sprint 與 Shared Query；
3. 以每批 200 個 ID 讀取既有工作項目，並依 Epic、Feature、Story、
   Task/Bug 父項優先 wave 平行建立；
4. 匯出課堂來源並完成五個歷史 PR，再啟用 `main` blocking policy；
5. 建立 org-level self-hosted pool、該 project 的 queue、Pipeline、
   Environment、Check、Policy、Feed 與兩個 live PR；以及
6. 執行唯讀驗證報告。

隔離 E2E 執行時可覆寫 pool：

```powershell
-AgentPoolName AZ400-E2E-20261214-Pool
```

覆寫後，repository setup 會替換所有匯出 YAML 中
`default: AZ400-SelfHosted-Sandbox`。Organization pool 以
`autoProvision: false` 建立，只授權此 project 的 queue。

五個歷史 PR 會先完成，之後才設定 policy。綠色 classroom feature 是 active
PR #1；draft vulnerable-dependency branch 是 PR #2，Scan 07 evaluation 會被
明確排入佇列。

Commit mention linking 是 Azure Repos 預設開啟的 repository setting。
自動化使用此受支援預設值，不呼叫未公開的 `repositorySettings` REST
location。

## 驗證

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\05-Verify-AzDoDemo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -AgentPoolName AZ400-SelfHosted-Sandbox
```

驗證為唯讀，會報告數量、PR 狀態、Policy、Feed、Pipeline、Queue 授權與 online
agent capability。若 `production` Branch Control Task Check 允許的 branch
不是精確的 `refs/heads/main`，或 solo-trainer Approval 禁止 requester 核准，
指令碼會失敗。

## Reset

先預覽：

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -CleanWorkItems `
  -WhatIf

pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\Reset-Az400Demo.ps1 `
  -Organization https://dev.azure.com/<org> `
  -Project AZ400-eShop `
  -Scenario ContosoEShop `
  -DeleteProject `
  -WhatIf
```

`-DeleteProject` 受 project description 的
`[AZ400-DEMO-MANAGED]` marker 保護。刪除時，`-AllowExistingProject` 永遠不能
繞過 marker。未加 `-WhatIf` 時仍可透過 `SupportsShouldProcess` 使用
`-Confirm`。

## 資料與測試

```powershell
pwsh -NoProfile -File .\DEMO\ADO-AUTOMATION\00-Generate-DemoDatasets.ps1 -ValidateOnly
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\DatasetGenerator.Tests.ps1 -PassThru"
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\AzDoAutomation.Core.Tests.ps1 -PassThru"
pwsh -NoProfile -Command "Invoke-Pester -Script .\DEMO\ADO-AUTOMATION\tests\AzDoAutomation.Delivery.Tests.ps1 -PassThru"
```

資料集為可重現的虛構資料。每份 backlog 有 300 個工作項目。Northwind 保留
原始 12 筆 catalog 與 15 筆 order，並產生 120 個 SKU 與 240 筆 order；eShop
包含 120 個商品、250 筆 order、300 筆 review 與 300 個 backlog item。
