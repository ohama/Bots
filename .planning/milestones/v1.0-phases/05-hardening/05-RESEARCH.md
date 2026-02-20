# Phase 5: Hardening - Research

**Researched:** 2026-02-20
**Domain:** Docker Compose orchestration, SIGTERM/POSIX signal handling, WebSocket graceful close, structured logging
**Confidence:** HIGH

## Summary

Phase 5 wraps three already-containerized F# bots into a Docker Compose file and hardens them for production operation. Four concerns drive all of the work: unified multi-container startup/shutdown (INFR-02), clean WebSocket close-code 1000 on SIGTERM (INFR-03), Slack retry deduplication (already done in SocketEngine.fs), and structured stdout log lines readable by `docker compose logs` (INFR-04).

The biggest surprise in this phase is a .NET 10 breaking change: the runtime no longer installs a default SIGTERM handler on Unix. With the existing `Console.CancelKeyPress.Add(...)` in all three bot `main` functions, Ctrl+C (SIGINT) is caught correctly, but `docker stop` sends SIGTERM — which the runtime now passes directly to the OS default handler (immediate kill). Every bot's `main` must be augmented with a `PosixSignalRegistration` for SIGTERM that cancels the shared `CancellationTokenSource`, and the SocketEngine must call `ws.CloseAsync(NormalClosure, ...)` before the `runAsync` task returns. Additionally, the SocketEngine's receive loop has a subtlety: cancelling the `CancellationToken` that was passed to `ReceiveAsync` puts the socket in `Aborted` state and prevents `CloseAsync` from working — so the shutdown path must use a separate `CancellationToken` (or `CancellationToken.None`) for the close call itself.

Docker Compose configuration is straightforward: one `compose.yaml` at the repo root, three services, `env_file` for credentials, `restart: unless-stopped`, and `stop_grace_period` set to something larger than the WebSocket close handshake (e.g. 15 s). Bot.Claude needs a bind mount for the host `claude` binary and, optionally, the home directory for session persistence.

**Primary recommendation:** Add `PosixSignalRegistration.Create(PosixSignal.SIGTERM, ...)` to all three bot `main` functions, update `SocketEngine.runAsync` to call `ws.CloseAsync` on cancellation with `CancellationToken.None`, and write a single `compose.yaml` with `env_file`, `restart: unless-stopped`, and `stop_grace_period: 15s`.

## Standard Stack

### Core

| Tool/Library | Version | Purpose | Why Standard |
|---|---|---|---|
| Docker Compose | v2 / Compose Spec | Multi-container orchestration | Built into Docker Desktop and Docker Engine; `compose.yaml` is the current preferred filename |
| `System.Runtime.InteropServices.PosixSignalRegistration` | .NET 6+ (built-in) | POSIX signal handling (SIGTERM, SIGINT) | The only correct way to handle SIGTERM in .NET 10 console apps; replaces `AppDomain.ProcessExit` on Unix |
| `System.Net.WebSockets.ClientWebSocket.CloseAsync` | .NET built-in | WebSocket close handshake with code 1000 | Standard .NET API; `WebSocketCloseStatus.NormalClosure` maps to close code 1000 |
| `printfn` / `eprintfn` | F# built-in | stdout/stderr logging | Docker captures everything written to stdout and stderr; no extra library needed for structured text lines |

### Supporting

| Tool | Version | Purpose | When to Use |
|---|---|---|---|
| `env_file` (Compose attribute) | Compose Spec | Inject per-bot credentials from `.env` files | For `SLACK_BOT_TOKEN`, `SLACK_APP_TOKEN`, `CLAUDE_BIN`, `HAMA_BASE_DIR`, etc. |
| Bind mount (`type: bind`) | Compose Spec | Mount host `claude` binary into Bot.Claude container | Bot.Claude Dockerfile deliberately does not bundle the `claude` CLI; it must be mounted from the host |
| `stop_grace_period` (Compose attribute) | Compose Spec | Give containers time to close WebSocket before SIGKILL | Default is 10 s; set to 15 s to cover the WebSocket close handshake plus any in-flight ACK |
| `restart: unless-stopped` | Compose Spec | Automatic restart on crash, but respects `docker compose down` | Preferred for long-running bot services; `on-failure` would not restart on SIGTERM, `always` restarts even after explicit stop |

### Alternatives Considered

