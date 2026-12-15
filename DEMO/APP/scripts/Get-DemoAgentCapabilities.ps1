#Requires -Version 7.0
<#
.SYNOPSIS
  Read a small allowlist of the selected self-hosted agent's registered capabilities.
.DESCRIPTION
  The job token needs agent-pool View permissions. Never print the complete capability
  dictionaries: system capabilities can contain environment values.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$CollectionUrl,

    [Parameter(Mandatory = $true)]
    [string]$PoolName,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9]+$')]
    [string]$AgentId
)

$ErrorActionPreference = 'Stop'
$collection = $null
if (-not [Uri]::TryCreate($CollectionUrl, [UriKind]::Absolute, [ref]$collection) -or
    $collection.Scheme -ne 'https' -or [string]::IsNullOrWhiteSpace($env:SYSTEM_ACCESSTOKEN)) {
    throw 'An HTTPS collection URL and the job authorization token are required.'
}
$base = $collection.AbsoluteUri.TrimEnd('/')
$name = [Uri]::EscapeDataString($PoolName)
$headers = @{ Authorization = "Bearer $env:SYSTEM_ACCESSTOKEN" }
$pools = Invoke-RestMethod -Uri "$base/_apis/distributedtask/pools?poolName=$name&api-version=7.1" -Headers $headers
$matches = @($pools.value | Where-Object { $_.name -ieq $PoolName -and [string]$_.id -match '^[0-9]+$' })
if ($matches.Count -ne 1) { throw 'The selected agent pool was not found uniquely.' }
$poolId = $matches[0].id
$agent = Invoke-RestMethod -Uri "$base/_apis/distributedtask/pools/$poolId/agents/${AgentId}?includeCapabilities=true&api-version=7.1" -Headers $headers

function Get-CapabilityValue([string]$Name) {
    foreach ($bag in @($agent.userCapabilities, $agent.systemCapabilities)) {
        if ($null -ne $bag -and $null -ne $bag.PSObject.Properties[$Name]) {
            return [string]$bag.PSObject.Properties[$Name].Value
        }
    }
    return ''
}

$os = Get-CapabilityValue 'Agent.OS'
$carrier = Get-CapabilityValue 'OS_CARRIER'
$docker = Get-CapabilityValue 'DOCKER_DAEMON'
if ($os -notin @('Linux', 'Windows_NT', 'Darwin')) { $os = '<unavailable>' }
if ($carrier -notin @('Linux', 'WindowsSandbox')) { $carrier = '<unavailable>' }
if ($docker -notin @('true', 'false')) { $docker = '<unavailable>' }

[pscustomobject]@{
    AgentOS = $os
    Carrier = $carrier
    DockerDaemon = $docker
}
