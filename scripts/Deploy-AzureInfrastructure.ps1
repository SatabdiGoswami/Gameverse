[CmdletBinding()]
param(
    [Parameter(Mandatory)][guid]$SubscriptionId,
    [Parameter(Mandatory)][string]$ResourceGroup,
    [ValidateSet('Validate', 'WhatIf', 'Create')][string]$Mode = 'Validate'
)
$ErrorActionPreference = 'Stop'
Get-Command az -ErrorAction Stop | Out-Null
$root = Split-Path $PSScriptRoot -Parent
if ($env:AZURE_OPERATOR_OBJECT_ID -notmatch '^[0-9a-fA-F-]{36}$') {
    throw 'Set AZURE_OPERATOR_OBJECT_ID to your Entra user object ID.'
}
$cidr = $env:AZURE_OPERATOR_CIDR
if ($cidr -notmatch '^(\d{1,3}\.){3}\d{1,3}/(2[4-9]|3[0-2])$' -or
    @($cidr.Split('/')[0].Split('.') | Where-Object { [int]$_ -gt 255 }).Count -gt 0) {
    throw 'Set AZURE_OPERATOR_CIDR to your public IPv4 /32 (or an approved /24 through /31 network).'
}
foreach ($name in @('GAMEVERSE_DATABASE_PASSWORD', 'GAMEVERSE_JWT_KEY')) {
    $value = [Environment]::GetEnvironmentVariable($name)
    if ([string]::IsNullOrWhiteSpace($value) -or [Text.Encoding]::UTF8.GetByteCount($value) -lt 32) {
        throw "$name must contain at least 32 bytes. Supply it securely; never put secrets in command arguments or Git."
    }
}
$arguments = @(
    'deployment', 'group'
    @{ Validate = 'validate'; WhatIf = 'what-if'; Create = 'create' }[$Mode]
    '--subscription', $SubscriptionId.ToString()
    '--resource-group', $ResourceGroup
    '--name', 'gameverse-infra'
    '--parameters', (Join-Path $root 'deploy\azure\main.bicepparam')
    '--only-show-errors'
)
if ($Mode -eq 'WhatIf') {
    $arguments += @('--result-format', 'ResourceIdOnly')
} else {
    $arguments += @('--output', 'none')
}
& az @arguments
if ($LASTEXITCODE -ne 0) { throw "Azure infrastructure $Mode failed. Resolve the Azure error before continuing." }
Write-Host "Infrastructure $Mode completed. No application deployment was performed."