| Instead of | Could Use | Tradeoff |
|---|---|---|
| `PosixSignalRegistration` (SIGTERM) | `AppDomain.ProcessExit` | `ProcessExit` is no longer fired by the .NET 10 runtime on SIGTERM; do not use for SIGTERM |
| Plain `printfn` with a prefix | Serilog / Microsoft.Extensions.Logging JSON provider | MEL + AddJsonConsole produces machine-parseable JSON but requires a NuGet package and DI setup; overkill for three bots; plain structured text with consistent prefixes is sufficient for `docker compose logs` |
| `compose.yaml` in repo root | Per-service Dockerfiles only | Compose is required; the three bots are independent processes that must all start/stop together |

## Architecture Patterns

### Recommended Project Structure

```
/bots/                        # repo root (build context for all Dockerfiles)
├── compose.yaml              # NEW — Docker Compose file
├── .env.hama                 # NEW — Bot.Hama credentials (gitignored)
├── .env.third                # NEW — Bot.Third credentials (gitignored)
├── .env.claude               # NEW — Bot.Claude credentials + config (gitignored)
├── Makefile                  # existing — add compose-up / compose-down targets
├── Bots.sln
└── src/
    ├── Slack.Common/
    │   └── SocketEngine.fs   # MODIFIED — graceful CloseAsync on cancellation
    ├── Bot.Hama/
    │   └── Program.fs        # MODIFIED — add PosixSignalRegistration for SIGTERM
    ├── Bot.Third/
    │   └── Program.fs        # MODIFIED — add PosixSignalRegistration for SIGTERM
    └── Bot.Claude/
        └── Program.fs        # MODIFIED — add PosixSignalRegistration for SIGTERM
```

### Pattern 1: SIGTERM Handler with PosixSignalRegistration (.NET 10)

**What:** Register a POSIX signal handler that cancels the `CancellationTokenSource` shared with the SocketEngine, triggering the existing clean-shutdown path.
**When to use:** Required for all three bot `main` functions targeting .NET 10 on Linux containers.

```fsharp
// Source: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/10.0/sigterm-signal-handler
open System.Runtime.InteropServices

[<EntryPoint>]
let main _ =
    let config = Config.load()
    use http = new HttpClient()
    use cts = new CancellationTokenSource()

    // SIGINT (Ctrl+C) — already in all three bots
    Console.CancelKeyPress.Add(fun args -> args.Cancel <- true; cts.Cancel())

    // SIGTERM (docker stop) — REQUIRED for .NET 10; no longer handled by the runtime
    use _sigterm =
        PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            fun ctx ->
                ctx.Cancel <- true   // prevent OS default (immediate kill)
                cts.Cancel())

    printfn "[Bot.Hama] Starting echo bot..."
    SocketEngine.runAsync http config (echoHandler http config) cts.Token |> _.Wait()
    0
```

**Critical detail:** `ctx.Cancel <- true` prevents the OS from immediately terminating the process after the handler returns, giving the bot time to complete the graceful shutdown path.

### Pattern 2: WebSocket Graceful Close in SocketEngine

**What:** After `ct.IsCancellationRequested` breaks the outer receive loop, call `ws.CloseAsync` using `CancellationToken.None` (not `ct`, which is already cancelled).
**When to use:** In `SocketEngine.runAsync`, in the exit path after the while-loop condition `ct.IsCancellationRequested` becomes true.

```fsharp
// Source: https://mcguirev10.com/2019/08/17/how-to-close-websocket-correctly.html
// Source: https://learn.microsoft.com/en-us/dotnet/api/system.net.websockets.websocket.closeasync

// After the outer while loop exits due to ct.IsCancellationRequested:
if ws.State = WebSocketState.Open || ws.State = WebSocketState.CloseReceived then
    try
        // Use CancellationToken.None — ct is already cancelled;
        // passing ct here would cause OperationCanceledException immediately
        do! ws.CloseAsync(
                WebSocketCloseStatus.NormalClosure,
                "shutdown",
                CancellationToken.None)
        printfn "[SocketEngine] WebSocket closed cleanly (code 1000)"
    with ex ->
        eprintfn "[SocketEngine] CloseAsync failed: %s" ex.Message
```

**Critical detail:** Do NOT cancel the `CancellationToken` passed to `ReceiveAsync` while a `CloseAsync` is intended. If `ReceiveAsync` sees a cancelled token, `ws.State` transitions to `Aborted` and `CloseAsync` will fail. The current SocketEngine code handles this naturally: the `while connected && ... && not ct.IsCancellationRequested` guard exits the inner loop cleanly before the close call.

### Pattern 3: compose.yaml Service Definition

