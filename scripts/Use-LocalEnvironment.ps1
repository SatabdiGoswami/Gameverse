$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$envPath = Join-Path $root '.env'
if (-not (Test-Path $envPath)) { throw 'Run scripts\Initialize-Local.ps1 first.' }
$localConfig = @{}
foreach ($line in Get-Content $envPath) {
    if ($line -match '^([A-Z_]+)=(.*)$') { $localConfig[$Matches[1]] = $Matches[2] }
}
$env:ConnectionStrings__GameVerse = "Host=127.0.0.1;Port=$($localConfig.POSTGRES_PORT);Database=gameverse;Username=gameverse;Password=$($localConfig.POSTGRES_PASSWORD)"
$env:Jwt__Key = $localConfig.JWT_KEY
$env:ASPNETCORE_URLS = "http://127.0.0.1:$($localConfig.API_PORT)"
[Environment]::SetEnvironmentVariable('Logging__LogLevel__Microsoft.EntityFrameworkCore', 'Warning', 'Process')
[Environment]::SetEnvironmentVariable('Logging__LogLevel__Microsoft.AspNetCore', 'Warning', 'Process')
