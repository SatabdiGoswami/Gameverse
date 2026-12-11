$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
. (Join-Path $PSScriptRoot 'Use-LocalEnvironment.ps1')
$base = "http://127.0.0.1:$($localConfig.API_PORT)"
$name = 'recovery_' + [Guid]::NewGuid().ToString('N').Substring(0, 12)
$password = [Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')
$session = Invoke-RestMethod "$base/api/auth/register" -Method Post -ContentType 'application/json' -Body (@{
    username = $name; email = "$name@example.test"; password = $password
} | ConvertTo-Json)
$userId = [Guid]$session.user.id
$headers = @{ Authorization = "Bearer $($session.token)" }
try {
    $room = Invoke-RestMethod "$base/api/rooms/" -Headers $headers -Method Post -ContentType 'application/json' -Body '{"categoryId":null,"questionCount":3,"secondsPerQuestion":20}'
    $path = "$base/api/rooms/$($room.code)"
    $null = Invoke-RestMethod "$path/start" -Headers $headers -Method Post
    $before = Invoke-RestMethod "$path/answer" -Headers $headers -Method Post -ContentType 'application/json' -Body '{"round":0,"optionIndex":0}'
    docker compose restart api
    if ($LASTEXITCODE -ne 0) { throw 'API restart failed.' }
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        try {
            $health = Invoke-RestMethod "$base/ready" -TimeoutSec 2
            if ($health.status -eq 'ready') { $ready = $true; break }
        } catch {
            if ($i -eq 29) { Write-Warning $_.Exception.Message }
        }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw 'API did not recover within 30 seconds.' }
    $after = Invoke-RestMethod $path -Headers $headers
    if ($after.code -ne $before.code -or $after.round -ne 0 -or $after.selectedOption -ne 0 -or $after.players.Count -ne 1) {
        throw 'Persisted room membership or answer did not survive restart.'
    }
    if ($after.status -notin @('Question','Reveal')) { throw "Unexpected recovery state: $($after.status)" }
    Write-Host "PASS: room $($room.code), player membership, locked answer and JWT survived an actual API container restart."
} finally {
    # Only the synthetic user created by this invocation and their private room are removed.
    @"
BEGIN;
DELETE FROM "Rooms" WHERE "HostId" = '$userId';
DELETE FROM "Users" WHERE "Id" = '$userId' AND "Email" = '$name@example.test';
COMMIT;
"@ | docker compose exec -T db psql -U gameverse -d gameverse -v ON_ERROR_STOP=1
    if ($LASTEXITCODE -ne 0) { throw "Recovery-test cleanup failed for user $userId." }
}
