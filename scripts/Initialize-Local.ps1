$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$envPath = Join-Path $root '.env'
if (Test-Path $envPath) {
    Write-Host '.env already exists; existing secrets were preserved.'
    exit 0
}
function New-Secret {
    $bytes = New-Object byte[] 48
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes)
}
$lines = @(
    "POSTGRES_PASSWORD=$(New-Secret)"
    "JWT_KEY=$(New-Secret)"
    "GRAFANA_PASSWORD=$(New-Secret)"
    'FRONTEND_PORT=8080'
    'API_PORT=5080'
    'POSTGRES_PORT=55432'
)
[System.IO.File]::WriteAllLines($envPath, $lines)
Write-Host 'Created .env with unique local secrets. Do not commit or share this file.'
