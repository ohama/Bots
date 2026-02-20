# Project State

## Project Reference

See: .planning/PROJECT.md (updated 2026-02-20)

**Core value:** 기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현 — eliminate runtime errors with compile-time type safety
**Current focus:** Phase 5 — Hardening

## Current Position

Phase: 5 of 5 (Hardening)
Plan: 2 of 4 in phase (05-01 and 05-02 complete)
Status: In progress
Last activity: 2026-02-20 — Completed 05-01-PLAN.md (SIGTERM graceful shutdown + structured logging)

Progress: [█████████████░] 88% (14/16 plans complete — 4+2+2+4+2=14 done, 2 remaining in Phase 5)

## Performance Metrics

**Velocity:**
- Total plans completed: 14
- Average duration: 1.4 min
- Total execution time: ~20 min

**By Phase:**

| Phase | Plans | Total | Avg/Plan |
|-------|-------|-------|----------|
| 1. Shared Library | 4/4 DONE | 7 min | 1.75 min |
| 2. Echo Bot | 2/2 DONE | 2 min | 1 min |
| 3. Run Bot | 2/2 DONE | 3 min | 1.5 min |
| 4. Claude Bot | 4/4 DONE | 7 min | 1.75 min |

**Recent Trend:**
- Last 5 plans: 1 min, 1 min, 3 min, 1 min, 2 min
- Trend: fast

| 5. Hardening | 2/4 (in progress) | ~3 min | ~1.5 min |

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
- [04-04]: Dockerfile does NOT bundle claude CLI — host mount required for deployment
- [04-04]: Auth credentials (~/.claude.json, ~/.claude) also require host mount into container
- [05-01]: CloseAsync placed inside outer while loop body (ws scope) in else branch — ws declared with use inside the loop, out of scope after loop exits
- [05-01]: CancellationToken.None used for CloseAsync — using cancelled ct puts socket in Aborted state, producing close code 1006
- [05-01]: ctx.Cancel <- true in SIGTERM handler — without it OS kills process immediately after handler returns
- [05-01]: event=ack_sent log added after sendAck — all SocketEngine events now structured key=value format
- [05-02]: env_file per service (not shared) — each bot has independent credentials matching separate Slack app registrations
- [05-02]: bind mount for /Users/ohama/.local/bin/claude (read_only: true) — host claude binary not bundled in image
- [05-02]: bind mount for /Users/ohama/.claude — claude CLI auth state must persist from host; no re-login in container
- [05-02]: stop_grace_period: 15s — allows Socket Mode disconnect and in-flight message completion before SIGKILL
- [05-02]: restart: unless-stopped — auto-restart on crash/reboot, honoring explicit docker compose down

### Pending Todos

None yet.

### Blockers/Concerns

- [Phase 4 resolved]: All Claude CLI flags validated, CLAUDECODE removal tested, session continuity confirmed via live Slack interaction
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

## Bot.Claude — Final State

Complete. Compile order: **ClaudeConfig.fs → SessionState.fs → Program.fs**

| File | Provides |
|------|----------|
| ClaudeConfig.fs | ClaudeConfig type, load(), invokeClaudeCli, expandHome, clip |
| SessionState.fs | uuid5, sessionId, ClaudeState record, create(), tryAcquireSession, releaseSession |
| Program.fs | claudeHandler (/cd, /pwd, Claude CLI, session guard, truncation), main entry point |
| Dockerfile | Multi-stage Alpine build (sdk:10.0 → runtime:10.0-alpine) |

## Session Continuity

Last session: 2026-02-20T04:36:00Z
Stopped at: Completed 05-01-PLAN.md (SIGTERM graceful shutdown + structured logging)
Resume file: None
