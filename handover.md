# GameVerse presentation handover

## Purpose and controls

GameVerse is a multiplayer trivia arena. Sign in, create or join a private room,
and answer one question per timed round. Faster correct answers earn more points.
The server owns deadlines and scoring. Highest total wins; ties share the win.
Use three rounds for the presentation. Use two browser profiles for two players.

In the arena, **Enable sound** opts into original synthesized cues; **Mute sound**
turns them off. Visual states remain usable without audio. A hint gives a
question-specific clue and rules out one wrong option without changing the game
or stopping time. The same stored question
produces the same clue for all players, including repeat requests and fallbacks.

## Assessment scope and ownership

This is the scope agreed during the 15 December 2026 completion session, not a
reconstruction of the original project-planning history:

1. Stored-state hints with success, validation and timeout behavior, backed by
   genuine failing-before/passing-after tests and equal multiplayer access.
2. Opt-in sound and accessible hint/error feedback.
3. Request-ID log tracing, retained-state rejection checks, local image rollback,
   and accurate presentation evidence.

Excluded: external AI, cloud provisioning/costs, database disaster recovery,
new scoring rules, horizontal scaling and fabricated human approval.

The project owner confirmed that a facilitator-prepared adapter was agreed and
is available. Its location and execution evidence must still be supplied for
Section 1 acceptance. These checks exercise GameVerse directly, not that adapter.

AI assistance generated the new implementation, tests and documentation and ran
the recorded checks. The presenter must explain their own contribution and any
supplied code honestly. A human peer review and peer handover replay are pending.

## Architecture

```text
React browser + opt-in Web Audio
  -> NGINX same-origin proxy (refreshes API DNS)
     -> ASP.NET Core REST API + SignalR
        -> GameService (authoritative rules and deadlines)
           -> PostgreSQL (rooms, snapshots, players, submissions)
        -> HintService (simulated provider)
           -> GameService reads persisted question state, no writes

API structured log -> bounded file volume -> Alloy -> Loki -> Grafana Explore
API /metrics -> Prometheus -> Grafana dashboard
```

SignalR tells each browser to fetch its authorized room view. A two-second poll
also runs for connection recovery. Polling fallback is not hint-provider fallback.

## Start and validate

Run from the repository root with Docker/Podman, .NET 10 and Node.js 26 available:

```powershell
.\scripts\Initialize-Local.ps1
.\scripts\Start-Local.ps1 -Monitoring
# First import only, against an empty question bank:
docker compose run --rm migrate --seed-demo

. .\scripts\Use-LocalEnvironment.ps1
$env:TEST_DATABASE = $env:ConnectionStrings__GameVerse
dotnet test backend\GameVerse.Tests\GameVerse.Tests.csproj
Push-Location frontend
npm run build
npm run lint
$env:E2E_BASE_URL = "http://127.0.0.1:$($localConfig.FRONTEND_PORT)"
npm run test:e2e
Pop-Location
.\scripts\Test-Assessment.ps1
.\scripts\Test-Recovery.ps1
```

Tests require the existing dependencies; use `dotnet restore` / `npm ci` when
they are missing. Browser binaries may require `npx playwright install chromium`.
Database integration tests require CREATE DATABASE permission and explicitly skip
without `TEST_DATABASE`. Their synthetic databases are isolated and removed.
Browser tests leave synthetic players/history in the development database.
The assessment/recovery scripts remove only the fixtures they create.

The API readiness endpoint is `http://localhost:5080/ready`; the game is
`http://localhost:8080`. Grafana is `http://localhost:3000`, with the local generated
password kept private. Never display `.env`, tokens, kubeconfig or private settings.
Local port overrides come from `.env`.

## API and hint demonstration

- Start: `POST /api/rooms/{code}/start` as host.
- Action: `POST /api/rooms/{code}/answer` with `{"round":0,"optionIndex":0}`.
- Read: `GET /api/rooms/{code}` as a member.
- Hint: `POST /api/rooms/{code}/hint` with `{"round":0,"mode":"success"}`.

Hint responses contain `round`, `excludedOption`, `text`, `fallback`, `mode`,
and `requestId`. Example shape, not a captured result:

```json
{"round":0,"excludedOption":0,"text":"Think of the gas giant famous for its Great Red Spot.","fallback":false,"mode":"success","requestId":"example-only"}
```

Clues are authored separately from answer explanations. All demo questions have
clues; custom clues can be entered in Admin Studio. Missing clues are reported
explicitly. Existing unmodified demo snapshots are supported without reseeding.
The current stored question determines the clue and excluded option. The client cannot
supply a correct answer, score or arbitrary game state to the hint provider.
Hints require membership, an open current round and an unlocked answer. These
conditions are checked again after provider processing.

Local Compose enables the demonstration selector. Show **Success**, **Invalid
provider output**, and **Provider timeout** before answering. Timeout is a real
300 ms cancellation of a simulated provider. Invalid output is rejected before
display; both failures return the same validated clue and visibly label fallback.
No external model is involved. Default deployments reject fault-mode requests.

## Rejections and tracing

`Test-Assessment.ps1` compares PostgreSQL room/player/submission JSON before and
after each hint, and before/after a duplicate answer rejected with HTTP 409.
It then matches the rejection's request ID in the API console log and the Grafana
Loki data source. In Grafana Explore use:

```logql
{service_name="gameverse-api"} |= "PASTE_REQUEST_ID"
```

Do not compare clocks or changing live-round state as if they were frozen.
The backend test clock freezes time for deterministic rejection assertions.

## Release, restart and rollback

The pipeline validates source on push. Azure publication remains a separate,
explicitly configured manual release. A GitHub URL is not a deployed game URL.

Before a new local release, tag and verify the existing API as a baseline:

```powershell
docker tag gameverse-api:local gameverse-api:assessment-baseline
.\scripts\Test-Recovery.ps1
# Build and start the candidate using Start-Local.ps1, then:
.\scripts\Test-ImageRollback.ps1 -KnownGoodImage gameverse-api:assessment-baseline
```

Do not overwrite a preserved baseline tag with the new candidate. The rollback
script refuses identical images, creates a completed synthetic game, changes only
the API image, checks persisted data/JWT access and browser routing, and returns
to the candidate. The frontend refreshes DNS after an API container replacement.

Restart recovery retains the same image and database. Image rollback changes the
application image but retains the database. Database recovery restores data from
backup and can lose newer writes; it has not been performed here.

No schema change was added. Image rollback assumes schema compatibility and does
not undo EF migrations. New games create new rooms. Never delete volumes to reset
or recover a session. Stop with `docker compose --profile monitoring stop`.

## Peer replay and follow-up

The reviewer should run the commands above, complete a two-player match, exercise
all hint modes, hear and mute the cues, follow one request ID in Grafana, and verify
rollback. Record reviewer/date/actual result in the evidence index.

Outstanding owner: project presenter, with facilitator/peer as appropriate:

- Supply and run the agreed adapter; obtain assessment-equivalence confirmation.
- Record an actual code/test review decision and peer handover replay.
- Make three human hint-quality judgements with the exact game state and result.
- Rehearse the individual live presentation in the confirmed time slot.
- Obtain approved Azure access/budget before cloud deployment or cloud rollback.
- Test a separate backup/restore procedure if database disaster recovery is needed.
