# Project State

## Project Reference

See: .planning/PROJECT.md (updated 2026-02-20)

**Core value:** 기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현 — eliminate runtime errors with compile-time type safety
**Current focus:** Phase 1 — Shared Library

## Current Position

Phase: 1 of 5 (Shared Library)
Plan: 3 of 4 in current phase
Status: In progress
Last activity: 2026-02-20 — Completed 01-03-PLAN.md (Api.fs — openConnection + postMessage)

Progress: [███░░░░░░░] 19% (3/16 plans complete — 4+2+2+4+4=16 total)

## Performance Metrics

**Velocity:**
- Total plans completed: 3
- Average duration: 1.3 min
- Total execution time: 4 min

**By Phase:**

| Phase | Plans | Total | Avg/Plan |
|-------|-------|-------|----------|
| 1. Shared Library | 3/4 | 4 min | 1.3 min |

**Recent Trend:**
- Last 5 plans: 2 min, 1 min, 1 min
- Trend: fast

*Updated after each plan completion*

## Accumulated Context

### Decisions

Decisions are logged in PROJECT.md Key Decisions table.
Recent decisions affecting current work:

- [Setup]: No Slack SDK — implement WebSocket + REST API directly using .NET 10 primitives
- [Setup]: Bots stay as 3 separate processes — independent deployment and restart
- [Setup]: `task {}` throughout (not `async {}`) — required for .NET BCL interop, avoids AggregateException wrapping
- [Setup]: `FSharp.Control.Websockets` as send serializer — fallback is 20-line SemaphoreSlim(1,1) if library causes issues
- [01-01]: `dotnet new sln` generates `.slnx` on .NET 10 — use `--format sln` to get classic `.sln` format
- [01-02]: `System.Text.Json.JsonDocument` used directly for envelope parsing — FSharp.SystemTextJson reserved for Api.fs (option field serialization)
- [01-02]: `JsonElement.Clone()` required on payload element before JsonDocument disposal to avoid ObjectDisposedException
- [01-02]: `parseEvent` separated from `parseEnvelope` so callers ACK before processing inner event (avoids blocking 3-second Slack deadline)
- [01-03]: `openConnection` requires APP-level token (xapp-...) not bot token — bot token returns ok:false / invalid_auth
- [01-03]: `thread_ts` field omitted entirely from JSON when None (not sent as null) — two separate anonymous records used
- [01-03]: FSharp.SystemTextJson 1.4.36 added now for 01-04 compatibility; Api.fs itself uses System.Text.Json anonymous record serialization

### Pending Todos

None yet.

### Blockers/Concerns

- [Phase 4]: Validate `claude` CLI invocation flags (`--print`, `--session-id`, output format) against the installed binary before implementation begins — research assumes `claude --print "<prompt>"` pattern
- [Phase 1]: If `FSharp.Control.Websockets` is unmaintained or causes issues, substitute a `SemaphoreSlim(1,1)` send serializer over raw `ClientWebSocket`

## Session Continuity

Last session: 2026-02-20T01:38:46Z
Stopped at: Completed 01-03-PLAN.md — Api.fs with openConnection and postMessage, FSharp.SystemTextJson 1.4.36 added
Resume file: None
