---
phase: 01-shared-library
plan: "04"
subsystem: api
tags: [fsharp, dotnet, slack, websocket, socket-mode, semaphore, concurrency, reconnect]

# Dependency graph
requires:
  - phase: 01-03
    provides: Api.fs with openConnection to get WSS URL; Config.SlackConfig type
  - phase: 01-02
    provides: Types.fs with SlackEnvelope DU, parseEnvelope for dispatch

provides:
  - SocketEngine.fs with runAsync — complete Slack Socket Mode receive loop
  - SemaphoreSlim(1,1) send serializer preventing concurrent SendAsync InvalidOperationException
  - FSharp.Control.Websockets.TPL 0.3.0 NuGet reference (package present; SemaphoreSlim used instead)
  - Library.fs stub removed — clean project structure

affects:
  - Phase 2 (Echo Bot): Bot.Hama calls SocketEngine.runAsync with its handler
  - Phase 3 (Third Bot): Bot.Third calls SocketEngine.runAsync
  - Phase 4 (Claude Bot): Bot.Claude calls SocketEngine.runAsync; handler spawns Claude CLI subprocess

# Tech tracking
tech-stack:
  added:
    - FSharp.Control.Websockets.TPL 0.3.0 (package installed; SemaphoreSlim used for send serialization)
    - Microsoft.IO.RecyclableMemoryStream 3.0.0 (transitive dependency of TPL)
  patterns:
    - While-loop receive (not recursive task {}) — avoids stack overflow at high event volume
    - ACK-before-handler — envelope_id echoed back before handler runs to stay within Slack's 3-second window
    - retry_attempt > 0 suppression — ACK sent but handler skipped for duplicate deliveries
    - Outer reconnect loop — calls openConnection fresh on each reconnect (WSS URLs are temporary credentials)
    - SemaphoreSlim(1,1) send serializer — ensures sequential SendAsync calls (FIFO order)

key-files:
  created:
    - src/Slack.Common/SocketEngine.fs
  modified:
    - src/Slack.Common/Slack.Common.fsproj
  deleted:
    - src/Slack.Common/Library.fs

key-decisions:
  - "SemaphoreSlim(1,1) used instead of FSharp.Control.Websockets.TPL.ThreadSafeWebSocket — createFromWebSocket requires DataflowBlockOptions arg in 0.3.0 (unexpected API); SemaphoreSlim is functionally equivalent and simpler"
  - "While loop inside task {} — recursive task {} would not tail-call-optimize and would overflow at high event volume"
  - "ACK sent BEFORE handler invocation — handler may take seconds (Claude CLI subprocess); Slack retries if ACK not received within 3s"
  - "retry_attempt > 0 events are ACKed but handler is NOT called — prevents duplicate processing"
  - "Disconnect envelope sets connected <- false — outer loop calls openConnection fresh (URLs expire)"

patterns-established:
  - "Socket engine pattern: outer while loop (reconnect) wraps inner while loop (receive)"
  - "Error handling: receive error → connected = false → brief delay → reconnect (no crash)"
  - "Handler isolation: each handler exception is caught and logged; engine continues running"

# Metrics
duration: 3min
completed: 2026-02-20
---

# Phase 1 Plan 04: SocketEngine.fs (Socket Mode Engine) Summary

**WebSocket receive loop with SemaphoreSlim(1,1) send serialization, ACK-before-handler, retry suppression, and reconnect on disconnect — Phase 1 complete**

## Performance

- **Duration:** ~3 min
- **Started:** 2026-02-20T01:42:34Z
- **Completed:** 2026-02-20T01:45:34Z
- **Tasks:** 2
- **Files modified:** 2 (+ 1 deleted)

## Accomplishments
- `runAsync`: outer reconnect loop + inner while-loop receive (not recursive) drives the full Socket Mode lifecycle
- ACK-before-handler: `sendAck` called on every `events_api` envelope before `handler` is invoked — stays within Slack's 3-second deadline even for long-running Claude CLI handlers
- retry suppression: `retry_attempt > 0` events ACKed but handler not called — no duplicate processing
- Disconnect reconnect: disconnect envelope sets `connected <- false`, outer loop calls `openConnection` fresh
- SemaphoreSlim(1,1) serializes all `SendAsync` calls — prevents `InvalidOperationException` on concurrent sends
- Library.fs stub deleted — clean project structure (4 production files: Config, Types, Api, SocketEngine)
- Phase 1 complete: `dotnet build Bots.sln` — 0 warnings, 0 errors

