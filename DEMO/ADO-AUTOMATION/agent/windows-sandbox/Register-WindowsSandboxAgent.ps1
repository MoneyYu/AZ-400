#Requires -Version 5.1

[CmdletBinding()]
param(
    [string]$Organization = $env:AZP_URL,
    [string]$Pool = $(if ($env:AZP_POOL) { $env:AZP_POOL } else { 'AZ400-SelfHosted-Sandbox' }),
    [string]$AgentName = $(if ($env:AZP_AGENT_NAME) { $env:AZP_AGENT_NAME } else { "az400-windows-sandbox-$env:COMPUTERNAME" }),
    [string]$PatEnvVar = 'AZP_TOKEN'
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$root = Join-Path $env:ProgramData 'AZ400-Agent'
$tools = Join-Path $root 'tools'
$downloads = Join-Path $root 'downloads'
$null = New-Item -ItemType Directory -Force -Path $tools, $downloads

if ([string]::IsNullOrWhiteSpace($Organization)) {
    $Organization = Read-Host 'Azure DevOps organization URL'
}
if ([string]::IsNullOrWhiteSpace($Organization)) {
    throw 'An Azure DevOps organization URL is required.'
}

$tokenValue = [Environment]::GetEnvironmentVariable($PatEnvVar, 'Process')
if ([string]::IsNullOrWhiteSpace($tokenValue)) {
    $secureToken = Read-Host 'Agent Pools PAT' -AsSecureString
    $tokenValue = [Net.NetworkCredential]::new('', $secureToken).Password
}
if ([string]::IsNullOrWhiteSpace($tokenValue)) {
    throw 'An Agent Pools PAT is required.'
}
$TOKEN = $tokenValue
$tokenValue = $null

$pwshCommand = Get-Command pwsh.exe -ErrorAction SilentlyContinue
if ($null -eq $pwshCommand) {
    $pwshDir = Join-Path $tools 'pwsh'
    $pwshExe = Join-Path $pwshDir 'pwsh.exe'
    if (-not (Test-Path -LiteralPath $pwshExe)) {
        $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/PowerShell/PowerShell/releases/latest'
        $asset = $release.assets | Where-Object name -Match '^PowerShell-[0-9.]+-win-x64\.zip$' | Select-Object -First 1
        if ($null -eq $asset) {
            throw 'Could not find the PowerShell 7 Windows x64 ZIP release.'
        }
        $archive = Join-Path $downloads $asset.name
        Invoke-WebRequest -UseBasicParsing -Uri $asset.browser_download_url -OutFile $archive
        $null = New-Item -ItemType Directory -Force -Path $pwshDir
        Expand-Archive -LiteralPath $archive -DestinationPath $pwshDir -Force
    }
    $env:PATH = "$pwshDir;$env:PATH"
    $pwshExe = Join-Path $pwshDir 'pwsh.exe'
}
else {
    $pwshExe = $pwshCommand.Source
}

$dotnetDir = Join-Path $tools 'dotnet'
$dotnetExe = Join-Path $dotnetDir 'dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnetExe)) {
    $dotnetInstall = Join-Path $downloads 'dotnet-install.ps1'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $dotnetInstall
    & $dotnetInstall -Channel '10.0' -InstallDir $dotnetDir -NoPath
    if (-not (Test-Path -LiteralPath $dotnetExe)) {
        throw 'The .NET 10 SDK bootstrap did not create dotnet.exe.'
    }
}
$env:DOTNET_ROOT = $dotnetDir
$env:PATH = "$dotnetDir;$env:PATH"
if (-not (& $dotnetExe --list-sdks | Select-String -Pattern '^10\.')) {
    throw 'The .NET 10 SDK was not installed.'
}
& $pwshExe -NoLogo -NoProfile -Command '$PSVersionTable.PSVersion | Out-Null'
if ($LASTEXITCODE -ne 0) {
    throw "PowerShell 7 bootstrap failed with exit code $LASTEXITCODE."
}

$agentDir = Join-Path $root 'agent'
if (-not (Test-Path -LiteralPath (Join-Path $agentDir 'config.cmd'))) {
    $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/microsoft/azure-pipelines-agent/releases/latest'
    $version = [string]$release.tag_name
    $version = $version.TrimStart('v')
    $archive = Join-Path $downloads "vsts-agent-win-x64-$version.zip"
    Invoke-WebRequest -UseBasicParsing `
        -Uri "https://download.agent.dev.azure.com/agent/$version/vsts-agent-win-x64-$version.zip" `
        -OutFile $archive
    $null = New-Item -ItemType Directory -Force -Path $agentDir
    Expand-Archive -LiteralPath $archive -DestinationPath $agentDir -Force
}

$env:AZ400_SANDBOX = 'true'
$env:OS_CARRIER = 'WindowsSandbox'
$env:VSO_AGENT_IGNORE = 'AZP_TOKEN,AZP_TOKEN_FILE,VSTS_AGENT_INPUT_TOKEN'
Remove-Item Env:\AZP_TOKEN -ErrorAction SilentlyContinue
Remove-Item Env:\AZP_TOKEN_FILE -ErrorAction SilentlyContinue
if ($PatEnvVar -ne 'AZP_TOKEN' -and $PatEnvVar -ne 'AZP_TOKEN_FILE') {
    Remove-Item "Env:\$PatEnvVar" -ErrorAction SilentlyContinue
}

Push-Location $agentDir
$configured = $false
try {
    $env:VSTS_AGENT_INPUT_TOKEN = $TOKEN
    try {
        & .\config.cmd --unattended `
            --url $Organization `
            --auth pat `
            --pool $Pool `
            --agent $AgentName `
            --replace `
            --work _work
        $configurationExitCode = $LASTEXITCODE
    }
    finally {
        Remove-Item Env:\VSTS_AGENT_INPUT_TOKEN -ErrorAction SilentlyContinue
    }
    if ($configurationExitCode -ne 0) {
        throw "Azure Pipelines agent registration failed with exit code $configurationExitCode."
    }
    $configured = $true
    & .\run.cmd
    if ($LASTEXITCODE -ne 0) {
        throw "Azure Pipelines agent failed with exit code $LASTEXITCODE."
    }
}
finally {
    if ($configured) {
        $env:VSTS_AGENT_INPUT_TOKEN = $TOKEN
        try {
            & .\config.cmd remove --unattended --auth pat 2>$null
        }
        finally {
            Remove-Item Env:\VSTS_AGENT_INPUT_TOKEN -ErrorAction SilentlyContinue
        }
    }
    $TOKEN = $null
    Pop-Location
}
