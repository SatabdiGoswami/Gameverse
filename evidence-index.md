# GameVerse assessment evidence

Recorded on 15 December 2026. These are actual **local** checks, not cloud release
evidence or certification of full assessment acceptance. Re-run them live for the
presentation. Supplied material and historical test records do not replace live
demonstration. Human approval is not inferred from automated checks.

## Test-first history

- Starting source: `547945f1a2918eeaa1719ec9e4bfea542ab95b9e`.
- Genuine red-test commit: `8e49dc8` (tests added before the hint implementation).
- Before implementation: **2 failed, 1 passed, 0 skipped** in the focused run.
  The hint tests returned 404 because the endpoint did not exist; the existing
  rejection behavior already passed the stronger persistence assertion.
- After implementation: **11 passed, 0 failed, 0 skipped** (six scoring cases and
  five PostgreSQL workflows).

Focused command used, after loading the local test database environment:

```powershell
dotnet test backend\GameVerse.Tests\GameVerse.Tests.csproj --filter "FullyQualifiedName~Hints_use_stored_state|FullyQualifiedName~Hint_fault_simulation|FullyQualifiedName~Rejected_answers"
```

To replay the before state without breaking the running implementation, use a
separate detached worktree at `8e49dc8`, inherit the local test database environment,
and run this filter there. Do not modify production just to manufacture failure.
This history proves test-first work for the new hint change only, not the entire
original project.

## Evidence map

| Area / criteria | Repeatable evidence | Recorded local result | Limits |
|---|---|---|---|
| Scope, 1.1 | Current-session bounded scope in [handover](handover.md) | Three scoped improvements and exclusions recorded | Not a reconstruction of original planning |
| Test-first, 1.2 | Red commit above; `dotnet test backend\GameVerse.Tests\GameVerse.Tests.csproj` | Red before implementation; 11 passing afterward | Run the before/after commands live |
| Review, 1.3 | Actual peer comments and decision | **Pending human review** | Automated checks are not peer approval |
| Playability, 1.4 / 2.1 | `npm run test:e2e` in frontend; two-player three-round match | Browser match, result/history and reload pass | Presenter must show live win and explain controls |
| Rejection/storage, 1.5 | `scripts\Test-Assessment.ps1`; rejection integration test | HTTP 409 with request ID; PostgreSQL state unchanged; invalid/late inputs covered by tests | Timed rooms may advance independently |
| Retained restart, 1.6 | `scripts\Test-Recovery.ps1` | Actual API restart retains membership, answer and JWT access | Not a database restore |
| Hints, 1.7 | `scripts\Test-Assessment.ps1`; hint integration/browser tests | Success, invalid-output fallback, timeout fallback; no mutation; equal clue for two players; access/deadline guards | Simulated provider, not external AI |
| Judgements/tracing, 1.8 | Request ID through HTTP, API console and Grafana Loki query | Trace verified using Grafana's real data source | Three human quality judgements still pending below |
| Release/recovery, 1.9 | `scripts\Test-ImageRollback.ps1 -KnownGoodImage gameverse-api:assessment-baseline` | Distinct image rollback; completed room/scores/answers and JWT retained; candidate restored; browser proxy verified | Local API-image rollback, not cloud release or DB restore |
| Handover, 1.10 | [handover](handover.md), runnable scripts, architecture diagram | Written and exercised by AI-assisted implementation session | Human peer replay pending |
| Individual demo, 1.11 | Live presentation using handover sequence | **Pending presenter** | Cannot be replaced by automation |
| Evidence/reflection, 1.12 | This index and limitations | Verified checks and unresolved items separated | Presenter must own reflection and revisit plan |
| Visual/interaction design, 2.2 | Browser tests and live arena | Answer locking, hint feedback, mobile overflow check and visible request IDs pass | Human design assessment remains |
| Audio, 2.3 | Enable sound in arena, play, mute | Browser generates real Web Audio oscillators; mute prevents new answer cue | Original synthesized cues, not a music soundtrack; human listening judgement needed |

## Validation results

- Backend: 11 tests passed, none skipped; build succeeds without warnings after
  aligning the restored cryptography dependency to patched version 10.0.16.
- Frontend: TypeScript/production build and lint passed.
- Browser: four tests passed, including two-player gameplay, audio generation/mute,
  equal hints, fallback messages, mobile layout, login validation and admin CRUD.
- Production API and frontend container images built successfully.
- Compose configuration, PowerShell parsing and NGINX configuration validated.
- Baseline and candidate retained-restart checks passed.
- Actual API-image rollback preserved completed-game storage and returned to the
  candidate. Browser-facing API access was verified after both replacements.
- Hint/rejection tracing was queried through Grafana's Loki data-source proxy.

Local image identities at the recorded check:

| Role | Image ID |
|---|---|
| Verified pre-change baseline API | `sha256:1576d443b4deef7210933be6d67f6d075e3f869e7be66a9fe6854165f87940b3` |
| Candidate API | `sha256:c384c73ab6726f98fe615dec1791ce0db41d69eb9fe6caa2b549872f70281e4f` |
| Candidate frontend with DNS recovery | `sha256:3f6a47c78624f9870091eebfbba4871fc003017e982b0e8e3ecd6986ead9dede` |

The pre-existing baseline image's original source-build provenance was not
independently established; its runtime identity and recovery behavior were checked.
The candidate was built from the implementation accompanying this evidence index.
Final local release choice: updated candidate, not the rolled-back baseline.
Future builds may have different IDs; capture actual runtime IDs rather than tags.
Source/configuration revision is the Git commit containing this release.

## Recovery finding and engineering decision

The first rollback passed API/database checks but the browser returned 502:
NGINX had retained the old API container address. Rather than hide this with a
manual frontend restart, the implementation now uses container-local DNS with
a shared, resolving upstream. The rollback check now also exercises the browser
proxy after each image replacement. The repeated rollback passed.

This is an implementation/self-review decision, **not a claimed peer review**.

## Human evidence still needed

| Required record | What the presenter/reviewer must supply |
|---|---|
| Adapter agreement and execution | Facilitator-prepared adapter location/version, planning agreement and actual run. Owner confirmed availability; repository verification is pending. |
| Code/test review | Reviewer, date, concrete comment, response/change and approval/decision |
| Peer replay | Reviewer, commands attempted, actual outputs, issues and final result |
| Hint judgement 1: success | Room/round/question, actual clue, usefulness, correctness and fairness judgement |
| Hint judgement 2: invalid output | Same state evidence, fallback visibility and usefulness judgement |
| Hint judgement 3: timeout | Same state evidence, wait experience and fallback usefulness judgement |
| Individual demonstration | Presenter's own live explanation and actions |

## Limitations and revisit plan

No Azure resources were created, no paid deployment was authorized, and no cloud
rollback or database backup restore is claimed. The new Loki/Alloy configuration
is local only. Azure publishing still requires approved access and configuration.
The facilitator must accept the adapter and criterion mapping.

The presenter owns completing the human evidence before assessment and obtaining
approved cloud access afterward. Keep limitations explicit rather than marking
all criteria fully evidenced. Share code/CI links separately from any live URL.