## Task Commits

Each task was committed atomically:

1. **Task 1: Add FSharp.Control.Websockets.TPL and create SocketEngine.fs** - `aceed85` (feat)
2. **Task 2: Verify phase completion — remove Library.fs stub** - `393add5` (chore)

**Plan metadata:** (docs commit follows)

## Files Created/Modified
- `src/Slack.Common/SocketEngine.fs` - Full Socket Mode engine: sendAck, receiveUtf8, sendUtf8, runAsync
- `src/Slack.Common/Slack.Common.fsproj` - SocketEngine.fs added after Api.fs; Library.fs removed; FSharp.Control.Websockets.TPL 0.3.0 added
- `src/Slack.Common/Library.fs` - Deleted (dotnet-generated stub, no longer needed)

## Decisions Made
- **SemaphoreSlim fallback applied:** `FSharp.Control.Websockets.TPL.ThreadSafeWebSocket.createFromWebSocket` requires a `DataflowBlockOptions` parameter in 0.3.0 (not documented in README or plan). The SemaphoreSlim(1,1) fallback specified in the plan was applied — it is functionally equivalent (serializes sends) and adds zero dependencies.
- **TPL package retained in fsproj:** Even though `ThreadSafeWebSocket` is not used, the package is installed and provides the `WebSocket` module helpers (unused). Keeping it does not affect build.
- **MemoryStream wrapped in `new`:** F# warns on IDisposable types constructed without `new` keyword — `new System.IO.MemoryStream()` used in `receiveUtf8`.

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 3 - Blocking] SemaphoreSlim fallback applied — TPL ThreadSafeWebSocket API incompatible**
- **Found during:** Task 1 (build after writing SocketEngine.fs using TPL API from plan)
- **Issue:** `ThreadSafeWebSocket.createFromWebSocket` in 0.3.0 requires `DataflowBlockOptions` as first argument; plan assumed a 1-arg form `createFromWebSocket ws`. Build failed with FS0001 type errors.
- **Fix:** Replaced all `ThreadSafeWebSocket` usage with SemaphoreSlim(1,1) + manual `receiveUtf8`/`sendUtf8` helpers as specified in the plan's fallback section. Removed `open FSharp.Control.Websockets.TPL`.
- **Files modified:** src/Slack.Common/SocketEngine.fs
- **Verification:** `dotnet build Bots.sln` — 0 warnings, 0 errors after applying fallback
- **Committed in:** aceed85 (Task 1 commit)

**2. [Rule 1 - Bug] Fixed Task.map usage — not available in .NET TPL**
- **Found during:** Task 1 (second build attempt with partial fix)
- **Issue:** `Task.map Ok` used to wrap `receiveUtf8` result — `Task` has no `.map` in .NET TPL
- **Fix:** Replaced with inline `task { let! msg = receiveUtf8 ws ct; return Ok msg }`
- **Files modified:** src/Slack.Common/SocketEngine.fs
- **Committed in:** aceed85 (Task 1 commit)

---

**Total deviations:** 2 auto-fixed (1 blocking API mismatch, 1 bug in plan code)
**Impact on plan:** Both auto-fixes required for correct build. All must-haves satisfied — SemaphoreSlim is functionally equivalent to ThreadSafeWebSocket for send serialization.

## Issues Encountered

- FSharp.Control.Websockets.TPL 0.3.0 `ThreadSafeWebSocket.createFromWebSocket` has different signature than plan expected (`DataflowBlockOptions` required). Plan fallback was well-specified and applied cleanly.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- Phase 1 (Shared Library) is COMPLETE. All 4 production files compile and build cleanly.
- `Slack.Common` provides: `Config.SlackConfig`, `Types.SlackEnvelope` DU + parsers, `Api.openConnection` + `Api.postMessage`, `SocketEngine.runAsync`
- Phase 2 (Echo Bot — Bot.Hama) can begin: wire `SocketEngine.runAsync` with a handler that calls `Api.postMessage`
- No blockers for Phase 2
- [Phase 4 concern remains]: Validate `claude` CLI invocation flags before Phase 4 implementation

---
*Phase: 01-shared-library*
*Completed: 2026-02-20*
