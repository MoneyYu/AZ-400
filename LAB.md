---
image: https://images.credly.com/size/110x110/images/c3ab66f8-5d59-4afa-a6c2-0ba30a1989ca/CERT-Expert-DevOps-Engineer-600x600.png
tags: AZ-400, Lab
GA: UA-117096964-1
---

# AZ-400 Labs

## Links
[Current DevOps Lab index](https://microsoftlearning.github.io/mslearn-devops/)

[Current DevOps Lab files](https://github.com/MicrosoftLearning/mslearn-devops/archive/refs/heads/main.zip)

[Legacy azuredevopslabs.com](https://azuredevopslabs.com/)

[LODS](https://aka.ms/tsfblabs)

<!--
[AZ-400 Lab List (retired short link)](http://aka.ms/az400labs)
-->

## LAB Url
The current lab source is the `MicrosoftLearning/mslearn-devops` index above. Follow the **Before you start** section in each current exercise.

The `azuredevopslabs.com` links below are retained as historical references and use the older module numbering.

<!--
[Azure DevOps Demo Generator (retired)](https://azuredevopsdemogenerator.azurewebsites.net/environment/createproject)
-->

[Legacy Prerequisites](https://www.azuredevopslabs.com/labs/azuredevops/prereq/)

## Labs
### Azure Boards
[M01: Agile Planning and Portfolio Management with Azure Boards](https://www.azuredevopslabs.com/labs/azuredevops/agile/)

[M01: GitHub integration with Azure Boards](https://www.azuredevopslabs.com/labs/vstsextend/github-azureboards/)

### Azure Repos
[M02: Version Controlling with Git in Azure Repos](https://www.azuredevopslabs.com/labs/azuredevops/git/)

[M04: Working with Pull Requests in Visual Studio Code and Azure DevOps](https://azuredevopslabs.com/labs/azuredevops/pullrequests/)

### Azure Pipeline CI
[M05: Enabling Continuous Integration with Azure Pipelines (CLASSIC)](https://www.azuredevopslabs.com/labs/azuredevops/continuousintegration/)
[M05: Integrate Your GitHub with Azure Pipelines (YAML)](https://www.azuredevopslabs.com/labs/azuredevops/github-integration/)

[M07: Managing Technical Debt with Azure DevOps and SonarCloud](https://www.azuredevopslabs.com/labs/azuredevops/sonarcloud/)

[M07: Managing Open-Source Security and License (sic) with WhiteSource](https://www.azuredevopslabs.com/labs/vstsextend/WhiteSource/)

[M07: Using secrets from Azure Key Vault in a pipeline](https://www.azuredevopslabs.com/labs/vstsextend/azurekeyvault/)

<!--
[M08: Implementing GitHub Actions by using DevOps Starter (retired lab page)](https://microsoftlearning.github.io/AZ400-DesigningandImplementingMicrosoftDevOpsSolutions/Instructions/Labs/AZ400_M08_Implementing_GitHub_Actions_by_using_DevOps_Starter.html)
-->

[M08: GitHub integration with Azure Pipelines](https://www.azuredevopslabs.com/labs/vstsextend/github-azurepipelines/)

### Azure Pipeline CD
[M11: Configuring CI/CD Pipelines as Code with YAML in Azure DevOps](https://www.azuredevopslabs.com/labs/azuredevops/yaml/)

[M10: Setting up a CI/CD pipeline for Azure Functions](https://azuredevopslabs.com//labs/vstsextend/azurefunctions/)

[M05: Configuring a CD pipeline for your Jenkins CI](https://www.azuredevopslabs.com/labs/vstsextend/jenkins/)

[M11: Controlling Deployments using Release Gates](https://www.azuredevopslabs.com/labs/vstsextend/releasegates/)
> Q: TF401243: The query does not exist, or you do not have permission to read it.
> 
> A: Manually granted "ReleaseGate build service" read access to the query

[M15: Deploying a Dockerized Java App to Azure Web App for Containers](https://azuredevopslabs.com/labs/vstsextend/dockerjava/)

[M15: Deploy existing .NET apps as Windows containers (Modernizing .NET apps)](https://www.azuredevopslabs.com/labs/vstsextend/aspnetmodernize/)

[M16: Deploying a Multi-Container Application to Azure Kubernetes Services](https://www.azuredevopslabs.com/labs/vstsextend/kubernetes/)
> Q: az role assignment create --assignee $CLIENT_ID --role acrpull --scope $ACR_ID
> A Cloud Shell credential problem occurred.
> AzureResponseError: Failed to connect to MSI. Please make sure MSI is configured correctly.
> 
> A: Reboot the cloud shell

[M12: Feature Flag Management with LaunchDarkly and Azure DevOps](https://www.azuredevopslabs.com/labs/vstsextend/launchdarkly/)

### Test And Feedback
<!--
[M11: Automating Selenium Tests in Azure Pipelines (retired lab page)](https://www.azuredevopslabs.com/labs/vstsextend/Selenium/)
> Q: Unable to find the location of Dac Framework (SqlPackage.exe) from registry on machine.
>
> A: Install the DaC formework
> https://stackoverflow.com/a/65133048
-->

[M11: Exploratory Testing with Azure Test Plans](https://www.azuredevopslabs.com/labs/azuredevops/exploratorytesting/)

[M11: Test Planning and Management with Azure Test Plans](https://www.azuredevopslabs.com/labs/azuredevops/testmanagement/)

### Package
[M04: Package Management with Azure Artifacts](https://www.azuredevopslabs.com/labs/azuredevops/packagemanagement/)

### Monitor
[M13: Monitoring Application Performance with Application Insights](https://azuredevopslabs.com/labs/azuredevops/appinsights/)
> Q: PartsUnlimited.DepValidation.modelproj
> 
> A: Ignore that project

<!--
[M19: Implement Security and Compliance in an Azure DevOps pipeline (retired lab page)](https://microsoftlearning.github.io/AZ400-DesigningandImplementingMicrosoftDevOpsSolutions/Instructions/Labs/AZ400_M19_Implement_Security_and_Compliance_in_an_Azure_DevOps_pipeline.html)
-->

### IaC
<!--
[M14: Azure Deployments using Resource Manager templates (retired lab page)](http://microsoft.github.io/PartsUnlimited/iac/200.2x-IaC-AZ-400T05AppInfra.html)
-->

[M17: Deploy App with Chef on Azure](http://microsoft.github.io/PartsUnlimitedMRP/iac/200.2x-IaC-DeployappwithChefonAzure.html)
[M17: Deploy App with Puppet on Azure](http://microsoft.github.io/PartsUnlimitedMRP/iac/200.2x-IaC-DeployappwithPuppetonAzure.html)
[M17: Automating Infrastructure Deployments in the Cloud with Ansible and Azure Pipelines](https://www.azuredevopslabs.com/labs/vstsextend/ansible/)
[M17: Automating infrastructure deployments in the Cloud with Terraform and Azure Pipelines](https://www.azuredevopslabs.com/labs/vstsextend/terraform/)

[Azure Bicep getting start](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/quickstart-create-bicep-use-visual-studio-code?tabs=CLI)

[DSC Lab](https://learn.microsoft.com/en-us/azure/automation/tutorial-configure-servers-desired-state)
[DSC 待選](https://github.com/autocloudarc/0026-azure-automation-plus-dsc-lab)


### Collaboration
[M19: Microsoft Teams with Azure DevOps Services (Collaborate, Communicate and Celebrate)](https://azuredevopslabs.com/labs/vsts/teams/)
> 免費版 Teams 不支援 Connector
> [Office 365 E3 Free Trail](https://www.microsoft.com/zh-tw/microsoft-365/enterprise/office-365-e3)

[M20: No Lab](https://dev.azure.com)