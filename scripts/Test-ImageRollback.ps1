param([Parameter(Mandatory = $true)][string]$KnownGoodImage)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
. (Join-Path $PSScriptRoot 'Use-LocalEnvironment.ps1')
$base = "http://127.0.0.1:$($localConfig.API_PORT)"
$browserBase = "http://127.0.0.1:$($localConfig.FRONTEND_PORT)"
$container = docker compose ps -q api
if ($LASTEXITCODE -ne 0 -or -not $container) { throw 'Start the candidate API before testing rollback.' }
$candidate = docker inspect $container --format '{{.Image}}'
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve candidate image.' }
$baseline = docker image inspect $KnownGoodImage --format '{{.Id}}'
if ($LASTEXITCODE -ne 0) { throw 'Known-good image must already exist locally.' }
if ($candidate -eq $baseline) { throw 'Candidate and baseline must be distinct images.' }
$previousImage = $env:GAMEVERSE_API_IMAGE
$userId = $null

function Select-Image([string]$image) {
    $env:GAMEVERSE_API_IMAGE = $image
    docker compose up -d --no-deps --no-build api
    if ($LASTEXITCODE -ne 0) { throw "Could not select API image $image" }
    for ($i = 0; $i -lt 40; $i++) {
        try {
            if ((Invoke-RestMethod "$base/ready" -TimeoutSec 2).status -eq 'ready') {
                $id = docker compose ps -q api
                $actual = docker inspect $id --format '{{.Image}}'
                if ($LASTEXITCODE -ne 0 -or $actual -ne $image) { throw 'Runtime image does not match the requested identity.' }
                $null = Invoke-RestMethod "$browserBase/api/categories" -TimeoutSec 2
                return
            }
        } catch {
            if ($i -eq 39) { throw }
        }
        Start-Sleep -Seconds 1
    }
    throw 'Selected image did not become ready.'
}

function Read-StoredGame {
    & (Join-Path $PSScriptRoot 'Get-LocalGameState.ps1') -UserId $userId
}

try {
    $name = 'rollback_' + [Guid]::NewGuid().ToString('N').Substring(0, 12)
    $session = Invoke-RestMethod "$base/api/auth/register" -Method Post -ContentType 'application/json' -Body (@{
        username = $name; email = "$name@example.test"; password = [Guid]::NewGuid().ToString('N')
    } | ConvertTo-Json)
    $userId = [Guid]$session.user.id
    $headers = @{ Authorization = "Bearer $($session.token)" }
    $room = Invoke-RestMethod "$base/api/rooms/" -Headers $headers -Method Post -ContentType 'application/json' -Body '{"categoryId":null,"questionCount":3,"secondsPerQuestion":15}'
    $path = "$base/api/rooms/$($room.code)"
    $null = Invoke-RestMethod "$path/start" -Headers $headers -Method Post
    $null = Invoke-RestMethod "$path/answer" -Headers $headers -Method Post -ContentType 'application/json' -Body '{"round":0,"optionIndex":0}'
    # A completed game is stable: timer transitions cannot invalidate the storage comparison.
    for ($i = 0; $i -lt 90; $i++) {
        $finished = Invoke-RestMethod $path -Headers $headers
        if ($finished.status -eq 'Finished') { break }
        Start-Sleep -Seconds 1
    }
    if ($finished.status -ne 'Finished') { throw 'Fixture game did not finish.' }
    $before = Read-StoredGame
    Select-Image $baseline
    $restored = Invoke-RestMethod $path -Headers $headers
    if ($restored.code -ne $room.code -or $restored.status -ne 'Finished' -or (Read-StoredGame) -ne $before) {
        throw 'Image rollback changed stored game state or lost session access.'
    }
    Write-Host "PASS: rolled back to $baseline; room, scores, submissions and JWT access retained."
    Select-Image $candidate
    $null = Invoke-RestMethod $path -Headers $headers
    if ((Read-StoredGame) -ne $before) { throw 'Returning to the candidate changed persisted game state.' }
    Write-Host "PASS: returned to candidate $candidate with the same stored game and working browser proxy. No database restore or migration was run."
} finally {
    try { Select-Image $candidate }
    finally {
        $env:GAMEVERSE_API_IMAGE = $previousImage
        if ($userId) {
            @"
BEGIN;
DELETE FROM "Rooms" WHERE "HostId" = '$userId';
DELETE FROM "Users" WHERE "Id" = '$userId' AND "Email" = '$name@example.test';
COMMIT;
"@ | docker compose exec -T db psql -U gameverse -d gameverse -v ON_ERROR_STOP=1
            if ($LASTEXITCODE -ne 0) { throw "Could not remove rollback fixture $userId" }
        }
    }
}
