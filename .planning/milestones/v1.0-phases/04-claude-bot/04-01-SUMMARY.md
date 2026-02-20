---
phase: 04-claude-bot
plan: 01
subsystem: claude-bot
tags: [fsharp, process, subprocess, cancellation-token, claude-cli, config]

# Dependency graph
requires:
  - phase: 01-shared-library
    provides: Slack.Common — SlackConfig, SocketEngine, postMessage
provides:
  - ClaudeConfig type with load() reading 4 env vars
  - invokeClaudeCli subprocess wrapper with timeout and concurrent I/O
  - clip helper for output truncation
  - expandHome utility for ~ path resolution
affects:
  - 04-02 (claude message handler — uses invokeClaudeCli, clip, ClaudeConfig)
  - 04-03 (session management — uses invokeClaudeCli with sessionId)
  - 04-04 (Dockerfile — builds Bot.Claude)

# Tech tracking
tech-stack:
  added: []
  patterns:
    - Environment-driven config via load() with hardcoded defaults
    - Concurrent stdout+stderr reads before WaitForExitAsync (deadlock prevention)
    - CLAUDECODE env var removal from child process (prevents Claude CLI session conflict)
    - CancellationTokenSource with TimeSpan for timeout-driven process kill

key-files:
  created:
    - src/Bot.Claude/ClaudeConfig.fs
  modified:
    - src/Bot.Claude/Bot.Claude.fsproj

key-decisions:
  - "CLAUDECODE env var must be removed from child process env — Claude CLI refuses to start inside a Claude Code session without this"
  - "ReadToEndAsync for both stdout+stderr must be started BEFORE WaitForExitAsync — reversed order deadlocks when pipe buffer fills"
  - "expandHome is non-private so Program.fs can reuse it for /cd command path expansion"
  - "invokeClaudeCli returns Result<string,string> — Ok(stdout+stderr) on success, Error(message) on timeout or exception"

patterns-established:
  - "Subprocess pattern: psi.Environment.Remove('CLAUDECODE') for Claude CLI child processes"
  - "Concurrent I/O: start both ReadToEndAsync tasks before awaiting process exit"
  - "Timeout: CancellationTokenSource(TimeSpan.FromSeconds) + p.Kill(entireProcessTree=true)"

# Metrics
duration: 3min
completed: 2026-02-20
---

# Phase 4 Plan 01: ClaudeConfig.fs — Bot-Specific Config and Claude CLI Subprocess Layer

**ClaudeConfig type + load() (4 env vars with defaults) + invokeClaudeCli subprocess wrapper with concurrent I/O, CLAUDECODE removal, timeout kill, and clip truncation helper**

## Performance

- **Duration:** ~3 min
- **Started:** 2026-02-20T03:53:44Z
- **Completed:** 2026-02-20T03:56:45Z
- **Tasks:** 2
- **Files modified:** 2

## Accomplishments
- ClaudeConfig.fs created with all required components: ClaudeConfig type, load(), invokeClaudeCli, expandHome, clip
- invokeClaudeCli implements the critical concurrent I/O ordering (both ReadToEndAsync before WaitForExitAsync) to prevent deadlock on large responses
- CLAUDECODE env var removal prevents "cannot be launched inside another Claude Code session" error from Claude CLI
- Bot.Claude.fsproj compile order updated: ClaudeConfig.fs before Program.fs
- dotnet build Bots.sln succeeds — 0 warnings, 0 errors

## Task Commits

Each task was committed atomically:

1. **Task 1: Create ClaudeConfig.fs** - `728714c` (feat)
2. **Task 2: Update Bot.Claude.fsproj compile order** - `45f7a32` (chore)

**Plan metadata:** (see below — docs commit)

## Files Created/Modified
- `src/Bot.Claude/ClaudeConfig.fs` - ClaudeConfig type, load(), invokeClaudeCli, expandHome, clip
- `src/Bot.Claude/Bot.Claude.fsproj` - ClaudeConfig.fs added before Program.fs in compile order

## Decisions Made
- CLAUDECODE env var removal is mandatory: Claude CLI detects it and refuses to launch as a child of another Claude Code session. `psi.Environment.Remove("CLAUDECODE")` is the fix.
- ReadToEndAsync ordering is critical: stdout and stderr reads must start before WaitForExitAsync. Reversed order deadlocks when the pipe buffer (~64KB) fills on long responses — this was already validated in phase 03-01 with Bot.Third's subprocess usage.
- `expandHome` is non-private: Program.fs will use it to expand `~` in paths supplied to the `/cd` command.
- Return type is `Result<string, string>`: Ok(stdout + stderr concatenated) on exit-0 or exit-nonzero, Error("timeout after Xs") on cancellation, Error(ex.Message) on exception.

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None - no external service configuration required for this plan. CLAUDE_BIN, HAMA_CLAUDE_TIMEOUT_SEC, HAMA_MAX_REPLY_CHARS, HAMA_BASE_DIR are read at runtime with hardcoded defaults.

## Next Phase Readiness

- ClaudeConfig.fs is the foundation for all remaining Bot.Claude plans (04-02 through 04-04)
- 04-02 can open ClaudeConfig.fs and immediately use `ClaudeConfig.load()`, `invokeClaudeCli`, and `clip`
- The blocker noted in STATE.md ("validate claude CLI flags before implementation") is partially addressed: the plan specifies `claude -p <prompt> --session-id <uuid>` — this flag set should be validated against the installed binary during 04-02 integration

---
*Phase: 04-claude-bot*
*Completed: 2026-02-20*
