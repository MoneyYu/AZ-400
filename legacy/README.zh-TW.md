# AZ-400 歷史 Demo 資產

> 英文為主版本：[English](README.md)

此目錄完整保留 AZ-400 過去的 Demo、基礎架構與 Pulumi 資產，不刪除 Git 歷史。現在使用中的
Demo 應用程式與備援基礎架構分別位於 `DEMO\APP\` 與 `TERRAFORM\`。

## 已歸檔資料夾

| 資料夾 | 原始位置 | 說明 |
| --- | --- | --- |
| `TERRAFORM\` | 根目錄 `TERRAFORM\` | 舊版 AzureRM 3.x stack 與未啟用的 `TEMP\` 範例 |
| `DEMO\` | 根目錄 `DEMO\` | 舊版模組編號 Demo 與原始 `SimpleWeb.Github.txt` 參考 |
| `AKSDEMO\` | 根目錄 `AKSDEMO\` | 舊版 AKS CLI Demo |
| `PULUMI\` | 根目錄 `PULUMI\` | 獨立的 .NET Core 3.1 Pulumi 範例 |

請將這些檔案視為歷史參考。若要重新使用，必須先檢查 provider 版本、憑證、寫死端點、名稱衝突
及 Azure Policy 相容性。歷史模組編號不等同於目前八個 Learning Paths 的編號。
