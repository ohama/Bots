---
phase: 05-hardening
verified: 2026-02-20T05:00:00Z
status: passed
score: 4/4 must-haves verified
re_verification: false
---

# Phase 5: Hardening Verification Report

**Phase Goal:** All three bots run reliably under Docker Compose, shut down cleanly on SIGTERM, deduplicate Slack retry events, and emit structured operational logs — production-ready.
**Verified:** 2026-02-20T05:00:00Z
**Status:** passed
**Re-verification:** No — initial verification

## Goal Achievement

### Observable Truths

| #  | Truth                                                                                                        | Status     | Evidence                                                                                                   |
|----|--------------------------------------------------------------------------------------------------------------|------------|------------------------------------------------------------------------------------------------------------|
| 1  | `docker compose up` starts all three bots; each connects independently; `docker compose down` stops cleanly | VERIFIED   | compose.yaml defines bot-hama, bot-third, bot-claude with env_file, restart: unless-stopped, stop_grace_period: 15s |
| 2  | SIGTERM causes WebSocket close with code 1000 and clean exit                                                 | VERIFIED   | All three Program.fs files have PosixSignalRegistration + ctx.Cancel <- true + cts.Cancel(); SocketEngine.fs has CloseAsync(NormalClosure, CancellationToken.None) in cancellation path |
| 3  | Slack retry events (retry_attempt > 0) are ACKed but handler is not re-executed                              | VERIFIED   | SocketEngine.fs lines 154-163: `let isRetry = envelope.retry_attempt |> Option.exists (fun n -> n > 0)` gates handler invocation |
| 4  | Connection, ACK, and error events appear as structured key=value log lines                                    | VERIFIED   | All 12 printfn/eprintfn lines in SocketEngine.fs use event=xxx key=value format (event=connecting, event=connected, event=ack_sent, event=disconnect, event=retry_suppressed, event=server_close, event=receive_error, event=connect_failed, event=parse_error, event=handler_error, event=closed, event=close_failed) |

**Score:** 4/4 truths verified

### Required Artifacts

| Artifact                              | Expected                                                        | Status    | Details                                                                 |
|---------------------------------------|-----------------------------------------------------------------|-----------|-------------------------------------------------------------------------|
| `src/Slack.Common/SocketEngine.fs`    | CloseAsync(NormalClosure) on shutdown + structured event= logs  | VERIFIED  | 187 lines; CloseAsync at line 180 with CancellationToken.None; all logs use event= format; retry_attempt check at line 154 |
| `src/Bot.Hama/Program.fs`            | PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true    | VERIFIED  | 41 lines; PosixSignalRegistration at line 33; ctx.Cancel <- true at line 36; open System.Runtime.InteropServices at line 5 |
| `src/Bot.Third/Program.fs`           | PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true    | VERIFIED  | 91 lines; PosixSignalRegistration at line 83; ctx.Cancel <- true at line 86 |
| `src/Bot.Claude/Program.fs`          | PosixSignalRegistration.Create(SIGTERM) + ctx.Cancel <- true    | VERIFIED  | 102 lines; PosixSignalRegistration at line 94; ctx.Cancel <- true at line 97 |
| `compose.yaml`                        | Three services: env_file, restart: unless-stopped, stop_grace_period: 15s, claude bind mount | VERIFIED  | 35 lines; all three services present; stop_grace_period: 15s on each; bot-claude has bind mount for /usr/local/bin/claude |
| `.env.hama.example`                  | Template with SLACK_BOT_TOKEN, SLACK_APP_TOKEN                  | VERIFIED  | 4 lines; both variables present with placeholder values                  |
| `.env.third.example`                 | Template with SLACK_BOT_TOKEN, SLACK_APP_TOKEN                  | VERIFIED  | 4 lines; both variables present                                         |
| `.env.claude.example`                | Template with SLACK_BOT_TOKEN, SLACK_APP_TOKEN, CLAUDE_BIN, HAMA_BASE_DIR | VERIFIED  | 8 lines; all four variables present including CLAUDE_BIN=/usr/local/bin/claude |
| `.gitignore`                         | Protects .env.hama, .env.third, .env.claude from commit         | VERIFIED  | Lines 2-4: explicit entries for .env.hama, .env.third, .env.claude      |
| `src/Bot.Hama/Dockerfile`            | Alpine multi-stage image (INFR-01)                              | VERIFIED  | Line 15: FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime   |
| `src/Bot.Third/Dockerfile`           | Alpine multi-stage image (INFR-01)                              | VERIFIED  | Line 15: FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime   |
| `src/Bot.Claude/Dockerfile`          | Alpine multi-stage image (INFR-01)                              | VERIFIED  | Line 15: FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime   |

### Key Link Verification