**What:** Single Compose file at repo root. Three independent services with no `depends_on` (bots connect independently to Slack). Separate `env_file` per bot.

```yaml
# Source: https://docs.docker.com/reference/compose-file/services/
name: bots

services:
  bot-hama:
    build:
      context: .
      dockerfile: src/Bot.Hama/Dockerfile
    restart: unless-stopped
    stop_grace_period: 15s
    env_file: .env.hama

  bot-third:
    build:
      context: .
      dockerfile: src/Bot.Third/Dockerfile
    restart: unless-stopped
    stop_grace_period: 15s
    env_file: .env.third

  bot-claude:
    build:
      context: .
      dockerfile: src/Bot.Claude/Dockerfile
    restart: unless-stopped
    stop_grace_period: 15s
    env_file: .env.claude
    volumes:
      # claude CLI is not bundled in image — mount from host
      - type: bind
        source: /Users/ohama/.local/bin/claude
        read_only: true
        target: /usr/local/bin/claude
      # Optional: mount home dir for claude session persistence across restarts
      - type: bind
        source: /Users/ohama
        target: /root
```

### Pattern 4: Structured Log Lines for `docker compose logs`

**What:** Consistent `[ServiceName] [Event] key=value key=value` format on stdout. Docker Compose prefixes each line with the service name and timestamp automatically.
**When to use:** All log calls in SocketEngine.fs and bot Program.fs files.

```fsharp
// Current format (adequate for human reading):
printfn "[SocketEngine] Connected (num_connections: %d)" payload.num_connections

// Recommended structured format (same library, more machine-friendly):
printfn "[SocketEngine] event=connected num_connections=%d" payload.num_connections
printfn "[SocketEngine] event=ack_sent envelope_id=%s" envelope.envelope_id
printfn "[SocketEngine] event=retry_suppressed envelope_id=%s" envelope.envelope_id
printfn "[SocketEngine] event=disconnect reason=%s" payload.reason
eprintfn "[SocketEngine] event=receive_error error=%s" ex.Message
```

**docker compose logs format:** Docker attaches `service | TIMESTAMP` prefix to each captured stdout/stderr line automatically. The log lines need only be self-describing; no JSON or MEL is required for this project.

### Anti-Patterns to Avoid

- **Using `ct` (already-cancelled token) for `CloseAsync`:** Results in `OperationCanceledException` thrown immediately; the WebSocket never sends the close frame, producing close code 1006 (abnormal) on the Slack side instead of 1000 (normal).
- **Using `AppDomain.ProcessExit` for SIGTERM on .NET 10:** The event is no longer raised by the runtime on Unix. If you rely on it, `docker stop` kills the process immediately with no clean-up.
- **Shell-form ENTRYPOINT in Dockerfile:** `ENTRYPOINT dotnet Bot.Hama.dll` (shell form) wraps the process in `/bin/sh -c`, making `/bin/sh` PID 1. Signals reach `/bin/sh` but are not forwarded. The existing Dockerfiles already use exec/JSON array form (`ENTRYPOINT ["dotnet", "Bot.Hama.dll"]`) — do not change this.
- **Using `restart: always`:** Causes the container to restart even after explicit `docker compose down`, requiring a `docker compose stop` before every redeploy. Use `unless-stopped`.
- **Hardcoding token values in compose.yaml:** Compose files may be committed to git. Keep all credentials in `.env.*` files that are gitignored.

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---|---|---|---|
| POSIX signal handling | Custom P/Invoke `sigaction` wrappers | `PosixSignalRegistration.Create` (.NET 6+) | Built into the runtime; handles signal mask, re-entrancy, and thread safety |
| WebSocket close handshake | Manual send of close frame bytes | `ws.CloseAsync(WebSocketCloseStatus.NormalClosure, ...)` | The handshake is stateful (CloseSent → CloseReceived → Closed); `CloseAsync` manages the state machine |
| Multi-container startup | Shell scripts with `sleep` or polling loops | Docker Compose `compose.yaml` | Compose manages start order, signals, log aggregation, and restart policies natively |
| Structured log routing | Sidecar log shippers, logging libraries | `printfn` to stdout, let Docker capture | Docker's json-file log driver captures stdout/stderr; `docker compose logs` aggregates them with service name prefix |
| Retry deduplication | In-memory `HashSet<string>` of seen `envelope_id`s | Already implemented: `retry_attempt > 0` check in SocketEngine.fs | The current approach is correct; `envelope_id` dedup by HashSet would require bounded eviction logic |

