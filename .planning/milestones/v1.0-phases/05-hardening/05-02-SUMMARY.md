---
phase: 05-hardening
plan: 02
subsystem: infra
tags: [docker, docker-compose, env-file, gitignore, credentials, bind-mount]

# Dependency graph
requires:
  - phase: 04-claude-bot
    provides: Bot.Claude Dockerfile and compiled binary dependency on host claude CLI
  - phase: 02-echo-bot
    provides: Bot.Hama Dockerfile
  - phase: 03-run-bot
    provides: Bot.Third Dockerfile
provides:
  - compose.yaml orchestrating all three bots as independent Docker Compose services
  - per-bot env_file credential isolation (.env.hama, .env.third, .env.claude)
  - bind mount for host claude binary into bot-claude container
  - gitignore protection for real credential files
  - example credential templates for all three bots
affects: [deployment, operations, onboarding]

# Tech tracking
tech-stack:
  added: [docker-compose]
  patterns: [env_file per service for credential isolation, bind mount for host binary, stop_grace_period for graceful shutdown]

key-files:
  created:
    - compose.yaml
    - .env.hama.example
    - .env.third.example
    - .env.claude.example
    - .gitignore
  modified: []

key-decisions:
  - "env_file per service (not shared) — each bot has independent credentials, matching separate Slack app registrations"
  - "bind mount for /Users/ohama/.local/bin/claude — host claude binary consumed read-only; not bundled in image"
  - "bind mount for /Users/ohama/.claude — host claude config dir mounted into container for auth persistence"
  - "stop_grace_period: 15s — allows Socket Mode disconnect and in-flight message completion before SIGKILL"
  - "restart: unless-stopped — auto-restart on crash, but not after explicit docker compose down"
  - ".gitignore protects .env.hama, .env.third, .env.claude; also covers .NET bin/obj/publish and .DS_Store"

patterns-established:
  - "env_file pattern: each service loads credentials from a dedicated .env.<name> file, never hardcoded in compose.yaml"
  - "example file pattern: .env.<name>.example committed as template; .env.<name> gitignored (real credentials)"

# Metrics
duration: 1min
completed: 2026-02-20
---

# Phase 5 Plan 02: Docker Compose Orchestration Summary

**compose.yaml with three independently-credentialed services, host claude binary bind mount, and gitignore credential protection**

## Performance

- **Duration:** ~1 min
- **Started:** 2026-02-20T04:34:53Z
- **Completed:** 2026-02-20T04:35:46Z
- **Tasks:** 1 of 1
- **Files modified:** 5 created

## Accomplishments

- compose.yaml defines bot-hama, bot-third, and bot-claude as independent services with per-bot env_file, restart: unless-stopped, stop_grace_period: 15s
- bot-claude service includes bind mounts for host claude binary (/Users/ohama/.local/bin/claude) and ~/.claude config directory
- Three .env.*.example templates committed with placeholder values and descriptive comments
- .gitignore created protecting real credential files (.env.hama, .env.third, .env.claude) and .NET build artifacts
- docker compose config --quiet validated successfully (exit 0) with stub env files

## Task Commits

Each task was committed atomically:

1. **Task 1: Create compose.yaml, env example files, and .gitignore** - `1e97edd` (chore)

**Plan metadata:** (docs commit follows)

## Files Created/Modified

- `compose.yaml` - Docker Compose definition: three services with env_file, restart policy, graceful stop, claude bind mounts
- `.env.hama.example` - Bot.Hama credential template (SLACK_BOT_TOKEN, SLACK_APP_TOKEN)
- `.env.third.example` - Bot.Third credential template (SLACK_BOT_TOKEN, SLACK_APP_TOKEN)
- `.env.claude.example` - Bot.Claude credential/config template (SLACK tokens + CLAUDE_BIN, HAMA_BASE_DIR, optional overrides)
- `.gitignore` - Credential file protection + .NET build output + macOS artifacts

## Decisions Made

- **env_file per service** (not environment block): keeps secrets out of compose.yaml entirely; each file maps to one Slack app registration
- **Bind mount for claude binary** (not bundle in image): host claude is installed and updated independently; read_only: true prevents container writes
- **Bind mount for ~/.claude config dir**: claude CLI needs auth state from host to avoid re-login inside container
- **stop_grace_period: 15s**: gives Socket Mode time to send goodbye and finish any in-flight ACK/postMessage before SIGKILL
- **restart: unless-stopped**: service survives crashes and host reboots, but `docker compose down` is honored cleanly

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

Before running `docker compose up`, the operator must:

1. Copy `.env.hama.example` to `.env.hama` and fill in real SLACK_BOT_TOKEN and SLACK_APP_TOKEN
2. Copy `.env.third.example` to `.env.third` and fill in real tokens
3. Copy `.env.claude.example` to `.env.claude` and fill in real tokens; set CLAUDE_BIN and HAMA_BASE_DIR if different from defaults
4. Ensure `/Users/ohama/.local/bin/claude` exists on the host (claude CLI installed)

## Next Phase Readiness

- compose.yaml is ready for `docker compose up` once real .env files are populated
- All three Dockerfiles already built and tested in their respective phases
- No blockers for plan 05-03 (graceful shutdown / SIGTERM handling)

---
*Phase: 05-hardening*
*Completed: 2026-02-20*
