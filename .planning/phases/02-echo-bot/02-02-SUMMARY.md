---
phase: 02-echo-bot
plan: 02
subsystem: infra
tags: [docker, dotnet, fsharp, alpine, multi-stage]

# Dependency graph
requires:
  - phase: 02-echo-bot
    provides: Bot.Hama Program.fs echo handler — the binary being containerized

provides:
  - src/Bot.Hama/Dockerfile producing ~146 MB runtime:10.0-alpine image
  - Multi-stage build: sdk:10.0 build stage + runtime:10.0-alpine runtime stage
  - NuGet restore layer caching (project files copied before source)
  - Framework-dependent publish pattern for .NET 10 F# bot

affects:
  - 03-run-bot (same Dockerfile pattern: sdk:10.0 + runtime:10.0-alpine, repo-root context)
  - 04-claude-bot (same Dockerfile pattern)

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "Multi-stage Dockerfile: sdk:10.0 build + runtime:10.0-alpine runtime"
    - "Repo-root build context: COPY Bots.sln enables ProjectReference resolution"
    - "NuGet layer cache: copy .fsproj files + restore before COPY source"
    - "Framework-dependent publish: no -r linux-musl-x64 or --self-contained"

key-files:
  created:
    - src/Bot.Hama/Dockerfile
  modified: []

key-decisions:
  - "runtime:10.0-alpine (not aspnet:10.0-alpine) — Bot.Hama has no ASP.NET dependency"
  - "Repo-root build context required for COPY Bots.sln and ProjectReference resolution"
  - "Framework-dependent publish — smaller image than self-contained, runtime provides .NET"

patterns-established:
  - "Dockerfile pattern: sdk:10.0 build + runtime:10.0-alpine runtime — reuse for Bot.Run and Bot.Claude"
  - "Layer order: project files + restore FIRST, then source + publish (Docker cache optimization)"

# Metrics
duration: 1min
completed: 2026-02-20
---

# Phase 2 Plan 2: Bot.Hama Dockerfile Summary

**Two-stage Alpine Dockerfile (sdk:10.0 build + runtime:10.0-alpine runtime) producing 146 MB image; smoke test confirms ENTRYPOINT reached and Config.load fails on missing env vars as expected**

## Performance

- **Duration:** 1 min
- **Started:** 2026-02-20T02:11:08Z
- **Completed:** 2026-02-20T02:11:44Z
- **Tasks:** 2
- **Files modified:** 1

## Accomplishments

- Created `src/Bot.Hama/Dockerfile` with NuGet-cache-optimized multi-stage build
- `docker build -f src/Bot.Hama/Dockerfile -t bot-hama .` exits 0 from repo root
- Image size is exactly 146 MB (within 100–200 MB target)
- Smoke test: `docker run --rm bot-hama` reaches entry point, raises `InvalidOperationException: Required environment variable not set: SLACK_BOT_TOKEN` — proves dotnet runtime, ENTRYPOINT, and Config.load all work correctly
- Phase 2 success criterion 3 (echo bot containerized) met

## Task Commits

Each task was committed atomically:

1. **Task 1: Create src/Bot.Hama/Dockerfile** - `ec1966e` (feat)
2. **Task 2: Smoke test** - read-only verification, no code changes

**Plan metadata:** _(docs commit follows)_

## Files Created/Modified

- `src/Bot.Hama/Dockerfile` — Multi-stage Alpine build: sdk:10.0 build stage with NuGet layer caching, runtime:10.0-alpine runtime stage, ENTRYPOINT ["dotnet", "Bot.Hama.dll"]

## Decisions Made

- Used `runtime:10.0-alpine` (not `aspnet:10.0-alpine`) — Bot.Hama is a console app with no ASP.NET dependency; runtime image is smaller
- Build context is repo root (not `src/Bot.Hama/`) — required so `COPY Bots.sln .` and `COPY src/Slack.Common/` resolve the ProjectReference in Bot.Hama.fsproj
- No `.dockerignore` added — per plan constraints

## Deviations from Plan

None — plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None — no external service configuration required.

## Next Phase Readiness

- Phase 2 complete: all three success criteria met
  1. Program.fs echo handler (02-01)
  2. Build passes (verified in 02-01)
  3. Docker image built and starts (02-02)
- Dockerfile pattern established: sdk:10.0 + runtime:10.0-alpine, repo-root context, framework-dependent publish — reuse for Bot.Run (03) and Bot.Claude (04)
- Ready for Phase 3 planning

---
*Phase: 02-echo-bot*
*Completed: 2026-02-20*
