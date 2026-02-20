---
phase: 02-echo-bot
plan: 01
subsystem: bot
tags: [fsharp, slack, socket-mode, dotnet, echo-bot]

# Dependency graph
requires:
  - phase: 01-shared-library
    provides: Config.fs, Types.fs, Api.fs, SocketEngine.fs — full Slack.Common library

provides:
  - Bot.Hama Program.fs with stripMention, echoHandler, and [EntryPoint] main
  - Working echo bot: @mentions produce in-thread "echo: <text>" replies
  - Socket Mode wiring pattern: Config.load → HttpClient → SocketEngine.runAsync

affects:
  - 03-run-bot (same wiring pattern: echoHandler http config partial application)
  - 04-claude-bot (same wiring pattern: claudeHandler http config)

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "Partial application: echoHandler http config passed to SocketEngine.runAsync as handler"
    - "task {} throughout: echoHandler returns Task<unit>, composes with do! Api.postMessage"
    - "Option.defaultWith for thread key: uses thread_ts when present, ts otherwise"
    - "Explicit DU matching: AppMention and OtherEvent (not wildcard) — exhaustive and clear"

key-files:
  created: []
  modified:
    - src/Bot.Hama/Program.fs

key-decisions:
  - "Config.load() called before HttpClient creation — fails fast on missing env vars at startup"
  - "echoHandler takes http and config as curried args, returned as partial application to SocketEngine"
  - "OtherEvent matched explicitly (not _) — pattern established for all future bot handlers"

patterns-established:
  - "Bot wiring pattern: Config.load → HttpClient → partial apply handler → SocketEngine.runAsync"
  - "Thread key: Option.defaultWith — start new thread if not already in one"
  - "stripMention: Regex.Replace(<@[^>]+>\s*, '') for clean echo text"

# Metrics
duration: 1min
completed: 2026-02-20
---

# Phase 2 Plan 1: Echo Bot Program.fs Summary

**Socket Mode echo bot wired in ~33 lines: stripMention + echoHandler (task {}) + [EntryPoint] main using Slack.Common partial application pattern**

## Performance

- **Duration:** 1 min
- **Started:** 2026-02-20T02:07:10Z
- **Completed:** 2026-02-20T02:08:17Z
- **Tasks:** 2
- **Files modified:** 1

## Accomplishments

- Replaced Program.fs stub with complete echo bot (~33 lines)
- `dotnet build Bots.sln` passes: 0 warnings, 0 errors
- Publish produces `Bot.Hama.dll` via `dotnet publish -c Release`
- Entry point confirmed: `dotnet run` reaches `main` (Config.load raises on missing env vars — expected behavior without tokens)
- Echo handler uses `task {}`, calls `Types.parseEvent`, handles `AppMention` and `OtherEvent` explicitly
- Thread key computed with `Option.defaultWith` — replies in-thread when `thread_ts` is present, starts new thread otherwise

## Task Commits

Each task was committed atomically:

1. **Task 1: Replace Program.fs stub with full echo handler** - `fd77d5a` (feat)
2. **Task 2: Verify publish and run behavior** - read-only verification, no code changes

**Plan metadata:** _(docs commit follows)_

## Files Created/Modified

- `src/Bot.Hama/Program.fs` — Complete echo bot: module declaration, stripMention, echoHandler, [EntryPoint] main

## Decisions Made

- `Config.load()` called before `printfn` — fail-fast behavior is intentional; no tokens = no startup
- Partial application `echoHandler http config` as the handler arg to `SocketEngine.runAsync` — http and config bound at startup, not per-event
- `OtherEvent -> ()` explicit match (not wildcard `_`) — establishes the pattern for future bot handlers

## Deviations from Plan

None — plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None — no external service configuration required beyond what was already established (SLACK_BOT_TOKEN, SLACK_APP_TOKEN).

## Next Phase Readiness

- Echo bot Program.fs complete and compiling
- Wiring pattern established: `Config.load → HttpClient → partial apply handler → SocketEngine.runAsync`
- Ready for 02-02-PLAN.md (next plan in phase 2)

---
*Phase: 02-echo-bot*
*Completed: 2026-02-20*
