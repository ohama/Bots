# Roadmap: Bots F# Rewrite

## Overview

Port three Python Slack bots (echo, run, claude) to F# on .NET 10, implementing the Slack Socket Mode protocol from scratch without an SDK. The foundation is built once in a shared library, validated cheaply with the echo bot, then progressively layered with subprocess management (run bot), per-thread session state (claude bot), and finally hardened for production with Docker Compose, graceful shutdown, and structured logging.

## Phases

**Phase Numbering:**
- Integer phases (1, 2, 3): Planned milestone work
- Decimal phases (2.1, 2.2): Urgent insertions (marked with INSERTED)

Decimal phases appear between their surrounding integers in numeric order.

- [x] **Phase 1: Shared Library** - Build Slack.Common — the Socket Mode protocol foundation all bots depend on
- [x] **Phase 2: Echo Bot** - Validate the protocol end-to-end with the simplest possible handler
- [x] **Phase 3: Run Bot** - Add whitelisted command execution with subprocess and output truncation
- [x] **Phase 4: Claude Bot** - Add Claude CLI subprocess, per-thread session state, and long-running handler support
- [ ] **Phase 5: Hardening** - Production readiness: Docker Compose, graceful shutdown, structured logging, retry deduplication

## Phase Details

### Phase 1: Shared Library
**Goal**: Slack.Common is built and can connect to Slack Socket Mode, receive envelopes, send ACKs within 3 seconds, and reconnect on disconnect — without any bot-specific handler wired in.
**Depends on**: Nothing (first phase)
**Requirements**: SLIB-01, SLIB-02, SLIB-03, SLIB-04, SOCK-01, SOCK-02, SOCK-03, SOCK-04, SOCK-05, SOCK-06, SOCK-07, SOCK-08
**Success Criteria** (what must be TRUE):
  1. `dotnet build Bots.sln` succeeds with Slack.Common library and three placeholder console app projects compiling without errors
  2. Slack.Common connects to Slack via Socket Mode (apps.connections.open + WebSocket handshake), receives the hello message, and logs connection confirmation to stdout
  3. Any incoming envelope is acknowledged within 3 seconds (before any handler logic runs), preventing Slack retries
  4. When Slack sends a disconnect message, the library obtains a new WebSocket URL and reconnects automatically without crashing
  5. All Slack message variants (hello, events_api, disconnect) are modeled as F# discriminated unions and the WebSocket send path is serialized so concurrent sends never raise InvalidOperationException
**Plans**: 4 plans

Plans:
- [x] 01-01-PLAN.md — Solution scaffold: Bots.sln + Slack.Common library + three empty console app stubs
- [x] 01-02-PLAN.md — Types and config: SlackEnvelope DU, parseEnvelope, Config.load()
- [x] 01-03-PLAN.md — API layer: openConnection (apps.connections.open) and postMessage (chat.postMessage)
- [x] 01-04-PLAN.md — Socket Mode engine: WebSocket receive loop, ACK dispatch, retry suppression, reconnect

### Phase 2: Echo Bot
**Goal**: The echo bot is deployable and correctly replies in-thread to every @mention, validating the full Socket Mode protocol path from event receipt through handler to chat.postMessage.
**Depends on**: Phase 1
**Requirements**: ECHO-01, ECHO-02
**Success Criteria** (what must be TRUE):
  1. Sending @mention to the echo bot in Slack produces a reply in the same thread containing the original message text (bot mention stripped)
  2. `dotnet run --project Echo` starts the bot, connects, and begins processing events; `dotnet publish` produces a self-contained executable that runs standalone
  3. The echo bot Docker image builds successfully (multi-stage, runtime:10.0-alpine base) and the container starts and connects to Slack
**Plans**: 2 plans

Plans:
- [x] 02-01-PLAN.md — Echo handler and Program.fs: wire Slack.Common to a handler that echoes the mention text back in-thread
- [x] 02-02-PLAN.md — Echo bot Dockerfile: multi-stage Alpine build and smoke test

