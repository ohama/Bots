---
phase: 03-run-bot
plan: 02
subsystem: bot
tags: [fsharp, docker, alpine, multi-stage-build, containerization]

# Dependency graph
requires:
  - phase: 03-run-bot
    plan: 01
    provides: Bot.Third Program.fs (run handler complete, compiles 0 errors)
  - phase: 02-echo-bot
    plan: 02
    provides: Bot.Hama Dockerfile pattern (runtime:10.0-alpine, repo-root build context)
provides:
  - Bot.Third Dockerfile: multi-stage sdk:10.0 build + runtime:10.0-alpine runtime
  - bot-third Docker image: independently deployable container
affects: []

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "Multi-stage Dockerfile: sdk:10.0 build stage, runtime:10.0-alpine runtime stage"
    - "Build context is repo root — required for COPY Bots.sln and cross-project references"
    - "Project files copied before source — Docker layer cache optimization for NuGet restore"
    - "Framework-dependent publish: ENTRYPOINT [\"dotnet\", \"Bot.Third.dll\"]"

key-files:
  created:
    - src/Bot.Third/Dockerfile
  modified: []

key-decisions:
  - "runtime:10.0-alpine (not aspnet:) — console bot has no ASP.NET dependency; smaller image"
  - "Build context is repo root — COPY Bots.sln . required for ProjectReference resolution"
  - "Bot.Third Dockerfile is a line-for-line copy of Bot.Hama Dockerfile with Bot.Third substituted — identical structure"

patterns-established:
  - "Each bot gets its own Dockerfile at src/Bot.*/Dockerfile, built from repo root"

# Metrics
duration: 1min
completed: 2026-02-20
---

# Phase 3 Plan 02: Bot.Third Dockerfile Summary

**Bot.Third containerized as an independent runtime:10.0-alpine Docker image using the same multi-stage Dockerfile pattern as Bot.Hama — smoke test confirms ENTRYPOINT and Config.load() execution**

## Performance

- **Duration:** ~1 min
- **Started:** 2026-02-20T02:36:02Z
- **Completed:** 2026-02-20T02:37:00Z
- **Tasks:** 2
- **Files modified:** 1

## Accomplishments

- Created `src/Bot.Third/Dockerfile` as a line-for-line copy of `src/Bot.Hama/Dockerfile` with `Bot.Hama` substituted with `Bot.Third`
- `docker build -f src/Bot.Third/Dockerfile -t bot-third .` exits 0 from repo root
- Smoke test confirms ENTRYPOINT is correct: container starts, reaches `Config.load()`, and fails with `InvalidOperationException: Required environment variable not set: SLACK_BOT_TOKEN`
- `bot-hama` and `bot-third` are independent images — Bot.Hama unchanged

## Task Commits

Each task was committed atomically:

1. **Task 1: Create src/Bot.Third/Dockerfile** - `bc4e852` (feat)
2. **Task 2: Build Docker image and smoke test** - no source files modified; Docker image is a build artifact

**Plan metadata:** (docs commit follows)

## Files Created/Modified

- `src/Bot.Third/Dockerfile` - Multi-stage build: sdk:10.0 build stage + runtime:10.0-alpine runtime stage with `ENTRYPOINT ["dotnet", "Bot.Third.dll"]`

## Decisions Made

- `runtime:10.0-alpine` — console app, no ASP.NET dependency; maintains identical pattern to Bot.Hama
- Build context is repo root — `COPY Bots.sln .` is required for `ProjectReference` across `src/` to resolve
- No deviations from Bot.Hama pattern — line-for-line copy with `Bot.Third` substitution

## Smoke Test Output

```
Unhandled exception. System.InvalidOperationException: Required environment variable not set: SLACK_BOT_TOKEN
   at Slack.Common.Config.require@17(String name) in /src/src/Slack.Common/Config.fs:line 19
   at Slack.Common.Config.load() in /src/src/Slack.Common/Config.fs:line 21
   at Bot.Third.Program.main(String[] _arg1) in /src/src/Bot.Third/Program.fs:line 77
```

This confirms: dotnet runtime working, ENTRYPOINT correct, Program.fs compiles and runs to Config.load().

## Verification

- `docker image ls bot-third` — image exists (146MB, 41.3MB content)
- `docker image ls bot-hama` — image exists (146MB, 41.3MB content) — Bot.Hama unchanged
- `docker run --rm bot-third` — reaches ENTRYPOINT, fails at Config.load() with env var error (not binary/image error)

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None.

## Phase 3 Success Criteria Status

All four Phase 3 success criteria are satisfied by 03-01 + 03-02 together:

1. Bot.Third/Program.fs compiles with 0 errors — confirmed in 03-01
2. Run handler dispatches whitelist commands via subprocess — confirmed in 03-01
3. Output truncated at 3000 chars with thread reply — confirmed in 03-01
4. Bot.Third runs as independent executable and Docker container — confirmed in 03-02

## Next Phase Readiness

- Phase 3 complete — Bot.Third is a deployable Docker container with run handler
- Phase 4 (Bot.Claude) can begin: claude CLI integration
- No blockers

---
*Phase: 03-run-bot*
*Completed: 2026-02-20*