**Key insight:** All five problems have existing runtime/platform solutions. Building custom solutions for signal handling or WebSocket close in particular is error-prone due to the underlying state machines.

## Common Pitfalls

### Pitfall 1: SIGTERM Ignored on .NET 10 (Breaking Change)

**What goes wrong:** `docker stop` sends SIGTERM; the bot does not shut down within 10 seconds; Docker sends SIGKILL; the process exits with code 137; the WebSocket is abruptly closed; Slack receives no close frame.
**Why it happens:** .NET 10 removed the default SIGTERM handler (released June 2025). `AppDomain.ProcessExit` is not raised. Console.CancelKeyPress only handles SIGINT (Ctrl+C), not SIGTERM.
**How to avoid:** Add `PosixSignalRegistration.Create(PosixSignal.SIGTERM, ...)` that calls `cts.Cancel()` with `ctx.Cancel <- true` in all three bot `main` functions.
**Warning signs:** Container exits with code 137 (SIGKILL) instead of 0 or 143 (SIGTERM graceful); "WebSocket closed abnormally" in Slack's Socket Mode dashboard.

### Pitfall 2: CancellationToken Passed to ReceiveAsync — Aborts the Socket

**What goes wrong:** When shutdown cancels `ct`, the `ReceiveAsync` call throws `WebSocketException` and sets `ws.State = Aborted`. A subsequent `CloseAsync` call fails silently or throws, and close code 1000 is never sent.
**Why it happens:** .NET's `ClientWebSocket` has a long-standing design: cancelling the token on `ReceiveAsync` aborts the socket rather than completing it cleanly.
**How to avoid:** In SocketEngine.fs, the inner `while connected && ws.State = WebSocketState.Open && not ct.IsCancellationRequested` guard exits the loop before `ct` is cancelled (the condition is checked first). The `CloseAsync` call that follows must use `CancellationToken.None`. Verify that the shutdown path does not cancel `ct` _while_ `ReceiveAsync` is blocked — rely on the while-loop check, not on propagating the token into the receive call.
**Warning signs:** `ws.State = WebSocketState.Aborted` at the point where `CloseAsync` is attempted; `CloseAsync` throws `InvalidOperationException`.

### Pitfall 3: stop_grace_period Too Short

**What goes wrong:** `docker compose down` sends SIGTERM, the bot starts the WebSocket close handshake, but the default 10-second grace period expires before Slack responds to the close frame; Docker sends SIGKILL.
**Why it happens:** Docker Compose's default is 10 seconds. The WebSocket close handshake with Slack's server can take a few seconds, especially if the bot is in the middle of an ACK or handler call.
**How to avoid:** Set `stop_grace_period: 15s` in compose.yaml for each service. For Bot.Claude, also ensure the Claude CLI subprocess is killed before the WebSocket close (the existing `p.Kill(entireProcessTree = true)` on timeout handles this).
**Warning signs:** Container exit code 137 (SIGKILL) on `docker compose down`; "killed" log line instead of clean close log.

### Pitfall 4: Bot.Claude Volume Mount Path Mismatch

**What goes wrong:** The `claude` binary mount target inside the container does not match `CLAUDE_BIN` env var; `ClaudeConfig.load()` falls back to `/Users/ohama/.local/bin/claude` which does not exist inside the container; `invokeClaudeCli` fails immediately.
**Why it happens:** `ClaudeConfig.fs` has a hardcoded fallback: `"/Users/ohama/.local/bin/claude"`. Inside an Alpine container that path does not exist. The `CLAUDE_BIN` env var must point to wherever the binary is mounted, and the mount must exist.
**How to avoid:** Set `CLAUDE_BIN=/usr/local/bin/claude` in `.env.claude` and mount the host binary to that exact path. Verify with `docker compose run bot-claude ls -la /usr/local/bin/claude`.
**Warning signs:** `[Bot.Claude] error: ...` on every mention; `invokeClaudeCli` returns `Error "No such file or directory"`.

### Pitfall 5: Env Files Committed to Git

**What goes wrong:** Slack tokens or other credentials appear in git history.
**Why it happens:** Developers add the Compose file and env files together without updating `.gitignore`.
**How to avoid:** Add `.env.hama`, `.env.third`, `.env.claude` to `.gitignore` before creating them. Commit the compose.yaml (with no sensitive values) and a `.env.example` template instead.
**Warning signs:** `git status` shows `.env.*` files as untracked without a `.gitignore` entry.

