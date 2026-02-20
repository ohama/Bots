---
phase: 01-shared-library
plan: "03"
subsystem: api
tags: [fsharp, dotnet, slack, httpclient, systemtextjson, rest-api, socket-mode]

# Dependency graph
requires:
  - phase: 01-02
    provides: Types.fs with SlackConfig, SlackEnvelope DU, parseEnvelope, parseEvent

provides:
  - Api.fs with openConnection (apps.connections.open) and postMessage (chat.postMessage)
  - FSharp.SystemTextJson 1.4.36 as NuGet package reference

affects:
  - 01-04 (SocketEngine.fs calls openConnection to bootstrap WSS URL)
  - Bot.Claude, Bot.Hama, Bot.Third (all bots call postMessage to reply)

# Tech tracking
tech-stack:
  added:
    - FSharp.SystemTextJson 1.4.36
  patterns:
    - HttpClient injected as parameter (no global instance, caller controls lifetime)
    - task {} computation expressions for all async I/O
    - Anonymous records for JSON serialization of optional fields (thread_ts only when Some)
    - Fail-fast on Slack ok:false with error code propagated in exception message

key-files:
  created:
    - src/Slack.Common/Api.fs
  modified:
    - src/Slack.Common/Slack.Common.fsproj

key-decisions:
  - "openConnection requires APP-level token (xapp-...) not bot token — documented in code with warning comment"
  - "thread_ts field omitted entirely when None (not sent as null) to avoid Slack API treating it as empty thread"
  - "FSharp.SystemTextJson added now for 01-04 compatibility; Api.fs itself uses System.Text.Json anonymous record serialization directly"
  - "Content-Type application/x-www-form-urlencoded required on apps.connections.open even with empty body (Slack API requirement)"

patterns-established:
  - "Api pattern: HttpClient + token injected, returns Task<T>, raises on ok:false"
  - "Optional field pattern: match threadTs with Some/None → build different anonymous records (no null in JSON output)"

# Metrics
duration: 1min
completed: 2026-02-20
---

# Phase 1 Plan 03: Api.fs (Slack REST Callers) Summary

**HttpClient-based openConnection and postMessage wrapping apps.connections.open and chat.postMessage, with FSharp.SystemTextJson 1.4.36 added**

## Performance

- **Duration:** ~1 min
- **Started:** 2026-02-20T01:37:48Z
- **Completed:** 2026-02-20T01:38:46Z
- **Tasks:** 1
- **Files modified:** 2

## Accomplishments
- `openConnection`: POSTs to `apps.connections.open` with app-level token (xapp-...), returns the wss:// URL for Socket Mode bootstrap
- `postMessage`: POSTs to `chat.postMessage` with bot token; includes `thread_ts` in JSON body only when `Some`, omits it entirely when `None`
- FSharp.SystemTextJson 1.4.36 added as NuGet dependency for option-aware serialization in future phases
- Compile order enforced: Config.fs → Types.fs → Api.fs → Library.fs

## Task Commits

Each task was committed atomically:

1. **Task 1: Add FSharp.SystemTextJson package and create Api.fs** - `ffa819a` (feat)

**Plan metadata:** (docs commit follows)

## Files Created/Modified
- `src/Slack.Common/Api.fs` - openConnection and postMessage using HttpClient + task {}
- `src/Slack.Common/Slack.Common.fsproj` - Api.fs added to compile order, FSharp.SystemTextJson 1.4.36 PackageReference

## Decisions Made
- Used app-level token (xapp-...) for `openConnection` — bot token returns `ok:false / invalid_auth`. Warning comment added in code.
- `thread_ts` field is omitted from the JSON payload when `None` (two separate anonymous records). Sending `null` or empty string would cause Slack to error.
- FSharp.SystemTextJson is wired now for 01-04 (SocketEngine) even though Api.fs itself only uses `System.Text.Json.JsonSerializer.Serialize` on anonymous records natively.
- `content-type: application/x-www-form-urlencoded` required on `apps.connections.open` per Slack docs even with empty body.

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness
- Api.fs provides the two primitives needed by all downstream consumers
- 01-04 (SocketEngine.fs) can now call `openConnection` to bootstrap the Socket Mode WebSocket URL
- All three bots can call `postMessage` to send replies
- FSharp.SystemTextJson is available if SocketEngine needs option-type deserialization from Slack JSON

---
*Phase: 01-shared-library*
*Completed: 2026-02-20*
