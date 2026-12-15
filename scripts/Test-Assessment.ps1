$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
. (Join-Path $PSScriptRoot 'Use-LocalEnvironment.ps1')
Add-Type -AssemblyName System.Net.Http
$client = New-Object System.Net.Http.HttpClient
$client.BaseAddress = [Uri]"http://127.0.0.1:$($localConfig.API_PORT)"
$client.Timeout = [TimeSpan]::FromSeconds(10)
$userId = $null

function Send-Api([string]$path, [object]$body, [int]$expected) {
    $content = New-Object System.Net.Http.StringContent(($body | ConvertTo-Json -Compress), [Text.Encoding]::UTF8, 'application/json')
    $response = $null
    try {
        $response = $client.PostAsync($path, $content).GetAwaiter().GetResult()
        $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        if ([int]$response.StatusCode -ne $expected) { throw "Expected $expected from $path; got $([int]$response.StatusCode)." }
        $json = $text | ConvertFrom-Json
        if ($expected -ge 400 -and (-not $json.requestId -or -not $json.detail)) { throw 'Error must include detail and requestId.' }
        return $json
    } finally {
        $content.Dispose()
        if ($response) { $response.Dispose() }
    }
}

function Read-GameState {
    & (Join-Path $PSScriptRoot 'Get-LocalGameState.ps1') -UserId $userId
}

try {
    $name = 'evidence_' + [Guid]::NewGuid().ToString('N').Substring(0, 12)
    $session = Send-Api '/api/auth/register' @{ username = $name; email = "$name@example.test"; password = [Guid]::NewGuid().ToString('N') } 200
    $userId = [Guid]$session.user.id
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $session.token)
    $room = Send-Api '/api/rooms/' @{ questionCount = 3; secondsPerQuestion = 20 } 200
    $path = "/api/rooms/$($room.code)"
    $null = Send-Api "$path/start" $null 200
    $before = Read-GameState
    $hintText = $null
    foreach ($mode in @('success', 'validation', 'timeout')) {
        $hint = Send-Api "$path/hint" @{ round = 0; mode = $mode } 200
        if ($hint.fallback -ne ($mode -ne 'success') -or -not $hint.requestId) { throw "Incorrect $mode hint result." }
        if ($hintText -and $hint.text -ne $hintText) { throw 'Fallback changed the clue.' }
        $hintText = $hint.text
        if ((Read-GameState) -ne $before) { throw "Hint mode $mode changed storage." }
        Write-Host "PASS: $mode hint; fallback=$($hint.fallback); unchanged database; requestId=$($hint.requestId)"
    }
    $null = Send-Api "$path/answer" @{ round = 0; optionIndex = 0 } 200
    $locked = Read-GameState
    $rejected = Send-Api "$path/answer" @{ round = 0; optionIndex = 1 } 409
    if ((Read-GameState) -ne $locked) { throw 'Rejected duplicate answer changed storage.' }
    $requestId = $rejected.requestId
    Write-Host "PASS: duplicate answer rejected with 409; unchanged database; requestId=$requestId"
    $logs = docker compose logs --since 2m api
    if ($LASTEXITCODE -ne 0 -or -not ($logs | Select-String -SimpleMatch $requestId)) { throw 'Request ID missing from API console log.' }

    $credential = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("admin:$($localConfig.GRAFANA_PASSWORD)"))
    $query = [Uri]::EscapeDataString('{service_name="gameverse-api"} |= "' + $requestId + '"')
    $uri = "http://127.0.0.1:3000/api/datasources/proxy/uid/gameverse-logs/loki/api/v1/query_range?query=$query&since=5m&limit=10"
    $found = $false
    for ($i = 0; $i -lt 30; $i++) {
        $result = Invoke-RestMethod $uri -Headers @{ Authorization = "Basic $credential" } -TimeoutSec 10
        if ($result.status -ne 'success') { throw 'Grafana log query failed.' }
        if ($result.data.result.Count -gt 0) { $found = $true; break }
        Start-Sleep -Seconds 2
    }
    if (-not $found) { throw 'Request ID did not reach the Grafana Loki data source within 60 seconds.' }
    Write-Host "PASS: $requestId traced from HTTP rejection through the API log and Grafana's Loki data source."
} finally {
    $client.Dispose()
    if ($userId) {
        @"
BEGIN;
DELETE FROM "Rooms" WHERE "HostId" = '$userId';
DELETE FROM "Users" WHERE "Id" = '$userId' AND "Email" = '$name@example.test';
COMMIT;
"@ | docker compose exec -T db psql -U gameverse -d gameverse -v ON_ERROR_STOP=1
        if ($LASTEXITCODE -ne 0) { throw "Could not remove evidence fixture $userId" }
    }
}