### Pitfall 6: INFR-01 Already Satisfied — Do Not Re-Do Dockerfiles

**What goes wrong:** Planner tasks re-implement or modify the Dockerfiles unnecessarily, introducing regressions.
**Why it happens:** INFR-01 ("Alpine-based multi-stage Docker image") appears in the requirements, but all three Dockerfiles already exist and use `mcr.microsoft.com/dotnet/runtime:10.0-alpine`. The requirement is met.
**How to avoid:** Mark INFR-01 as already satisfied in the plan. No Dockerfile changes are needed unless the CloseAsync path requires a different base image (it does not).
**Warning signs:** Tasks referencing Dockerfile creation or Alpine migration.

## Code Examples

Verified patterns from official sources:

### PosixSignalRegistration for SIGTERM (F# / .NET 10)

```fsharp
// Source: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/10.0/sigterm-signal-handler
// Source: https://carpenoctem.dev/blog/posix-signal-handling-in-dotnet-6/
open System.Runtime.InteropServices

use _sigterm =
    PosixSignalRegistration.Create(
        PosixSignal.SIGTERM,
        fun ctx ->
            ctx.Cancel <- true   // suppress OS default immediate kill
            cts.Cancel())        // trigger CancellationToken → SocketEngine exits
```

### WebSocket CloseAsync with Code 1000

```fsharp
// Source: https://learn.microsoft.com/en-us/dotnet/api/system.net.websockets.clientwebsocket.closeasync
// Source: https://mcguirev10.com/2019/08/17/how-to-close-websocket-correctly.html
open System.Net.WebSockets

// After the receive loop exits due to cancellation:
if ws.State = WebSocketState.Open || ws.State = WebSocketState.CloseReceived then
    try
        do! ws.CloseAsync(
                WebSocketCloseStatus.NormalClosure,   // close code 1000
                "shutdown",
                CancellationToken.None)               // NOT the already-cancelled ct
        printfn "[SocketEngine] event=closed code=1000"
    with ex ->
        eprintfn "[SocketEngine] event=close_failed error=%s" ex.Message
```

### Minimal compose.yaml (Compose Specification, no version key needed)

```yaml
# Source: https://docs.docker.com/reference/compose-file/services/
name: bots

services:
  bot-hama:
    build:
      context: .
      dockerfile: src/Bot.Hama/Dockerfile
    restart: unless-stopped
    stop_grace_period: 15s
    env_file: .env.hama

  bot-third:
    build:
      context: .
      dockerfile: src/Bot.Third/Dockerfile
    restart: unless-stopped
    stop_grace_period: 15s
    env_file: .env.third

  bot-claude:
    build:
      context: .
      dockerfile: src/Bot.Claude/Dockerfile
    restart: unless-stopped
    stop_grace_period: 15s
    env_file: .env.claude
    volumes:
      - type: bind
        source: /Users/ohama/.local/bin/claude
        target: /usr/local/bin/claude
        read_only: true
```

### Structured Log Format (stdout, no extra library)

```fsharp
// Recommended consistent format for all SocketEngine events:
printfn "[SocketEngine] event=connecting"
printfn "[SocketEngine] event=connected num_connections=%d" n
printfn "[SocketEngine] event=ack_sent envelope_id=%s" envId
printfn "[SocketEngine] event=retry_suppressed envelope_id=%s" envId
printfn "[SocketEngine] event=disconnect reason=%s" reason
printfn "[SocketEngine] event=closed code=1000"
eprintfn "[SocketEngine] event=receive_error error=%s" ex.Message
eprintfn "[SocketEngine] event=handler_error envelope_id=%s error=%s" envId ex.Message
```

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|---|---|---|---|
| `AppDomain.ProcessExit` for SIGTERM | `PosixSignalRegistration.Create(PosixSignal.SIGTERM, ...)` | .NET 10 (June 2025) | Breaking: old approach silently does nothing; must migrate |
| `version: "3"` key in docker-compose.yml | No `version` key; use `compose.yaml` filename | Docker Compose v2 / Compose Spec (2023+) | `version` is deprecated and ignored; omit it |
| `docker-compose` (v1, Python) | `docker compose` (v2, Go plugin) | 2022 | v1 is EOL; all `docker compose` commands use v2 |
| `docker-compose.yml` filename | `compose.yaml` (preferred) | Compose Spec | Both still work; `compose.yaml` is the canonical name |

