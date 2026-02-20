---
phase: 03-run-bot
plan: 01
subsystem: bot
tags: [fsharp, subprocess, whitelist, slack, socket-mode, process-startinfo]

# Dependency graph
requires:
  - phase: 01-shared-library
    provides: Slack.Common (Config, Types, Api, SocketEngine)
  - phase: 02-echo-bot
    provides: partial application pattern and OtherEvent explicit match convention
provides:
  - Bot.Third run handler: whitelist dispatch, subprocess execution, output truncation, thread reply
  - dispatchCommand: 'run <cmd>' parsing, whitelist rejection, subprocess output formatting
  - executeCommand: async ProcessStartInfo subprocess runner with deadlock-safe read order
affects: [03-run-bot, 04-claude-bot]

# Tech tracking
tech-stack:
  added: [System.Diagnostics.Process, System.Diagnostics.ProcessStartInfo]
  patterns:
    - "Partial application handler: runHandler http config passed to SocketEngine.runAsync"
    - "ReadToEndAsync before WaitForExitAsync — prevents deadlock when stdout buffer fills"
    - "dispatchCommand as separate Task<string> helper — resolves task {} CE branch type constraint"
    - "Whitelist as Map<string,string> — type-safe command dispatch"

key-files:
  created: []
  modified:
    - src/Bot.Third/Program.fs

key-decisions:
  - "ReadToEndAsync() before WaitForExitAsync() — reversal causes deadlock when stdout buffer fills"
  - "UseShellExecute <- false required explicitly even on Linux — required for RedirectStandardOutput"
  - "dispatchCommand is a separate Task<string> helper (not inlined) — task {} CE cannot have let! in only one if/else branch"
  - "Whitelist as Map<string,string> (not Set) — maps cmd keyword to executable name for flexibility"
  - "truncate 3000 uses s.[..limit-1] inclusive slice = 3000 chars, matching Python output[:3000]"
  - "Plain text rejection 'not allowed: <cmd>' — no emoji, matches codebase style"

patterns-established:
  - "Run bot handler follows identical partial application pattern as Bot.Hama echoHandler"
  - "Explicit OtherEvent match (not wildcard) maintained across all bot handlers"

# Metrics
duration: 2min
completed: 2026-02-20
---

# Phase 3 Plan 01: Run Bot Handler Summary

**Bot.Third run bot with type-safe whitelist dispatch (pwd/ls/uptime/whoami), async subprocess execution with deadlock-safe ReadToEndAsync ordering, 3000-char output truncation, and Slack thread reply**

## Performance

- **Duration:** ~2 min
- **Started:** 2026-02-20T02:13:15Z
- **Completed:** 2026-02-20T02:15:00Z
- **Tasks:** 1
- **Files modified:** 1

## Accomplishments
- Replaced Bot.Third placeholder stub with complete run bot handler
- Whitelist map (pwd, ls, uptime, whoami) provides type-safe command dispatch
- executeCommand uses ProcessStartInfo with ReadToEndAsync before WaitForExitAsync — prevents deadlock when stdout buffer fills
- dispatchCommand separates 'run <cmd>' parsing, rejection, and execution into a Task<string> helper — required for task {} CE branch type consistency
- Output truncated at 3000 chars matching Python hama_run.py behavior
- Handler follows exact partial application pattern from Bot.Hama echoHandler

## Task Commits

Each task was committed atomically:

1. **Task 1: Write Bot.Third/Program.fs — complete run handler** - `d7a5a1d` (feat)

**Plan metadata:** (docs commit follows)

## Files Created/Modified
- `src/Bot.Third/Program.fs` - Complete run bot: stripMention, allowed whitelist, truncate, executeCommand, dispatchCommand, runHandler, main

## Decisions Made
- `ReadToEndAsync()` before `WaitForExitAsync()` — deadlock prevention (stdout buffer fills before process exits if reversed)
- `UseShellExecute <- false` required explicitly — needed for `RedirectStandardOutput` to work
- `dispatchCommand` extracted as separate `Task<string>` helper — `task {}` CE requires all branches return same type when using `let!`
- Whitelist as `Map<string,string>` mapping keyword to executable — allows executable name to differ from keyword if needed in future
- Output truncation uses `s.[..limit-1]` (inclusive F# slice) = 3000 chars, matching Python `output[:3000]`

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- Bot.Third run handler is complete and compiles with 0 errors alongside Slack.Common, Bot.Hama, and Bot.Claude
- Ready for phase 03 plan 02: Dockerfile for Bot.Third (containerization)
- No blockers

---
*Phase: 03-run-bot*
*Completed: 2026-02-20*
