param([Parameter(Mandatory = $true)][Guid]$UserId)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$sql = @"
SELECT jsonb_build_object(
 'room', (SELECT to_jsonb(r) FROM "Rooms" r WHERE "HostId" = '$UserId'),
 'players', (SELECT jsonb_agg(to_jsonb(p) ORDER BY "UserId") FROM "Players" p WHERE "UserId" = '$UserId'),
 'answers', (SELECT jsonb_agg(to_jsonb(s) ORDER BY "Round") FROM "Submissions" s WHERE "UserId" = '$UserId'));
"@
$result = $sql | docker compose exec -T db psql -U gameverse -d gameverse -At -v ON_ERROR_STOP=1
if ($LASTEXITCODE -ne 0) { throw 'Could not read persisted game evidence.' }
return ($result -join "`n")
