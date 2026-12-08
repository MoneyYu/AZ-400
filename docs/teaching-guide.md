<!--
本檔為講師備課用的原創整理，非 Microsoft 官方教材，亦非逐字轉載官方講師手冊、講者備忘或測驗解答。
本 repository 為公開 repository。此處僅收錄公開來源與去識別化範例，不包含內部講稿、真實租戶或訂閱識別資料、帳號與金鑰。
學員端連結與影片以 README.md 為主；每次授課前仍需重新驗證外部連結與產品行為。
-->

# AZ-400 備課指南（講師用）

> **AZ-400T00-A: Design and Implement Microsoft DevOps solutions**<br/>
> 對象：DevOps Engineer / Platform Engineer / Azure Developer / SRE<br/>
> 等級：Advanced｜官方時長：4 days｜目前架構：8 個 Learning Paths、47 個 Modules<br/>
> 內容確認日：2026-12-07

:::info
**Northwind OrderOps Demo 操作手冊**

- [English: AZ-400 Demo Environment](demo-environment.md)
- [繁體中文：AZ-400 Demo 環境](demo-environment.zh-TW.md)
:::

:::warning
**課程與認證生命週期提醒**

- [Microsoft Certified: DevOps Engineer Expert](https://learn.microsoft.com/en-us/credentials/certifications/devops-engineer/) 與 Exam AZ-400 預計於 **2027-02-01** 退休。
- [Microsoft Certified: Azure Developer Associate](https://learn.microsoft.com/en-us/credentials/certifications/azure-developer/) 已於 **2026-07-31** 退休，不能把 AZ-204 當作現在可新取得的前置憑證。
- 開課前請同時查閱 [Credential retirement](https://learn.microsoft.com/en-us/credentials/support/credential-retirement) 與 AZ-400 Exam / Certification 頁，確認後續憑證規劃是否已有替代公告。
:::

## 1. 課程概覽

### 1.1 課程定位

AZ-400T00-A 教的是跨 Azure DevOps 與 GitHub 的 DevOps 系統設計與實作，不是單一工具操作課。主要能力包括：

- DevOps 轉型、Agile work tracking、Git 策略與 collaboration。
- Azure Pipelines 與 GitHub Actions 的 CI、agent / runner、pipeline architecture。
- Release strategy、deployment patterns、approvals、gates、testing。
- Workload identity、Key Vault、App Configuration 與安全部署。
- ARM / Bicep / Azure CLI / PowerShell / Terraform / DSC 與 configuration management。
- DevSecOps、Software Composition Analysis、code / secret / dependency security。
- Azure Artifacts、GitHub Packages、upstream sources 與 versioning。
- Azure Monitor、Application Insights、KQL、dashboards、alerts、blameless retrospectives。

### 1.2 版本落差提醒

- repository 中的 `AZ-400.md` 是保留的歷史參考快照，不是本次主學員頁面。
- 新的 `README.md` 以目前 8 個 Learning Paths 的 `M01`-`M08` 架構為準。
- 舊版 AZ-400 的 `M01`-`M20` Lab 編號、`legacy/DEMO/Mxx`、`legacy/TERRAFORM/MODxx` 與現在的 `M01`-`M08` **不是同一套編號**，請以主題對應，不可依數字直接配對。
- 舊官方 Lab repo `MicrosoftLearning/AZ400-DesigningandImplementingMicrosoftDevOpsSolutions` 已封存；目前 Lab 入口改用 [MicrosoftLearning/mslearn-devops](https://microsoftlearning.github.io/mslearn-devops/)。
- [Azure DevOps Demo Generator 已停止投資與功能更新](https://learn.microsoft.com/en-us/azure/devops/demo-gen/?view=azure-devops)。舊練習若依賴 Demo Generator，改用 Azure DevOps CLI、REST API、手動建立 Project，或 repository 中目前仍有效的 sample repo。

### 1.3 先備知識

學員建議具備：

- Azure administration 或 application development 的實務經驗。
- Git、branching、pull request、CI/CD 的基本觀念。
- 至少一種應用程式語言、CLI / scripting 經驗。
- Azure identity、RBAC、networking、App Service、Container、Key Vault 的基礎。
- Azure DevOps 或 GitHub 其中至少一套平台的基本操作經驗。

## 2. 目前 8 個 Learning Paths 與 47 個 Modules

| Learning Path | 官方 Microsoft Learn modules | 建議課堂重點 |
| --- | --- | --- |
| **M01 - Development for Enterprise DevOps** | Introduction to DevOps；Plan Agile with GitHub Projects and Azure Boards；Design and implement branch strategies and workflows；Collaborate with pull requests in Azure Repos；Explore Git hooks；Plan to foster inner source；Manage and configure repositories；Identify technical debt | DevOps transformation、work tracking、branch / PR policy、inner source、technical debt |
| **M02 - Implement CI with Azure Pipelines and GitHub Actions** | Explore Azure Pipelines；Manage Azure Pipeline agents and pools；Describe pipelines and concurrency；Design and implement a pipeline strategy；Integrate with Azure Pipelines；Introduction to GitHub Actions；Learn continuous integration with GitHub Actions；Design a container build strategy | Agent / Runner、YAML、triggers、concurrency、integration、container build |
| **M03 - Design and implement a release strategy** | Create a Release Pipeline；Explore release strategy recommendations；Configure and Provision Environments；Manage and Modularize Tasks and Templates；Automate inspection of health | Environments、deployment jobs、approvals、gates、templates、health inspection |
| **M04 - Implement a secure continuous deployment using Azure Pipelines** | Introduction to deployment patterns；Implement blue-green deployment and feature toggles；Implement canary releases and dark launching；Implement A/B testing and progressive exposure deployment；Integrate with identity management systems；Manage application configuration data | Deployment patterns、feature flags、identity、secrets、configuration |
| **M05 - Manage infrastructure as code using Azure and DSC** | Explore Infrastructure as Code and configuration management；Create Azure Resources by using ARM templates；Create Azure Resources Using Azure CLI；Explore Azure Automation with DevOps；Implement DSC；Implement Bicep | Declarative IaC、Bicep / ARM、CLI / automation、configuration drift |
| **M06 - Implement security and validate code bases for compliance** | Introduction to Secure DevOps；Implement open-source software；Software Composition Analysis；Security monitoring and governance | Shift-left security、license / dependency governance、GitHub Advanced Security |
| **M07 - Design and implement a dependency management strategy** | Explore package dependencies；Understand package management；Migrate, consolidate, and secure artifacts；Implement a versioning strategy；Introduction to GitHub Packages | Azure Artifacts、GitHub Packages、upstream、views、SemVer、supply chain |
| **M08 - Implement continuous feedback** | Implement Tools to Track Usage and Flow；Develop monitor and status dashboards；Share knowledge within teams；Design processes to automate application analytics；Manage alerts, blameless retrospectives and a just culture | Telemetry、dashboards、knowledge sharing、alerts、blameless culture |

### 2.1 現行 Lab 來源對應

`mslearn-devops` 是依難度與情境組織，不採舊 AZ-400 `Mxx` 編號。授課時請把 Lab 當作概念驗證，而不是逐個對照 Module。

| Course Mxx | 建議使用的 `mslearn-devops` 練習主題 |
| --- | --- |
| M01 | `basic/01-06`（GitHub Projects、Azure Boards、Git / GitHub repositories）；`agentic` 的 Copilot code review exercises |
| M02 | `intermediate/04-07`（agent pools、Azure Pipelines CI、GitHub Actions、container delivery）；`agentic` 的 pipeline build / troubleshoot exercises |
| M03 | `intermediate/08`（functional tests）；`advanced/03-04`（YAML pipelines、release gates）；`agentic` 的 multistage release exercises |
| M04 | `advanced/05-06`（Key Vault、App Configuration / feature flags）；`intermediate/07`（container deployment）；`agentic` 的 release exercises |
| M05 | `intermediate/01`、`advanced/02`、`advanced/07`（Bicep + CI/CD / self-service IaC）；`agentic` 的 IaC orchestration exercise |
| M06 | `agentic` 的 security analysis、GitHub Agentic Workflow、Copilot CLI / ADO security analysis exercises |
| M07 | `intermediate/09` 與 `new-09-suggestion`（Azure Artifacts / NuGet package management） |
| M08 | `basic/03`（Azure Monitor / Application Insights）、`basic/05`（Project Wiki）；`advanced/08`（Load Testing）；`agentic` 的 observation / SRE Agent exercises |

> 請只從 [mslearn-devops exercise index](https://microsoftlearning.github.io/mslearn-devops/) 選擇目前仍公開、且班級時間允許的練習；不要把整套 exercise catalog 塞進 4 天課程。

## 3. 建議議程與時間分配（4 天）

以下時間為講師排課建議，不是 Microsoft 官方逐時議程。每個 work block 可依班級程度調整為講授、討論或 Lab。

| 時段 | Day 1 | Day 2 | Day 3 | Day 4 |
| --- | --- | --- | --- | --- |
| 08:45-09:00 | Check-in / environment | Review | Review | Review |
| 09:00-10:30 | M01 DevOps transformation + Agile planning | M03 release strategy | M05 IaC / ARM / Bicep | M07 dependency management |
| 10:30-10:45 | Break | Break | Break | Break |
| 10:45-12:00 | M01 Git strategy / PR / inner source | M03 environments / templates / gates | M05 Azure CLI / PowerShell / automation | M07 Azure Artifacts / GitHub Packages |
| 12:00-13:00 | Lunch | Lunch | Lunch | Lunch |
| 13:00-14:30 | M02 Azure Pipelines / agents / YAML | M04 identity / configuration / secrets | M06 Secure DevOps / SCA / compliance | M08 observability / feedback |
| 14:30-14:45 | Break | Break | Break | Break |
| 14:45-16:15 | Hands-on: CI with Azure Pipelines / GitHub Actions | Hands-on: deployment patterns / feature flags | Hands-on: security controls / code scanning | Integrated recap + exam guidance |
| 16:15-16:30 | Knowledge check / cleanup | Knowledge check / cleanup | Knowledge check / cleanup | Survey / achievement code |

### 排課原則

- Day 1 的主線是 **flow of work**：Work Item → branch → PR → pipeline。
- Day 2 的主線是 **continuous delivery control**：artifact → environment → test → approval / gate → safe progressive deployment。
- Day 3 的主線是 **repeatable and secure software supply chain**：declarative IaC、identity、configuration、Shift-left security、compliance。
- Day 4 的主線是 **dependency governance + continuous feedback**：feed、package、telemetry、alert、blameless improvement。
- `mslearn-devops` 的 Agentic 練習可以當成進階示範，不要取代核心 AZ-400 CLI / YAML / pipeline 操作。

## 4. 貫穿全課的核心觀念

### 4.1 Azure DevOps vs GitHub

| Azure DevOps | GitHub | 教學說法 |
| --- | --- | --- |
| Azure Boards、Repos、Pipelines、Artifacts、Test Plans | Issues / Projects、Repositories、Actions、Packages、advanced code security | 兩者都能支撐 DevOps，但既有投資、治理邊界與整合需求會決定選擇 |
| Enterprise planning / process control 可細緻設定 | Developer experience、pull request、repository-first collaboration 強 | 不要把課程講成二選一；實務常見 GitHub + Azure Boards / Azure Pipelines 的混合 |
| Azure DevOps 仍是正式產品 | GitHub 不是 Azure DevOps 的同義替代 | 聚焦能力選擇與整合，不散播產品淘汰謠言 |

### 4.2 Azure Pipelines vs GitHub Actions

| 面向 | Azure Pipelines | GitHub Actions |
| --- | --- | --- |
| 主要設定 | `azure-pipelines.yml` | `.github/workflows/*.yml` |
| 執行單位 | job / stage / deployment job / task | job / step / action |
| 執行基礎 | agent + agent pool | runner |
| 部署保護 | environments、checks、approvals、gates | environments、protection rules、reviewers |
| 可重用性 | templates、task groups | reusable workflows、composite actions |
| Azure 身分 | service connection / workload identity federation | OIDC / service principal / workload identity |

### 4.3 Classic vs YAML

- Classic editor 適合閱讀、遷移與 legacy troubleshooting，但缺乏 code review 與 branch-based lifecycle。
- YAML pipeline 是 pipeline-as-code，能用 PR review、diff、branch policy、template 與 version history 管理。
- 說明 Release Classic 與 YAML multistage pipeline 都可能遇到；不要把「Classic Release 已存在」等同於最佳現代設計。

### 4.4 ARM JSON vs Bicep vs Terraform

- **ARM JSON**：Azure 原生 control plane representation，語法冗長。
- **Bicep**：Azure-first declarative DSL，編譯為 ARM；型別、module、可讀性與 VS Code tooling 較佳。
- **Terraform**：multi-cloud / ecosystem-oriented IaC，state 與 provider model 是重要概念。
- 比較時聚焦團隊 ownership、provider availability、state governance、module reuse，不以「誰最好」下結論。

### 4.5 Long-lived secret vs workload identity federation / managed identity

- Secret / certificate / access key：需要發行、輪替、儲存與撤銷，洩漏半徑較大。
- Workload identity federation (OIDC)：workflow 以短效 token 換取 Azure access token，不需把 Azure credential 存成長期 GitHub / pipeline secret。
- Managed identity：Azure resource 對 Azure resource 存取的首選，但不取代所有 human / external CI 身分情境。
- Azure Pipelines 的 service connection 與 GitHub Actions 的 OIDC 應一起教；概念是短效、可稽核、最小權限。

### 4.6 Deployment patterns

| Pattern | 適用問題 | 常見風險 |
| --- | --- | --- |
| Blue-green | 可快速切換並 rollback 的兩組 production-like environments | 成本與資料 schema / state 相容 |
| Canary | 先把少量流量導到新版本觀察 | monitoring signal 與 rollback threshold |
| Dark launching | 在不對外曝光結果的情況下驗證新路徑 | 看不見不代表沒成本，仍可能影響後端 |
| A/B testing | 比較使用者行為與商業結果 | 實驗設計、樣本量、倫理與 metrics |
| Ring / progressive exposure | 依地區、群組、風險逐步擴大 | ring 定義、部署時間、feature compatibility |

### 4.7 Package strategy

- Azure Artifacts 適合 Azure DevOps 生態、organization / project feed 權限與 pipeline 整合。
- GitHub Packages 適合 repository / organization policy、GitHub Actions 與 package source close to code。
- Upstream sources 不等於無限 cache；要教 feed permissions、retention、version immutability、view promotion 與 supply-chain controls。
- SemVer 的 `MAJOR.MINOR.PATCH` 不是單純命名規則，而是 consumer 相容性契約。

### 4.8 Security and compliance

- SAST / CodeQL、secret scanning、SCA / Dependabot、license review 各自回答不同問題。
- Secret scanning 負責發現秘密，不代表 access key 應該存在於 pipeline。
- Software Composition Analysis (SCA) 不只看漏洞；license、transitive dependency、abandoned package 與 package provenance 都要納入。
- `Shift-left` 只代表提早，但 pipeline 的 preventive control、review gate、audit 與 incident response 仍都需要。

## 5. 逐 Learning Path 備課指南

### M01 - Development for Enterprise DevOps

**學習目標**

- 解釋 DevOps transformation 的 people / process / tool 維度。
- 使用 Azure Boards 或 GitHub Projects 管理 work item、iteration 與 cross-team visibility。
- 設計 branch strategy、PR policy、inner source 與 repository ownership。

**講解重點**

1. 從 **work item 到 deployment evidence** 畫出端到端 traceability。
2. 比較 GitHub Flow、release branch、trunk-based development 與 short-lived feature branch。
3. PR 是 collaboration contract，不只是 merge button。
4. Inner source 的重點是 discoverability、contribution model、maintainer ownership、secure defaults。
5. Technical debt 要連結到 team capacity、quality gates 與 backlog，而非只列問題。

**Demo / Lab**

- 選 1 個 Azure Boards 或 GitHub Projects exercise 建立 Epic / Feature / User Story / Task。
- 示範 branch policy：required reviewer、build validation、work item linking、comment resolution。
- 使用 `mslearn-devops/basic` 的 board / repo / pull request 練習；時間不足時以 live demo 取代完整 Lab。

**常見問題 / 坑**

- 學員把 `git merge --squash`、`rebase and fast-forward` 與 merge commit 當成權限問題；需先釐清 history semantics。
- GitHub 與 Azure DevOps 的 work item terminology 不完全相同，投影片可接受，但實作時要用畫面內名詞。
- Branch policy 不等同程式品質；policy 需要搭配 tests / checks / review。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-work-git-for-enterprise-devops/)
- [Manage Git branches](https://learn.microsoft.com/en-us/training/modules/manage-git-branches-workflows/)
- [Collaborate with pull requests](https://learn.microsoft.com/en-us/training/modules/collaborate-pull-requests-azure-repos/)

---

### M02 - Implement CI with Azure Pipelines and GitHub Actions

**學習目標**

- 設計 agent / runner topology、parallelism、pool、capability 與 network access。
- 建立 YAML pipeline、trigger、concurrency、cache、artifact、reusable component。
- 比較 Azure Pipelines 與 GitHub Actions 的 CI / container build strategy。

**講解重點**

1. Build pipeline 產出 immutable artifact，而不是 deployment script 每次重新 build。
2. Pipeline 需要控制 concurrency、job dependency、condition、timeout、retry、cache invalidation。
3. Microsoft-hosted 適合標準化與彈性；self-hosted 適合 private network、custom toolchain、license，但要負責 patching / maintenance / isolation。
4. Multi-repo checkout、template 與 reusable workflow 要同時講 permission 與 trust boundary。
5. Container build 要看 base image、layer cache、registry push、vulnerability scan、provenance。

**Demo / Lab**

- 從 PR validation pipeline → branch CI → artifact publish 示範。
- 選 Azure Pipelines 或 GitHub Actions 做同一個 ASP.NET / container workflow，讓學員比較 YAML 結構。
- `mslearn-devops/intermediate/04-07` 最適合對應本模組。

**常見問題 / 坑**

- 新 Azure DevOps organization 若沒有可用的 Microsoft-hosted parallel job，先依 [Configure and pay for parallel jobs](https://learn.microsoft.com/en-us/azure/devops/pipelines/licensing/concurrent-jobs?view=azure-devops#how-do-i-enable-the-free-tier-of-parallel-jobs) 設定 organization billing 並連結有效 Azure subscription。完成後免費額度會自動套用；到 **Organization settings > Pipelines > Parallel jobs** 確認，不要把 503 / no agent 誤判為 YAML bug。
- `variables`、`parameters`、`runtime expression` 位置不同；$()、${{ }}、$[] 各自時機要分開教。
- `self-hosted agent` 是高風險執行環境，不要在 long-lived machine 混跑不受信任 PR 與 production deployment。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-implement-ci-azure-pipelines-github-actions/)
- [Azure Pipelines YAML schema](https://learn.microsoft.com/en-us/azure/devops/pipelines/yaml-schema/?view=azure-pipelines)
- [Workflow syntax for GitHub Actions](https://docs.github.com/en/actions/reference/workflows-and-actions/workflow-syntax)

---

### M03 - Design and implement a release strategy

**學習目標**

- 建立 release pipeline、deployment jobs、environments 與 reusable templates。
- 使用 checks、approvals、gates、testing、health inspection 控制 promotion。
- 區分 build validation 與 production readiness evidence。

**講解重點**

1. Artifact promotion 要保持同一 immutable binary / image / package，環境差異由 configuration 解決。
2. `approval` 是人為決策；`gate` 是從 monitoring / test / work item / service state 收集機器訊號。
3. Environment permissions、exclusive lock、branch control、template approval 是 deployment governance 的不同層。
4. Functional / integration / load test 要放在最能提早發現風險的位置，不只在 production 前。
5. Service hook / dashboard / health event 是 release strategy 的 feedback input。

**Demo / Lab**

- 把 Day 1 產出的 artifact 接到 Dev / Test / Prod environments。
- 在 Prod 前加入 approval + Kusto / test / policy gate。
- 使用 `mslearn-devops/advanced/03-04` 與 `intermediate/08`。

**常見問題 / 坑**

- 學員只設 manual approval，沒有定義誰在什麼 evidence 下該 approve / reject。
- Release job 的 rerun、post-deployment condition 與 failure handling 未測試。
- Template modularization 不是把 YAML 拆散到不可閱讀；抽象層要有明確 responsibility。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-design-implement-release-strategy/)
- [Environments](https://learn.microsoft.com/en-us/azure/devops/pipelines/process/environments?view=azure-devops)
- [Template types and usage](https://learn.microsoft.com/en-us/azure/devops/pipelines/process/templates?view=azure-devops)

---

### M04 - Implement a secure continuous deployment using Azure Pipelines

**學習目標**

- 設計 blue-green、canary、dark launch、A/B、ring / progressive exposure。
- 使用 feature flags、Azure App Configuration、Key Vault 管理 runtime behavior。
- 使用 managed identity / workload identity federation 取代長期秘密。

**講解重點**

1. Deployment pattern 與 feature release strategy 是互補，不是同一概念。
2. A/B testing 的核心是實驗與使用者結果，不只是把 10% traffic 切給 v2。
3. Canary 需要明確 SLI、observation window 與 rollback threshold。
4. Azure Key Vault 適合 secret / key / certificate；App Configuration 適合 setting / feature flag。
5. OIDC / managed identity 可降低 secret lifetime，但仍要做 least privilege、scope、auditing。

**Demo / Lab**

- 示範 App Service deployment slot + traffic routing，再連到 feature flag。
- 示範 Key Vault / App Configuration 與 workload identity federation 的 resource access flow。
- 使用 `mslearn-devops/advanced/05-06`；container deployment 可參考 `intermediate/07`。

**常見問題 / 坑**

- Deployment pattern 不會自動處理 incompatible database schema；需要 backward-compatible migration。
- Blue-green 兩套環境的資料層、TLS / DNS / cache / session state 仍可能成為切換失敗點。
- `App Configuration` 與 `Key Vault reference` 的角色不同，不要把兩者混成單一 secrets store。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-implement-secure-continuous-deployment/)
- [Safe deployment practices](https://learn.microsoft.com/en-us/devops/operate/safe-deployment-practices)
- [Configure OpenID Connect in Azure](https://docs.github.com/en/actions/how-tos/secure-your-work/security-harden-deployments/oidc-in-azure)

---

### M05 - Manage infrastructure as code using Azure and DSC

**學習目標**

- 使用 ARM / Bicep / CLI / PowerShell / Terraform 自動建立 Azure resources。
- 解釋 provisioning 與 configuration management 的責任邊界。
- 辨識 drift、idempotency、module boundary、state 與 secret handling。

**講解重點**

1. IaC 的價值是 repeatable + reviewable + policy-driven environment，不只是減少手動點擊。
2. ARM 是 Azure platform contract；Bicep 是 Azure-first authoring language；Terraform 是 stateful multi-provider engine。
3. Module / child template 要以 lifecycle、ownership、reuse 為邊界，不要只為了減少行數拆。
4. DSC / machine configuration 是 machine state 與 drift detection；它不取代 control-plane resource provisioning。
5. Plan / What-If / validation 是 review evidence，實際 `apply` 才是 state change，兩者授權不可混同。

**Demo / Lab**

- 比較 `DEMO/APP/infra/bicep/`、`az bicep build` 的 ARM JSON 與現行 `TERRAFORM/`，搭配 `what-if`。
- `legacy/DEMO/M07` 與 `legacy/TERRAFORM/` 僅供歷史對照；現行備援一律使用根目錄 `TERRAFORM/`。
- 使用 `mslearn-devops/intermediate/01`、`advanced/02`、`advanced/07`。

**常見問題 / 坑**

- Terraform `plan` 不保證 provider bug / quota / policy / regional capacity。
- Azure Automation Run As Account 自 2023-09-30 已退休，應使用 Managed Identity 並參考 [migration guide](https://learn.microsoft.com/en-us/azure/automation/migrate-run-as-accounts-managed-identity)。State Configuration 與 PowerShell Workflow 也要明確標示為 legacy-oriented topics，並帶入 Azure Machine Configuration 與現行工具。
- Bicep 的 role assignment / policy / identity 需要等前序 control-plane resource 穩定，不能只在語法層假設順序。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-manage-infrastructure-as-code-using-azure/)
- [What is Bicep?](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/overview)
- [Terraform on Azure](https://learn.microsoft.com/en-us/azure/developer/terraform/overview)

---

### M06 - Implement security and validate code bases for compliance

**學習目標**

- 建立 Secure DevOps / Shift-left security 的 pipeline strategy。
- 比較 code scanning、secret scanning、SCA、license governance。
- 設計 security monitoring、evidence、policy 與 remediation workflow。

**講解重點**

1. Code scanning 找程式弱點；secret scanning 找憑證；SCA 找 dependency / license / vulnerability；三者不能互相替代。
2. GitHub Advanced Security for GitHub / Azure DevOps 的可用性、license、configuration 與 UI 需開課前重查。
3. Dependabot alert / security update / version update 有不同目的。
4. Open-source use 需納入 license obligations、attribution、vulnerability SLA、package provenance、maintainer status。
5. Pipeline security 包括 runner / agent trust、token permissions、artifact provenance、service connection scope、audit log。

**Demo / Lab**

- 示範 secret scan alert、CodeQL / code scanning 結果、dependency alert、PR remediation。
- 使用 `mslearn-devops/agentic` 中的 security-analysis / Copilot code review exercises 時，清楚標示這是 Agentic extension，不是取代 hand-authored security controls。

**常見問題 / 坑**

- `GITHUB_TOKEN` / Azure DevOps system access token 權限若過寬，掃描工具不會自動修正。
- Finding severity 不等同 business priority；需考慮 exploitability、reachability、data sensitivity、deployment state。
- 不要貼真實 token、subscription ID、tenant ID、service principal、customer code 到 demo issue / PR。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-implement-security-validate-code-bases-compliance/)
- [GitHub Advanced Security](https://docs.github.com/en/get-started/learning-about-github/about-github-advanced-security)
- [Microsoft Defender for DevOps](https://learn.microsoft.com/en-us/azure/defender-for-cloud/defender-for-devops-introduction)

---

### M07 - Design and implement a dependency management strategy

**學習目標**

- 規劃 Azure Artifacts / GitHub Packages 的 package feed、scope、retention 與 promotion。
- 管理 upstream、views、access、package source、versioning。
- 建立 package supply-chain governance。

**講解重點**

1. Package feed 是 shared dependency boundary，要設 owner、retention、deletion recovery、access model。
2. Project-scoped feed 適合 project boundary；organization-scoped feed 適合共享平台元件。
3. Upstream sources 能代理 cache，但不能取代 vulnerability scan、allow-list、provenance 與 availability planning。
4. Feed views (`@Local` / `@Prerelease` / `@Release`) 可以表達 promotion lifecycle。
5. SemVer 的 breaking change 與 package consumer release cadence 要同步。

**Demo / Lab**

- 建 NuGet / universal package，publish 到 feed，再由 consumer pipeline restore。
- 演示 upstream source、view promotion、package badge、permissions。
- 使用 `mslearn-devops/intermediate/09`；`new-09-suggestion` 可當 Enterprise package scenario 參考。

**常見問題 / 坑**

- 不要把 `latest` / floating version 當作 deterministic build strategy。
- Delete / overwrite immutable package 可能造成 supply-chain 與 rollback 問題。
- Azure Artifacts 與 GitHub Packages 的 authentication audience / credential path 不同，需分開講。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-design-implement-dependency-management-strategy/)
- [Azure Artifacts upstream sources](https://learn.microsoft.com/en-us/azure/devops/artifacts/concepts/upstream-sources?view=azure-devops)
- [Introduction to GitHub Packages](https://learn.microsoft.com/en-us/training/modules/introduction-github-packages/)

---

### M08 - Implement continuous feedback

**學習目標**

- 定義 telemetry、SLI / SLO、dashboard、alert、action group、knowledge-sharing flow。
- 使用 Azure Monitor / Application Insights / KQL 觀察使用量、failure、performance、dependency。
- 建立 blameless retrospective 與 continuous improvement。

**講解重點**

1. Telemetry 需回答：誰是使用者、critical user journey、expected behavior、failure budget、owner。
2. Dashboard 不是把所有 metric 貼上去；要服務 incident / product / capacity decision。
3. Alert 要有 action、owner、runbook、deduplication、threshold，否則只會增加 alert fatigue。
4. Application Insights、Azure Load Testing、Log Analytics、Managed Grafana 各有不同用途。
5. Blameless retrospective 聚焦 system / process，不是找個人負責。

**Demo / Lab**

- 使用 `Log Analytics demo environment` 跑一段 KQL，再連到 Application Map / Live Metrics。
- 使用 `mslearn-devops/basic/03`、`advanced/08`；SRE / observe exercises 可當進階視角。
- 課尾建立一張 feedback-loop 圖：Detect → Triage → Mitigate → Learn → Improve → Prioritize。

**常見問題 / 坑**

- Sampling、ingestion delay、workspace retention、query time range 會影響觀察結果。
- Dashboard / alert 若沒有 action owner，incident 後只會留存無用資料。
- KQL 示範先求「可回答一個營運問題」，不要只背語法。

**重要連結**

- [Learning Path](https://learn.microsoft.com/en-us/training/paths/az-400-implement-continuous-feedback/)
- [Application Insights](https://learn.microsoft.com/en-us/azure/azure-monitor/app/app-insights-overview)
- [Kusto Query Language](https://learn.microsoft.com/en-us/kusto/query/?view=azure-data-explorer&preserve-view=true)

## 6. 預期學員問題 Q&A

### Q1. AZ-400 要在 2027-02-01 前考完嗎？

是。Microsoft 官方目前公告 [DevOps Engineer Expert、相關 Exam AZ-400 與 renewal assessments](https://learn.microsoft.com/en-us/credentials/certifications/devops-engineer/) 於 2027-02-01 退休。若學員的目標是目前這張憑證，請在退休日前完成所有要求；若目標是長期技能養成，仍可學 AZ-400 內容，但要另外追蹤新憑證公告。

### Q2. AZ-204 已退休，那 AZ-400 的前置認證要怎麼規劃？

不要再建議尚未取得 AZ-204 的學員把它當成新的考試目標。官方 [Azure Developer Associate](https://learn.microsoft.com/en-us/credentials/certifications/azure-developer/) 已退休；已持有者的狀態請以個人 Learn profile 與有效期限為準。目前仍應先確認 [DevOps Engineer Expert prerequisite](https://learn.microsoft.com/en-us/credentials/certifications/devops-engineer/) 中 AZ-104 是否為班級學員可執行且時程允許的路徑，並持續追蹤 Microsoft 的替代認證公告。

### Q3. Microsoft 以後是不是全部改用 GitHub，Azure DevOps 要淘汰了？

不是。GitHub 與 Azure DevOps 有不同的 adoption context 與整合模式。AZ-400 的現行內容同時涵蓋兩者，重點是設計 integration、identity、branch policy、pipeline、artifact、security 與 feedback loop。

### Q4. Azure DevOps no hosted parallelism 怎麼辦？

私人專案若尚未看到 Microsoft-hosted free tier，先確認組織 billing 已連結有效的 Azure subscription；完成後免費額度會自動套用。到 **Organization settings > Pipelines > Parallel jobs** 確認配額即可，操作依 [Configure and pay for parallel jobs](https://learn.microsoft.com/en-us/azure/devops/pipelines/licensing/concurrent-jobs?view=azure-devops#how-do-i-enable-the-free-tier-of-parallel-jobs)。新公開專案不再是備援方案，可改用已授權的 self-hosted agent 或已有配額的組織，但不能未經授權修改他人 organization policy。

<!--
Legacy request process retained for existing organizations: https://aka.ms/azpipelines-parallelism-request
-->

### Q5. Azure DevOps Demo Generator 不能用了怎麼辦？

官方已將 Demo Generator 標為 discontinued。現行建議是用手動 project setup、[Azure DevOps CLI](https://learn.microsoft.com/en-us/azure/devops/cli/?view=azure-devops)、REST API 或既有 sample repository。課前不要再假設舊模板能建立完整 project。

### Q6. Self-hosted agent / runner 能不能直接跑在講師機器上？

不建議讓未知或學員 PR 直接執行在有敏感身分、VPN 或內部資源存取的 long-lived workstation。應使用隔離 VM / container、ephemeral agent、最小權限、patch / image policy 與 network restriction。

## 7. 課前準備清單（開課前 1-2 天）

### 7.1 官方內容

- [ ] 重新開啟 [AZ-400T00-A](https://learn.microsoft.com/en-us/training/courses/az-400t00) 的課程頁，確認 8 個 Learning Paths 與文字內容沒有再改版。
- [ ] 重新查 [Exam AZ-400](https://learn.microsoft.com/en-us/credentials/certifications/exams/az-400/) 與 [Credential retirement](https://learn.microsoft.com/en-us/credentials/support/credential-retirement)。
- [ ] 確認 APL-2001 / `Implement security through a pipeline using Azure DevOps` 仍公開可用。
- [ ] 依 `README.md` 重新跑 `link_check.py`，逐筆檢查輸出，不只看 process exit code。

### 7.2 Lab 與帳號

- [ ] 確認 Skillable ESI Labs 登入與班級 training key，不要把新 key 寫進公開 issue comment 或 file。
- [ ] 開啟 [mslearn-devops](https://microsoftlearning.github.io/mslearn-devops/)，逐一確認本班要用的 exercises。
- [ ] 驗證 Azure DevOps organization、parallel job、GitHub organization / repository、PAT / OAuth / SSO、service connection / OIDC。
- [ ] 為每個 Lab 準備故障備案：live demo、預先建立 resource、或示範截圖；不要直接照舊 Lab 的 Demo Generator 步驟。
- [ ] 任何 Azure deployment 都先取得本次班級使用的 subscription / resource group 邊界與明確授權。

### 7.3 Demo / repository

- [ ] `DEMO/APP/scripts/Generate-DemoData.ps1` 會對真實端點送請求與建立訂單，不能當靜態測試執行。
- [ ] 現行 `TERRAFORM/` 是 Northwind OrderOps 備援環境；`legacy/DEMO/TestifyZeroDowntime.ps1` 與舊 AzureRM/Pulumi 內容只供歷史參考。
- [ ] `legacy/PULUMI/` 是獨立 `netcoreapp3.1` demo，不是 Web UI；不是目前 Demo 驗證範圍。
- [ ] 不要在公開 repository 的 issue、PR、comment、README 或 teaching guide 放真實 tenant / subscription ID、token、password、實際 key。

### 7.4 文件與學員溝通

- [ ] 保留 `Date`、`Course ID`、survey、training key、Course Info 與個人 Whiteboard / OneNotes 資產不被誤改。
- [ ] 在開課前清楚說明目前 `README.md` 的 8 LP 結構，以及舊 Lab 檔案的 historical module numbering。
- [ ] 將 Exam / Certification 退休日期放在開場提醒，不在課尾才告知。

## 8. 講師小技巧

- **先畫 end-to-end pipeline，再進入 YAML**：Work Item → branch → PR → CI artifact → security / test → environment → deployment → monitor → feedback。
- **每個 pattern 都問三件事**：信任邊界在哪裡？失敗如何偵測？如何 rollback / recover？
- **Live demo 有兩段安全點**：先 demo `plan` / YAML / dry run，再只在明確授權下執行 state-changing apply / pipeline production deploy。
- **對比要有決策條件**：不要只說 `A vs B` 誰比較新，明確講 team model、security boundary、cost、supportability、operability。
- **時間不足時保留核心流程**：少做一個完整 Lab，也不要犧牲 identity、artifact immutability、rollback 與 observability。
- **課後更新**：若發現新的官方 Lab、產品退休或 URL 變更，先更新 `README.md` 的單一 URL ledger 與本指南，不要在多個檔案留下不同版本。

## 9. 參考

- [AZ-400T00-A Course](https://learn.microsoft.com/en-us/training/courses/az-400t00)
- [MicrosoftLearning/mslearn-devops](https://github.com/MicrosoftLearning/mslearn-devops)
- [Current DevOps Lab index](https://microsoftlearning.github.io/mslearn-devops/)
- [AZ-400 official YouTube playlist](https://aka.ms/AZ-400onYouTube)
- [Exam AZ-400](https://learn.microsoft.com/en-us/credentials/certifications/exams/az-400/)
- [AZ-400 Study Guide](https://learn.microsoft.com/en-us/credentials/certifications/resources/study-guides/az-400)
- [DevOps Engineer Expert certification](https://learn.microsoft.com/en-us/credentials/certifications/devops-engineer/)
- [Credential retirement](https://learn.microsoft.com/en-us/credentials/support/credential-retirement)
- [Implement security through a pipeline using Azure DevOps](https://learn.microsoft.com/en-us/credentials/applied-skills/implement-security-through-pipeline-using-devops/)
