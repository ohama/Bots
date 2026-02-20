---
phase: 04-claude-bot
plan: 03
subsystem: bot
tags: [fsharp, slack, claude-cli, socket-mode, concurrent-guard, session-state]

# Dependency graph
requires:
  - phase: 04-01
    provides: ClaudeConfig type, load(), invokeClaudeCli, expandHome, clip
  - phase: 04-02
    provides: ClaudeState, create(), sessionId, tryAcquireSession, releaseSession
  - phase: 01-shared-library
    provides: Slack.Common (Config, Types, Api, SocketEngine)
provides:
  - claudeHandler — full dispatch logic for /cd, /pwd, empty input, concurrent guard, Claude CLI
  - Bot.Claude Program.fs — complete main entry point wiring all modules together
  - Working Bot.Claude binary with all handler branches
affects:
  - 04-04 (Dockerfile for Bot.Claude deployment)
  - 05-docker-compose (integrates Bot.Claude as a service)

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "Partial application at startup: claudeHandler http slackConfig claudeConfig state passed to SocketEngine.runAsync"
    - "try/finally for session guard release — releaseSession always called even on Claude subprocess exception"
    - "ConcurrentDictionary.TryGetValue for ThreadDirs — avoids KeyNotFoundException on missing thread"
    - "expandHome applied to /cd paths before Directory.Exists validation"
    - "OtherEvent matched explicitly (not wildcard) — established in 02-01, maintained"

key-files:
  created:
    - src/Bot.Claude/Program.fs
  modified: []

key-decisions:
  - "claudeHandler is a let binding (not private) — SocketEngine.runAsync receives it as partial application"
  - "Local expandHome defined in Program.fs for /cd — mirrors ClaudeConfig.expandHome; either usable"
  - "Claude response wrapped in ``` code fence; empty string (after Trim) replaced with '(no output)'"
  - "clip applied before code fence wrapping — MaxReplyChars limit applied to raw trimmed output"
  - "Bot.Claude.ClaudeConfig.load() used with full qualified name in main — avoids ambiguity between open module and type name"

patterns-established:
  - "Empty-text guard: reply '메시지를 입력해주세요.' before any dispatch"
  - "Concurrent guard: if not tryAcquireSession -> reply 'Claude is already processing' immediately"
  - "finally block for releaseSession — ensures session guard released even on exception"

# Metrics
duration: 1min
completed: 2026-02-20
---

# Phase 4 Plan 03: Bot.Claude Program.fs Summary

**claudeHandler wiring /cd + /pwd + Claude CLI via invokeClaudeCli, concurrent-guard via ConcurrentDictionary TryAdd, releaseSession in finally block**

## Performance

- **Duration:** ~1 min
- **Started:** 2026-02-20T03:59:08Z
- **Completed:** 2026-02-20T03:59:58Z
- **Tasks:** 2
- **Files modified:** 1

## Accomplishments

- Complete claudeHandler dispatch: /cd validates and sets ThreadDirs, /pwd reads ThreadDirs or BaseDir, empty input is rejected, concurrent guard blocks duplicate Claude invocations
- releaseSession guaranteed via try/finally — session guard released even if invokeClaudeCli throws
- Claude response pipeline: clip to MaxReplyChars -> wrap in code fence -> "(no output)" fallback for empty output
- main entry point wires ClaudeConfig + SessionState + claudeHandler into SocketEngine.runAsync via partial application
- dotnet build Bots.sln exits 0, 0 warnings, 0 errors across all four projects

## Task Commits

Each task was committed atomically:

1. **Task 1: Write complete Program.fs — handler, commands, main** - `c84e962` (feat)
2. **Task 2: Smoke test — dotnet build succeeds** - no code changes; verified by build passing

**Plan metadata:** (docs commit follows)

## Files Created/Modified

- `src/Bot.Claude/Program.fs` — complete claudeHandler + main entry point replacing stub "Hello from F#"

## Decisions Made

- `claudeHandler` is a non-private `let` binding so it can be passed as a function value via partial application to `SocketEngine.runAsync` (private would restrict visibility within the module)
- Local `expandHome` defined in Program.fs for /cd path expansion; `ClaudeConfig.expandHome` is also available but local avoids qualified name noise
- `Bot.Claude.ClaudeConfig.load()` uses full qualified name in main to disambiguate between the opened module `Bot.Claude.ClaudeConfig` and the type `ClaudeConfig` — avoids F# compiler ambiguity
- `clip` applied to the raw trimmed output before wrapping in code fence; if clip result is empty string then "(no output)" replaces it
- `/cd` replies with `cwd: <path>` on success (consistent with /pwd output style)

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- Bot.Claude Program.fs is complete and compiles cleanly
- All handler branches implemented: /cd, /pwd, empty input, concurrent guard, Claude invocation
- Ready for 04-04: Dockerfile for Bot.Claude containerization

---
*Phase: 04-claude-bot*
*Completed: 2026-02-20*
