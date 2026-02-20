---
phase: 05-hardening
plan: 01
subsystem: infra
tags: [sigterm, websocket, graceful-shutdown, posix, structured-logging, dotnet, fsharp]

# Dependency graph
requires:
  - phase: 04-claude-bot
    provides: SocketEngine.fs receive loop with CancellationToken, three bot Program.fs entry points with CancellationTokenSource
provides:
  - SIGTERM graceful shutdown (PosixSignalRegistration) in Bot.Hama, Bot.Third, Bot.Claude
  - WebSocket CloseAsync(NormalClosure, CancellationToken.None) on cancellation in SocketEngine
  - Structured key=value log lines for all SocketEngine events
affects: [deployment, docker-stop behavior, log parsing/monitoring]

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true to suppress immediate kill"
    - "CloseAsync with CancellationToken.None (not cancelled ct) to avoid Aborted state"
    - "Structured key=value log format: event=connected num_connections=N"

key-files:
  created: []
  modified:
    - src/Slack.Common/SocketEngine.fs
    - src/Bot.Hama/Program.fs
    - src/Bot.Third/Program.fs
    - src/Bot.Claude/Program.fs

key-decisions:
  - "CloseAsync placed inside outer while loop body (ws scope), in else branch after inner receive loop exits — ws is declared with use inside the loop"
  - "CancellationToken.None used for CloseAsync — using cancelled ct puts socket in Aborted state"
  - "ctx.Cancel <- true in SIGTERM handler — without it OS kills immediately after handler returns"
  - "event=ack_sent added after sendAck — all SocketEngine events now structured key=value"

patterns-established:
  - "SIGTERM handler pattern: PosixSignalRegistration.Create + ctx.Cancel <- true + cts.Cancel()"
  - "Graceful WebSocket shutdown: CloseAsync(NormalClosure, CancellationToken.None) in else branch of reconnect delay"

# Metrics
duration: 2min
completed: 2026-02-20
---

# Phase 5 Plan 01: Graceful SIGTERM Shutdown and Structured Logging Summary

**SIGTERM triggers clean WebSocket close (code 1000, exit 0) in all three bots via PosixSignalRegistration + CloseAsync(NormalClosure, CancellationToken.None) in SocketEngine; all log lines converted to structured key=value format**

## Performance

- **Duration:** ~2 min
- **Started:** 2026-02-20T04:34:18Z
- **Completed:** 2026-02-20T04:36:00Z
- **Tasks:** 2
- **Files modified:** 4

## Accomplishments
- SocketEngine.fs now calls CloseAsync(NormalClosure, CancellationToken.None) when cancellation is detected after the inner receive loop exits, ensuring WebSocket closes with code 1000 (not 1006)
- All three bot Program.fs files register SIGTERM via PosixSignalRegistration, setting ctx.Cancel to suppress the OS default immediate kill and calling cts.Cancel() to propagate the CancellationToken
- All 10+ printfn/eprintfn log lines in SocketEngine.fs converted to structured key=value format (event=connecting, event=connected, event=ack_sent, event=disconnect, event=retry_suppressed, event=server_close, event=receive_error, event=connect_failed, event=parse_error, event=handler_error, event=closed, event=close_failed)

## Task Commits

Each task was committed atomically:

1. **Task 1: Add WebSocket graceful close and structured logging to SocketEngine.fs** - `9af2947` (feat)
2. **Task 2: Add PosixSignalRegistration SIGTERM handler to all three bot Program.fs files** - `cf8bff0` (feat)

## Files Created/Modified
- `src/Slack.Common/SocketEngine.fs` - CloseAsync(NormalClosure, CancellationToken.None) in shutdown path; all log lines structured key=value
- `src/Bot.Hama/Program.fs` - PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true + cts.Cancel(); open System.Runtime.InteropServices added
- `src/Bot.Third/Program.fs` - PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true + cts.Cancel(); open System.Runtime.InteropServices added
- `src/Bot.Claude/Program.fs` - PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true + cts.Cancel(); open System.Runtime.InteropServices added

## Decisions Made
- CloseAsync placed inside the outer while loop body (within ws use scope) in the else branch of the reconnect delay — ws goes out of scope after the loop, so CloseAsync must be called before the loop iteration ends
- CancellationToken.None passed to CloseAsync instead of ct (which is already cancelled) — using a cancelled token aborts the operation and leaves the socket in Aborted state, producing close code 1006 rather than 1000
- ctx.Cancel <- true in the SIGTERM handler is critical — without it, the OS terminates the process immediately after the handler returns, before CloseAsync can complete
- event=ack_sent log line added after each ACK send, completing structured coverage of all SocketEngine lifecycle events

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered
None.

## User Setup Required
None - no external service configuration required.

## Next Phase Readiness
- Graceful shutdown infrastructure complete for all three bots
- `docker stop` will now produce exit code 0 (or 143) with WebSocket close code 1000
- Retry deduplication (retry_attempt > 0) confirmed present and unmodified in SocketEngine.fs
- Ready for remaining Phase 5 hardening plans

---
*Phase: 05-hardening*
*Completed: 2026-02-20*
