param([switch]$Monitoring)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
& (Join-Path $PSScriptRoot 'Initialize-Local.ps1')
if ($Monitoring) { docker compose --profile monitoring up --build -d }
else { docker compose up --build -d }
if ($LASTEXITCODE -ne 0) { throw 'Docker startup failed. Review the output above.' }
$ready = $false
$apiPort = ((Get-Content '.env' | Where-Object { $_ -match '^API_PORT=' }) -split '=', 2)[1]
$frontendPort = ((Get-Content '.env' | Where-Object { $_ -match '^FRONTEND_PORT=' }) -split '=', 2)[1]
for ($i = 0; $i -lt 40; $i++) {
    try {
        $response = Invoke-WebRequest "http://127.0.0.1:$apiPort/ready" -UseBasicParsing -TimeoutSec 3
        if ($response.StatusCode -eq 200) { $ready = $true; break }
    } catch {
        if ($i -eq 39) { Write-Warning $_.Exception.Message }
    }
    Start-Sleep -Seconds 2
}
if (-not $ready) { throw 'API did not become ready. Run docker compose logs api migrate db.' }
$front = Invoke-WebRequest "http://127.0.0.1:$frontendPort" -UseBasicParsing -TimeoutSec 10
if ($front.StatusCode -ne 200) { throw 'Frontend readiness check failed.' }
Write-Host "GameVerse is ready at http://localhost:$frontendPort"
Write-Host 'First run: docker compose run --rm migrate --seed-demo'
