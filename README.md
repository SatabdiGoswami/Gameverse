# GameVerse - Multiplayer Trivia Battle Arena

A working full-stack trivia arena: React + TypeScript + Tailwind, ASP.NET Core 10,
SignalR, Entity Framework Core and PostgreSQL. This is a **separate project**;
the original P5 reference-game materials in the parent folder are unchanged.

## Play GameVerse

**[Open GameVerse and play](http://localhost:8080)**

On the computer hosting the running GameVerse stack, click the link and sign in
or create an account. No terminal commands are needed while the stack is running.
This is a **local-only link**, not a public deployment: opening it on another
computer will not connect to this game. A shareable public play URL is not yet available.
If the stack is stopped, follow the startup instructions below first.

## Included

- Registration/login, hashed passwords, eight-hour JWT sessions and player profiles.
- Private six-character rooms, up to 12 players, host-only start and waiting lobbies.
- Solo practice or multiplayer; 3/5/10 rounds; 15/20-second server-authoritative timers.
- Category and difficulty filters, immutable answers, live standings and tied winners.
- All-time / last-seven-day leaderboards, game history and rejoining after reload.
- Admin studio: question and category CRUD, registered players and game statistics.
- PostgreSQL migrations, persistent rooms/answers/scores, restart recovery.
- Explicit optional import of 24 original demo questions across four categories.
- Production Docker images, Compose, GitHub Actions, Kubernetes/Argo CD templates.
  The original Azure Pipelines definition remains available as an alternative.
- Azure infrastructure and bootstrap scripts for AKS, ACR, private PostgreSQL,
  Key Vault and automated HTTPS. Start with [Deployment and operations](DEPLOYMENT.md).
- Prometheus metrics and a provisioned seven-panel Grafana dashboard.
- Scoring, PostgreSQL integration and Chromium browser acceptance tests.
- Equal, read-only simulated hints for all players, including validated timeout fallback.
- Opt-in original synthesized audio cues, mute, and visible error request IDs.
- Local Loki/Alloy log tracing and verified image rollback with retained storage.

For the presentation, start with [handover.md](handover.md) and the
[evidence index](evidence-index.md). They distinguish verified local behavior
from human review, adapter acceptance and cloud evidence still required.

## Quick start (Windows PowerShell)

Run these commands from this folder with Docker running:

```powershell
.\scripts\Initialize-Local.ps1
.\scripts\Start-Local.ps1 -Monitoring
docker compose run --rm migrate --seed-demo
```

Open **http://localhost:8080**. Register your own account. There are **no default
application credentials**. Use another browser profile/private window for a second
player, register them, and share the room code.

The demo import only runs against an empty question bank. On subsequent launches,
omit `--seed-demo`; it intentionally refuses to overwrite existing content.

| Service | Local address |
|---|---|
| GameVerse | http://localhost:8080 |
| API readiness | http://localhost:5080/ready |
| API metrics | http://localhost:5080/metrics |
| Prometheus | http://localhost:9090 |
| Grafana | http://localhost:3000 |
| Loki (local diagnostic API) | http://localhost:3100 |
| PostgreSQL | localhost:55432 |

Grafana uses username `admin` and the generated `GRAFANA_PASSWORD` in the ignored
`.env` file. Its provisioned dashboard is **GameVerse - Arena Operations**.
All published ports bind to loopback by default; this is not a public deployment.
Never commit `.env`, tokens, screenshots of credentials or test traces containing tokens.

### Administrator access

Register your account, then grant its role explicitly:

```powershell
docker compose run --rm migrate --promote-admin your-email@example.com
```

Sign out and sign in again. **Admin studio** will appear in the sidebar. No user
can request the admin role through the registration API.

### BuildKit certificate issue on this machine

The isolated BuildKit builder could not trust the image registry certificate.
The Docker daemon's native builder successfully built both images **without
disabling TLS verification**:

```powershell
$env:DOCKER_BUILDKIT = '0'
docker build -t gameverse-api:local -f backend\Dockerfile .
docker build -t gameverse-frontend -f frontend\Dockerfile .
docker compose --profile monitoring up -d --no-build
Remove-Item Env:\DOCKER_BUILDKIT
```

This builder is deprecated; normally use `Start-Local.ps1`. For a permanent fix,
have your administrator configure the appropriate trusted CA in BuildKit. Do not
disable certificate validation or add an insecure registry.

## Native development

Requires .NET 10 SDK, Node.js 26, npm and Docker for PostgreSQL.
Do not run a native API and the container API against the same database at once.

```powershell
.\scripts\Initialize-Local.ps1
docker compose stop api frontend
docker compose up -d db
. .\scripts\Use-LocalEnvironment.ps1
dotnet tool restore
dotnet restore
dotnet run --project backend\GameVerse.Api --no-launch-profile -- --migrate
# First import only:
dotnet run --project backend\GameVerse.Api --no-launch-profile -- --seed-demo
dotnet run --project backend\GameVerse.Api --no-launch-profile
```

In another terminal:

```powershell
Set-Location frontend
npm ci
npm run dev
```

Open http://localhost:5173. Vite proxies `/api` and `/hubs` to port 5080; no permissive
CORS is needed. If changing `API_PORT`, also update the development proxy target in
[vite.config.ts](frontend/vite.config.ts).

Native admin promotion:

```powershell
. .\scripts\Use-LocalEnvironment.ps1
dotnet run --project backend\GameVerse.Api --no-launch-profile -- --promote-admin your-email@example.com
```

## Tests

```powershell
# Six scoring cases + five PostgreSQL integration workflows
. .\scripts\Use-LocalEnvironment.ps1
$env:TEST_DATABASE = $env:ConnectionStrings__GameVerse
dotnet test --logger trx

# Production frontend build and lint
Set-Location frontend
npm run build
npm run lint

# Keep the app running. Tests need the demo question bank.
npx playwright install chromium
$env:E2E_BASE_URL = 'http://127.0.0.1:8080' # omit for Vite on 5173
npm run test:e2e
```

Database tests create uniquely named `gameverse_test_*` databases, assert isolation,
and remove only those databases afterward. `TEST_DATABASE` needs CREATE DATABASE
permission. Without it, the two integration tests are explicitly **skipped**, not
reported as passing. Scoring tests always run.

Browser tests exercise two distinct browser contexts, real SignalR connections,
timed rounds, locked answers, reload/rejoin, results/history, mobile overflow,
invalid login and administrator CRUD. The admin browser test uses the local CLI,
so inherit `ConnectionStrings__GameVerse` and `Jwt__Key` from the helper above and
build the API first. Test accounts use unique names and random passwords. Browser
tests leave synthetic players/history in the selected **development** database;
do not point them at a shared production environment. An empty demo installation
has four categories; the mobile test intentionally checks that fixture.

The browser suite also tests equal hints, fault-mode messages, audio generation
and mute. Compose enables hint demonstration modes locally. For native browser
testing, set `$env:Hints__EnableDemoModes = 'true'` **before starting the API**.
Fault simulation is disabled by default outside this local setup.

### Actual container recovery check

With Compose running and demo questions available:

```powershell
.\scripts\Test-Recovery.ps1
```

This registers a temporary player, starts a room, locks an answer, restarts only the
GameVerse API container and checks the same JWT, room membership and answer. It
cleans up its own synthetic player/room afterward.

With the monitoring profile running, prove hint modes, unchanged stored state and
request-ID tracing through the real Grafana Loki data source:

```powershell
.\scripts\Test-Assessment.ps1
```

For an actual application-image rollback, first retain and verify an older image
before building the candidate. The two images must be different and schema-compatible:

```powershell
docker tag gameverse-api:local gameverse-api:assessment-baseline
# Build/start the updated candidate, then:
.\scripts\Test-ImageRollback.ps1 -KnownGoodImage gameverse-api:assessment-baseline
```

This finishes a synthetic game, compares its persisted room/players/answers after
rollback, checks the browser proxy, then restores the candidate even on failure.
It never restores a database backup, runs migrations, or deletes volumes.
NGINX refreshes API DNS after container replacements. Do not run recovery checks
against other people's active games.

To stop the stack without deleting data:

```powershell
docker compose --profile monitoring stop
docker compose --profile monitoring up -d --no-build
```

Do **not** use `down -v` for recovery: that deletes the persistent volumes.

## How a battle works

1. The host selects category/difficulty/round count; the server snapshots eligible
   questions and picks a cryptographically random room code.
2. Friends join the waiting lobby. The host may start alone for practice.
3. Every round has one server deadline. Clients display a synchronized countdown;
   client clocks never determine points or accepted answers.
4. Correct answers earn `500 + floor(500 * (1 - elapsedSeconds / limitSeconds))`.
   Wrong answers earn zero; answers at or after the deadline are rejected.
5. The first answer is final. Scores and correct answers remain hidden until the
   deadline. A four-second reveal explains the answer and updates standings.
6. Finished games contribute to leaderboards. Equal top scores share a win.

On disconnect, time continues. Rejoin through **My game history**; missed answers
earn zero. Leaving a waiting lobby transfers host ownership to another member.
The last player leaving deletes that empty lobby. Active-game departures preserve
membership and score so the player can rejoin. Membership is **not** online presence.
After an API outage, overdue rounds close on recovery, then remaining rounds resume.

## Architecture and data model

```text
Browser (React/TypeScript)
  -> Nginx / Vite same-origin proxy
     -> REST API + authenticated SignalR hub
        -> GameService (single authoritative writer)
           -> PostgreSQL (EF Core)

Azure Pipelines -> test/build/push to ACR -> commit image tags
  -> Argo CD -> Kubernetes

Prometheus <- /metrics <- API
Grafana -> Prometheus
```

```mermaid
erDiagram
  Users ||--o{ Rooms : hosts
  Users ||--o{ Players : participates
  Rooms ||--o{ Players : contains
  Rooms ||--o{ Submissions : stores
  Players ||--o{ Submissions : answers
  Categories ||--o{ Questions : groups
  Rooms {
    uuid Id PK
    string Code UK
    uuid HostId FK
    string Status
    jsonb QuestionsJson
    int CurrentRound
    timestamp Deadline
  }
  Players {
    uuid RoomId PK,FK
    uuid UserId PK,FK
    int Score
  }
  Submissions {
    uuid RoomId PK,FK
    uuid UserId PK,FK
    int Round PK
    int OptionIndex
    int Points
  }
```

Each room is one game session; rematches create new rooms. Question choices use a
PostgreSQL text array and a correct-option index. Games retain immutable JSONB
question snapshots so admin edits cannot change an in-progress game. Leaderboards
are calculated from completed games rather than maintained as redundant totals.
History/player snapshots show the latest 50 rooms; the leaderboard uses all games.

SignalR sends `RoomUpdated` notifications to authorized room members; each client
fetches its own sanitized room view. A two-second HTTP poll is a recovery fallback.
No player API returns correct answers before reveal. Database uniqueness plus the
single writer prevents duplicate submissions. State is committed before notifying.

## API reference

| Method/path | Access | Purpose |
|---|---|---|
| POST `/api/auth/register`, `/api/auth/login` | Public, rate-limited | Issue JWT/profile |
| GET `/api/me` | Player | Current profile |
| GET `/api/categories`, `/api/stats` | Public | Discover categories/statistics |
| GET `/api/leaderboard?period=all\|week` | Public | Top 100 by total points |
| POST `/api/rooms/` | Player | Create room |
| GET `/api/rooms/{code}` | Member | Personalized room state |
| POST `/api/rooms/{code}/join` | Player | Join/rejoin |
| POST `/api/rooms/{code}/start` | Host | Start once |
| POST `/api/rooms/{code}/answer` | Member | Submit `{round, optionIndex}` |
| POST `/api/rooms/{code}/leave` | Member | Leave waiting lobby |
| GET `/api/history` | Player | Latest 50 rooms/results |
| GET/POST `/api/admin/questions` | Admin | List/add questions |
| PUT/DELETE `/api/admin/questions/{id}` | Admin | Edit/delete question |
| POST `/api/admin/categories` | Admin | Add category |
| PUT/DELETE `/api/admin/categories/{id}` | Admin | Edit/delete empty category |
| GET `/api/admin/users`, `/api/admin/stats` | Admin | Administration data |
| `/hubs/game` -> `WatchRoom(code)` | Member | Subscribe to notifications |
| GET `/health`, `/ready`, `/metrics` | Internal operations | Liveness, DB readiness, metrics |

Expected errors return `{detail, requestId}`; request IDs are also in the
`X-Request-Id` response header and warning logs. Authentication challenges and
framework binding errors can use standard HTTP error bodies.

### Simulated hints and sound

`POST /api/rooms/{code}/hint` accepts `{round, mode}`. `mode` defaults to `success`.
The service reads the room's immutable PostgreSQL question snapshot, checks
membership, current round, deadline and answer lock, and deterministically rules
out one wrong option alongside an authored, question-specific clue that does not
name the answer. Every player receives the same clue; repeats never remove
additional choices. Requests do not mutate answers, scores or timers.
Click **Get hint** before answering to display the clue and cross out/disable
the ruled-out choice. The other three choices remain selectable, and the hint
resets for the next question. Loading and errors appear beside the button;
requests time out after five seconds so a stalled request can be retried.

All 24 demo questions include distinct clues. Older, unchanged demo questions and
room snapshots also receive these clues without reseeding or overwriting content.
For custom questions, enter **Hint** in Admin Studio (up to 500 characters).
Hints are separate from explanations, which can reveal the answer only after the
round. Literal correct answers and option-letter instructions are rejected in
hints; authors should also review clues for indirect spoilers. New rooms snapshot
the clue, so later edits cannot change an ongoing game's hint. A question without
a supported clue reports that it is unavailable instead of inventing one.

When updating an existing installation, apply the additive `AddQuestionHint`
database migration before starting the updated API (`docker compose run --rm migrate`).

`validation` simulates an invalid provider result; `timeout` exercises a real
300 ms cancellation boundary. Both return the same safe clue with `fallback: true`
and a request ID. They require `Hints__EnableDemoModes=true`; normal success mode
does not. `GET /api/rooms/hint-capabilities` exposes this flag to signed-in players.
The deadline/answer lock is rechecked after provider processing. No external AI
service is called. See [hints.http](hints.http) for requests.

In the arena, select **Enable sound** to hear original Web Audio cues for round
start, answer lock, time warning, correct/incorrect reveal and completion.
**Mute sound** suspends audio. Visual feedback remains available, and sound
starts off on a fresh arena mount to respect browser autoplay and user choice.

## Deployment and boundaries

See [DEPLOYMENT.md](DEPLOYMENT.md) for CI, ACR, Kubernetes, Argo CD and monitoring setup.
Cloud resources, Azure Repos/Boards, a live pipeline and an AKS cluster are **not**
created by this project.

This is an assessment-ready local implementation, **not a claim of production
hardening**:

- One API replica only, with `Recreate` updates. Horizontal scaling requires a
  distributed room coordinator plus a SignalR backplane, not just more pods.
- No email verification, password reset, refresh-token rotation or instant JWT
  revocation. Browser tokens are in sessionStorage, not persistent localStorage.
- Public hosting needs TLS, protected secrets, backups, edge abuse controls and
  appropriately configured trusted reverse proxies. The basic auth limiter is
  per API-visible IP (20/minute), so proxy traffic shares that limit.
- Admin lists are bounded to 200 users; question bank administration is unpaginated.
- Weekly means rolling seven days. Solo games count. Difficulty filters questions
  but does not multiply points. Daily challenges, badges and matchmaking are future
  features, not nonfunctional UI placeholders.
- Metrics are process lifetime counters; durable game results live in PostgreSQL.
- The project owner confirmed on 15 December 2026 that a facilitator-prepared
  adapter was agreed and is available. The adapter itself has not been supplied
  in this repository or exercised by these checks. GameVerse has its own trivia
  hint endpoint, not the reference game's movement API. Facilitator verification
  remains required; local checks do not certify assessment equivalence.
