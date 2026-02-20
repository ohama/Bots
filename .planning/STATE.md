# Project State

## Project Reference

See: .planning/PROJECT.md (updated 2026-02-20)

**Core value:** 기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현 — eliminate runtime errors with compile-time type safety
**Current focus:** Phase 3 — Run Bot (Bot.Run)

## Current Position

Phase: 3 of 5 (Run Bot)
Plan: 2 of 2 in phase 3 (Phase complete)
Status: Phase complete
Last activity: 2026-02-20 — Completed 03-02-PLAN.md (Bot.Third Dockerfile — containerized)

Progress: [████████░░] 50% (8/16 plans complete — 4+2+2+4+4=16 total)

## Performance Metrics

**Velocity:**
- Total plans completed: 6
- Average duration: 1.3 min
- Total execution time: 9 min

**By Phase:**

| Phase | Plans | Total | Avg/Plan |
|-------|-------|-------|----------|
| 1. Shared Library | 4/4 DONE | 7 min | 1.75 min |
| 2. Echo Bot | 2/2 DONE | 2 min | 1 min |
| 3. Run Bot | 2/2 DONE | 3 min | 1.5 min |

**Recent Trend:**
- Last 5 plans: 1 min, 1 min, 3 min, 1 min, 1 min
- Trend: fast

*Updated after each plan completion*

## Accumulated Context

### Decisions

Decisions are logged in PROJECT.md Key Decisions table.
Recent decisions affecting current work:

- [Setup]: No Slack SDK — implement WebSocket + REST API directly using .NET 10 primitives
- [Setup]: Bots stay as 3 separate processes — independent deployment and restart
- [Setup]: `task {}` throughout (not `async {}`) — required for .NET BCL interop, avoids AggregateException wrapping
- [01-04]: SemaphoreSlim(1,1) fallback applied — FSharp.Control.Websockets.TPL 0.3.0 `createFromWebSocket` requires DataflowBlockOptions (unexpected); SemaphoreSlim is equivalent for send serialization
- [01-01]: `dotnet new sln` generates `.slnx` on .NET 10 — use `--format sln` to get classic `.sln` format
- [01-02]: `System.Text.Json.JsonDocument` used directly for envelope parsing — FSharp.SystemTextJson reserved for option field serialization
- [01-02]: `JsonElement.Clone()` required on payload element before JsonDocument disposal to avoid ObjectDisposedException
- [01-02]: `parseEvent` separated from `parseEnvelope` so callers ACK before processing inner event (avoids blocking 3-second Slack deadline)
- [01-03]: `openConnection` requires APP-level token (xapp-...) not bot token — bot token returns ok:false / invalid_auth
- [01-03]: `thread_ts` field omitted entirely from JSON when None (not sent as null) — two separate anonymous records used
- [01-04]: While loop inside task {} for receive loop — recursive task {} does not tail-call-optimize, causes stack overflow
- [01-04]: ACK sent BEFORE handler — handler may be long-running (Claude CLI); Slack retries if ACK not received within 3s
- [02-01]: echoHandler uses partial application (http, config bound at startup) — same pattern to follow in Bot.Claude and Bot.Third
- [02-01]: OtherEvent matched explicitly (not wildcard) — establishes pattern for all bot handlers
- [02-02]: runtime:10.0-alpine (not aspnet:) — console bots have no ASP.NET dependency; smaller image
- [02-02]: Build context is repo root — required for COPY Bots.sln and ProjectReference resolution across src/
- [03-01]: ReadToEndAsync() before WaitForExitAsync() — reversal causes deadlock when stdout buffer fills
- [03-01]: UseShellExecute <- false required explicitly even on Linux — needed for RedirectStandardOutput
- [03-01]: dispatchCommand extracted as separate Task<string> helper — task {} CE cannot have let! in only one if/else branch
- [03-01]: Whitelist as Map<string,string> (keyword -> executable) — type-safe dispatch, allows name flexibility
- [03-02]: Bot.Third Dockerfile is line-for-line copy of Bot.Hama Dockerfile with Bot.Third substituted — identical multi-stage pattern

### Pending Todos

None yet.

### Blockers/Concerns

- [Phase 4]: Validate `claude` CLI invocation flags (`--print`, `--session-id`, output format) against the installed binary before implementation begins — research assumes `claude --print "<prompt>"` pattern
- [Phase 1 resolved]: SemaphoreSlim(1,1) fallback applied — FSharp.Control.Websockets.TPL.ThreadSafeWebSocket API incompatible in 0.3.0

## Shared Library — Final State

`Slack.Common` is complete. Compile order: **Config.fs → Types.fs → Api.fs → SocketEngine.fs**

| File | Provides |
|------|----------|
| Config.fs | SlackConfig (AppToken, BotToken) |
| Types.fs | SlackEnvelope DU (Hello/EventsApi/Disconnect), parseEnvelope, parseEvent |
| Api.fs | openConnection (apps.connections.open), postMessage (chat.postMessage) |
| SocketEngine.fs | runAsync — full Socket Mode lifecycle (connect, receive, ACK, retry suppress, reconnect) |

Build: `dotnet build Bots.sln` — 0 warnings, 0 errors

## Session Continuity

Last session: 2026-02-20T02:37:00Z
Stopped at: Completed 03-02-PLAN.md — Bot.Third Dockerfile (phase 3 complete, 2/2 done)
Resume file: None