### Phase 3: Run Bot
**Goal**: The run bot executes whitelisted shell commands on demand and returns output to the requesting Slack thread, rejecting any command not on the whitelist.
**Depends on**: Phase 2
**Requirements**: RUN-01, RUN-02, RUN-03, RUN-04
**Success Criteria** (what must be TRUE):
  1. Sending `@run-bot pwd` (or ls, uptime, whoami) in Slack returns the command output as a thread reply within a few seconds
  2. Sending `@run-bot rm -rf /` (or any non-whitelisted command) returns a rejection message, not command execution
  3. Command output longer than 3000 characters is truncated before posting to Slack — no message exceeds the limit
  4. The run bot builds and runs as an independent executable and Docker container, separate from the echo bot
**Plans**: 2 plans

Plans:
- [x] 03-01-PLAN.md — Run handler: whitelist map, dispatchCommand, executeCommand, output truncation, thread reply
- [x] 03-02-PLAN.md — Bot.Third Dockerfile: multi-stage Alpine build and smoke test

### Phase 4: Claude Bot
**Goal**: The claude bot invokes the Claude CLI for each @mention, maintains per-thread session continuity, supports /cd and /pwd commands, and handles long-running calls correctly — without duplicate execution or hanging indefinitely.
**Depends on**: Phase 3
**Requirements**: CLDE-01, CLDE-02, CLDE-03, CLDE-04, CLDE-05, CLDE-06, CLDE-07, CLDE-08, CLDE-09
**Success Criteria** (what must be TRUE):
  1. Sending @mention to the claude bot returns a Claude CLI response in the same Slack thread, with session continuity across messages in that thread (Claude remembers prior turns)
  2. Sending two messages to the same thread simultaneously results in only one being processed at a time — the second waits or is rejected, never spawning a duplicate subprocess
  3. Claude CLI calls that run longer than 120 seconds are terminated and the thread receives a timeout reply
  4. Sending `/cd /tmp` changes the working directory for that thread; subsequent `/pwd` returns `/tmp`; other threads are unaffected
  5. Responses longer than 3500 characters are truncated before posting to Slack
**Plans**: 4 plans

Plans:
- [x] 04-01-PLAN.md — ClaudeConfig + invokeClaudeCli: env-var config, subprocess with CLAUDECODE removal, concurrent I/O, CancellationTokenSource timeout
- [x] 04-02-PLAN.md — SessionState: UUID5 session IDs, ClaudeState record, ConcurrentDictionary session guard
- [x] 04-03-PLAN.md — Program.fs: claudeHandler with /cd, /pwd, Claude invocation, session guard, clip, main entry point
- [x] 04-04-PLAN.md — Dockerfile and integration validation: Docker build, live Slack interaction, end-to-end test

### Phase 5: Hardening
**Goal**: All three bots run reliably under Docker Compose, shut down cleanly on SIGTERM, deduplicate Slack retry events, and emit structured operational logs — production-ready.
**Depends on**: Phase 4
**Requirements**: INFR-01, INFR-02, INFR-03, INFR-04
**Success Criteria** (what must be TRUE):
  1. `docker compose up` starts all three bots; each connects independently and processes events; `docker compose down` stops all three cleanly
  2. Sending SIGTERM to any running bot causes it to close the WebSocket with close code 1000 and exit cleanly (no error log, no abrupt disconnect)
  3. When Slack retries an event (retry_attempt > 0), the bot sends an ACK but does not execute the handler again — no duplicate command execution or duplicate Claude subprocess
  4. Connection, ACK, and error events appear in stdout as structured log lines (readable by `docker compose logs`) with enough context to diagnose connection issues
**Plans**: TBD

Plans:
- [ ] 05-01: Retry deduplication — formalize retry_attempt check in Slack.Common receive loop
- [ ] 05-02: Graceful shutdown — SIGTERM handler, WebSocket close code 1000, CancellationToken threading
- [ ] 05-03: Docker Compose — docker-compose.yml for all three bots, env var documentation
- [ ] 05-04: Structured logging — connection/ACK/error events to stdout

## Progress

**Execution Order:**
Phases execute in numeric order: 1 → 2 → 3 → 4 → 5

| Phase | Plans Complete | Status | Completed |
|-------|----------------|--------|-----------|
| 1. Shared Library | 4/4 | Complete ✓ | 2026-02-20 |
| 2. Echo Bot | 2/2 | Complete ✓ | 2026-02-20 |
| 3. Run Bot | 2/2 | Complete ✓ | 2026-02-20 |
| 4. Claude Bot | 4/4 | Complete ✓ | 2026-02-20 |
| 5. Hardening | 0/4 | Not started | - |
