# Project State

## Project Reference

See: .planning/PROJECT.md (updated 2026-02-20)

**Core value:** 기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현 — eliminate runtime errors with compile-time type safety
**Current focus:** Phase 4 — Claude Bot (Bot.Claude)

## Current Position

Phase: 4 of 5 (Claude Bot)
Plan: 4 of 4 in phase 4 (At checkpoint — awaiting human-verify)
Status: At checkpoint (04-04 Task 1 done, paused at Task 2 human-verify)
Last activity: 2026-02-20 — 04-04 Task 1 complete: Dockerfile created, docker build exits 0, smoke test confirms Config.load() env var error

Progress: [██████████░] 69% (11/16 plans complete — 4+2+2+4+4=16 total)

## Performance Metrics

**Velocity:**
- Total plans completed: 10
- Average duration: 1.3 min
- Total execution time: 13 min

**By Phase:**

| Phase | Plans | Total | Avg/Plan |
|-------|-------|-------|----------|
| 1. Shared Library | 4/4 DONE | 7 min | 1.75 min |
| 2. Echo Bot | 2/2 DONE | 2 min | 1 min |
| 3. Run Bot | 2/2 DONE | 3 min | 1.5 min |
| 4. Claude Bot | 3/4 | 5 min | 1.67 min |

**Recent Trend:**
- Last 5 plans: 3 min, 1 min, 1 min, 3 min, 1 min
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
- [04-01]: CLAUDECODE env var must be removed from child process — Claude CLI refuses to launch inside another Claude Code session without `psi.Environment.Remove("CLAUDECODE")`
- [04-01]: ReadToEndAsync for stdout+stderr must start BEFORE WaitForExitAsync — confirmed pattern from 03-01, critical for Claude CLI which may produce large output
- [04-01]: expandHome is non-private — Program.fs reuses it for /cd command path expansion
- [04-01]: invokeClaudeCli returns Result<string,string> — Ok(stdout+stderr) on success, Error(message) on timeout/exception
- [04-02]: uuid5 implemented without NuGet — SHA1.HashData available in .NET BCL; no extra dependency needed
- [04-02]: ConcurrentDictionary.TryAdd as session guard — atomic, lock-free; no SemaphoreSlim needed for concurrency exclusion
- [04-02]: sessionId prefixes with "hama:" to match Python uuid.uuid5(NAMESPACE_URL, f"hama:{threadKey}")
- [04-03]: claudeHandler is non-private let binding — required for partial application into SocketEngine.runAsync
- [04-03]: Bot.Claude.ClaudeConfig.load() uses fully-qualified name in main — disambiguates opened module from type name
- [04-03]: clip applied before code fence wrapping; empty trimmed output yields "(no output)" sentinel
- [04-03]: releaseSession in finally block — session guard released even on invokeClaudeCli exception

### Pending Todos

None yet.

### Blockers/Concerns

- [Phase 4 partially resolved]: claude -p <prompt> --session-id <uuid> flag set is codified in ClaudeConfig.fs — validate against installed binary during 04-03 integration testing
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

## Bot.Claude — Plan 03 State

`Program.fs` complete. Compile order: **ClaudeConfig.fs → SessionState.fs → Program.fs**

| File | Provides |
|------|----------|
| ClaudeConfig.fs | ClaudeConfig type, load(), invokeClaudeCli, expandHome, clip |
| SessionState.fs | uuid5, sessionId, ClaudeState record, create(), tryAcquireSession, releaseSession |
| Program.fs | claudeHandler (/cd, /pwd, Claude CLI, session guard, truncation), main entry point |

## Bot.Claude — Plan 04 State

`Dockerfile` created at `src/Bot.Claude/Dockerfile`. Image builds successfully (docker build exits 0). Smoke test: `Config.load()` throws `InvalidOperationException: Required environment variable not set: SLACK_BOT_TOKEN` as expected.

Paused at Task 2 (checkpoint:human-verify) — full integration test required.

## Session Continuity

Last session: 2026-02-20T04:05:00Z
Stopped at: 04-04 Task 1 committed (87577fe) — paused at checkpoint:human-verify (Task 2)
Resume file: None