**Deprecated/outdated:**
- `AppDomain.ProcessExit`: No longer raised by .NET 10 runtime on SIGTERM on Unix.
- `AssemblyLoadContext.Unloading`: Same; no longer raised.
- `version:` top-level key in Compose file: Deprecated; ignored by Compose v2+.
- `docker-compose` CLI (v1): End-of-life since July 2023.

## Open Questions

1. **Home directory mount for Bot.Claude sessions**
   - What we know: `SessionState.fs` uses `threadKey → cwd` in-memory only. Claude CLI's `--session-id` is derived from the thread timestamp and stored by the CLI itself in `~/.claude/`.
   - What's unclear: Whether session continuity across container restarts matters for the users of this bot. If the claude session files live in the container's ephemeral `/root/.claude/`, they are lost on restart.
   - Recommendation: Mount `/Users/ohama` to `/root` (or a named volume for `~/.claude/`) if session persistence across restarts is desired. If not required, omit the home mount. Decide based on user requirement before planning tasks.

2. **HAMA_BASE_DIR for Bot.Claude in container**
   - What we know: `ClaudeConfig.load()` uses `HAMA_BASE_DIR` env var, falls back to `~/bots`. Inside the container, `~` resolves to `/root`, which likely doesn't contain the source code.
   - What's unclear: Whether Bot.Claude is expected to operate on the container filesystem or the host filesystem. If the host's `/Users/ohama/bots` is needed, it must be bind-mounted.
   - Recommendation: Set `HAMA_BASE_DIR=/root` or a mounted host path in `.env.claude`. The planner should clarify scope.

3. **Retry deduplication — already done, verify no gaps**
   - What we know: `SocketEngine.fs` already checks `retry_attempt > 0` and skips the handler. The ACK is always sent.
   - What's unclear: Whether Slack's Socket Mode also retries on connection loss (i.e., a new connection that re-delivers unacknowledged events from the prior connection). In that scenario `retry_attempt` may be 0 on the new connection even for a previously-seen event.
   - Recommendation: Document as known limitation. The current approach handles the primary retry case. Cross-connection deduplication would require persistent storage (out of scope).

## Sources

### Primary (HIGH confidence)

- [Microsoft Learn — .NET 10 Breaking Change: SIGTERM handler removed](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/10.0/sigterm-signal-handler) — confirmed PosixSignalRegistration.Create pattern, .NET 10 behavior
- [Microsoft Learn — ClientWebSocket.CloseAsync](https://learn.microsoft.com/en-us/dotnet/api/system.net.websockets.clientwebsocket.closeasync?view=net-7.0) — CloseAsync signature, WebSocketCloseStatus.NormalClosure = code 1000
- [Docker Docs — Define services in Docker Compose](https://docs.docker.com/reference/compose-file/services/) — env_file, restart, stop_grace_period, stop_signal, volumes attributes
- [Docker Docs — Compose file reference](https://docs.docker.com/reference/compose-file/) — compose.yaml as preferred filename, no version key needed
- [Docker Docs — Environment variable best practices](https://docs.docker.com/compose/how-tos/environment-variables/best-practices/) — env_file vs inline environment, secrets guidance

### Secondary (MEDIUM confidence)

- [How to Close a WebSocket Correctly — mcguirev10.com](https://mcguirev10.com/2019/08/17/how-to-close-websocket-correctly.html) — CloseAsync vs CloseOutputAsync, CancellationToken/Aborted pitfall, state machine
- [POSIX Signal Handling in .NET 6 — carpenoctem.dev](https://carpenoctem.dev/blog/posix-signal-handling-in-dotnet-6/) — PosixSignalRegistration F# syntax, ctx.Cancel semantics
- [PID 1 Signal Handling in Docker — petermalmgren.com](https://petermalmgren.com/signal-handling-docker/) — exec form ENTRYPOINT, PID 1 signal forwarding

### Tertiary (LOW confidence)

- WebSearch results on restart policies, stop_grace_period, docker compose logs — consistent with official docs but sourced via search aggregation

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — based on .NET 10 official breaking-change docs and Docker official docs
- Architecture: HIGH — compose.yaml and PosixSignalRegistration patterns are well-documented
- Pitfalls: HIGH for .NET 10 SIGTERM and CancellationToken/Aborted issues (confirmed in dotnet/runtime GitHub issues); MEDIUM for Bot.Claude volume path (depends on deployment intent)

**Research date:** 2026-02-20
**Valid until:** 2026-03-20 (stable APIs; the .NET 10 breaking change is the only recent shift and is now stable)