| From                                  | To                               | Via                                          | Status    | Details                                                                                         |
|---------------------------------------|----------------------------------|----------------------------------------------|-----------|-------------------------------------------------------------------------------------------------|
| PosixSignalRegistration handler       | CancellationTokenSource.Cancel() | ctx.Cancel <- true; cts.Cancel()             | WIRED     | All three Program.fs files; ctx.Cancel <- true suppresses OS immediate kill; cts.Cancel() propagates token |
| SocketEngine outer while loop exit    | ws.CloseAsync                    | else branch after ct.IsCancellationRequested | WIRED     | SocketEngine.fs lines 174-186; CloseAsync(NormalClosure, CancellationToken.None) in else branch; ws still in scope inside the loop body |
| SocketEngine retry check              | handler suppressed               | Option.exists (fun n -> n > 0)               | WIRED     | Lines 154-163; isRetry gates the `do! handler envelope` call; ACK is sent regardless (line 149) |
| compose.yaml env_file                 | .env.hama / .env.third / .env.claude | env_file: .env.hama etc.                 | WIRED     | Each service references its dedicated env file; example templates committed; real files gitignored |
| compose.yaml bot-claude volumes       | host claude binary               | bind mount source → target /usr/local/bin/claude | WIRED | Bind mount defined at lines 27-31; read_only: true; second mount for ~/.claude auth state      |
| .gitignore                            | .env.hama, .env.third, .env.claude | explicit entries on lines 2-4             | WIRED     | Confirmed; compose.yaml contains no real credentials (no xoxb-/xapp- tokens)                   |

### Requirements Coverage

| Requirement | Description                                            | Status     | Supporting Truths                                         |
|-------------|--------------------------------------------------------|------------|-----------------------------------------------------------|
| INFR-01     | Alpine-based .NET runtime Docker images (multi-stage)  | SATISFIED  | All three Dockerfiles: runtime:10.0-alpine as runtime stage |
| INFR-02     | Docker Compose orchestrates all three bots             | SATISFIED  | compose.yaml verified: three services, env_file, restart policy, stop_grace_period |
| INFR-03     | SIGTERM causes WebSocket close code 1000               | SATISFIED  | PosixSignalRegistration + ctx.Cancel <- true in all three bots; CloseAsync(NormalClosure, CancellationToken.None) in SocketEngine |
| INFR-04     | Structured stdout logging for connection/ACK/error     | SATISFIED  | All 12 SocketEngine log lines use event=xxx key=value format |

### Anti-Patterns Found

| File | Line | Pattern | Severity | Impact |
|------|------|---------|----------|--------|
| None | —    | —       | —        | No TODO, FIXME, placeholder, empty handler, or stub patterns found in any phase 5 artifact |

### Human Verification Required

The following items require live runtime testing that cannot be verified statically:

#### 1. SIGTERM Clean Exit Test

**Test:** Start any bot via `docker compose up bot-hama`, confirm it logs `event=connected`, then run `docker compose stop bot-hama` and observe the container logs.
**Expected:** Container logs show `event=closed code=1000` before the container exits; `docker inspect` shows exit code 0 or 143 (not 137 which indicates SIGKILL).
**Why human:** WebSocket state at shutdown (Open vs already Closed) depends on Slack's connection state at the moment of SIGTERM. Static analysis confirms the code path exists; runtime confirms it executes.

#### 2. Retry Deduplication Test

**Test:** Send an `@mention` to any bot and use Slack's retry mechanism (or manually simulate a retry by observing retry_attempt in Slack debug logs).
**Expected:** Bot logs show `event=retry_suppressed envelope_id=XXX` for the retry; Slack thread shows only one reply (not two identical replies from the same event).
**Why human:** Slack's retry behavior depends on network conditions. The code path is verified; runtime confirms Slack actually delivers retry_attempt > 0.

#### 3. Docker Compose Full Stack Test

**Test:** Run `docker compose up -d` (requires populated .env.hama, .env.third, .env.claude files), then observe `docker compose logs` for all three bots.
**Expected:** All three bots log `event=connected num_connections=N` within 30 seconds; `docker compose down` causes all three to exit with code 0 or 143.
**Why human:** Requires real Slack credentials and live network access; structural verification confirms the wiring.

### Gaps Summary

No gaps. All four observable truths are verified against the actual codebase:

- SocketEngine.fs (187 lines) is fully implemented with CloseAsync in the correct scope (inside the outer while loop body, in the else branch of the reconnect delay), using CancellationToken.None as required, and all 12 log lines use structured event=xxx format.
- All three Program.fs files register PosixSignal.SIGTERM with the critical ctx.Cancel <- true detail that suppresses OS immediate kill.
- The retry_attempt guard correctly gates handler invocation (not ACK) at SocketEngine.fs lines 154-163.
- compose.yaml is complete and well-formed: three services with env_file isolation, restart: unless-stopped, stop_grace_period: 15s, and the bot-claude bind mounts for the claude binary and auth directory.
- Credential protection is in place: .gitignore protects .env.hama/third/claude; compose.yaml references no secrets directly.
- The solution builds cleanly: `dotnet build Bots.sln` produces 0 errors, 0 warnings.

---

_Verified: 2026-02-20T05:00:00Z_
_Verifier: Claude (gsd-verifier)_
