# Project State

## Project Reference

See: .planning/PROJECT.md (updated 2026-02-20)

**Core value:** 기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현 — eliminate runtime errors with compile-time type safety
**Current focus:** Phase 1 — Shared Library

## Current Position

Phase: 1 of 5 (Shared Library)
Plan: 0 of 4 in current phase
Status: Ready to plan
Last activity: 2026-02-20 — Roadmap created, STATE.md initialized

Progress: [░░░░░░░░░░] 0%

## Performance Metrics

**Velocity:**
- Total plans completed: 0
- Average duration: —
- Total execution time: —

**By Phase:**

| Phase | Plans | Total | Avg/Plan |
|-------|-------|-------|----------|
| - | - | - | - |

**Recent Trend:**
- Last 5 plans: —
- Trend: —

*Updated after each plan completion*

## Accumulated Context

### Decisions

Decisions are logged in PROJECT.md Key Decisions table.
Recent decisions affecting current work:

- [Setup]: No Slack SDK — implement WebSocket + REST API directly using .NET 10 primitives
- [Setup]: Bots stay as 3 separate processes — independent deployment and restart
- [Setup]: `task {}` throughout (not `async {}`) — required for .NET BCL interop, avoids AggregateException wrapping
- [Setup]: `FSharp.Control.Websockets` as send serializer — fallback is 20-line SemaphoreSlim(1,1) if library causes issues

### Pending Todos

None yet.

### Blockers/Concerns

- [Phase 4]: Validate `claude` CLI invocation flags (`--print`, `--session-id`, output format) against the installed binary before implementation begins — research assumes `claude --print "<prompt>"` pattern
- [Phase 1]: If `FSharp.Control.Websockets` is unmaintained or causes issues, substitute a `SemaphoreSlim(1,1)` send serializer over raw `ClientWebSocket`

## Session Continuity

Last session: 2026-02-20
Stopped at: Roadmap and STATE.md created — project ready to begin planning Phase 1
Resume file: None
