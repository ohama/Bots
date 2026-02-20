# Project Research Summary

**Project:** F# Slack Bot Port (Python to F#)
**Domain:** Slack Socket Mode bots — WebSocket protocol implementation, subprocess management, concurrent state
**Researched:** 2026-02-20
**Confidence:** HIGH

## Executive Summary

This project ports three Python Slack bots (echo, run, claude) from `slack_bolt` + `SocketModeHandler` to F# on .NET 10. The Python SDK was hiding a non-trivial protocol: Slack Socket Mode is a raw WebSocket connection requiring a handshake (call `apps.connections.open` for a one-time WSS URL), a persistent receive loop, JSON envelope parsing, strict 3-second acknowledgment timing, and active reconnect handling. The F# port must implement all of this from scratch using built-in .NET primitives — `ClientWebSocket`, `HttpClient`, `System.Text.Json`, and `System.Diagnostics.Process`. The dependency footprint is intentionally minimal: only two required NuGet packages (`FSharp.SystemTextJson` for discriminated union serialization and `FSharp.Control.Websockets` as a thin WebSocket helper).

The recommended architecture is a single .NET solution with four projects: a `Slack.Common` shared library (connection, protocol, types, REST API) and three thin console app bots that wire the shared library to bot-specific handlers. This separation means the WebSocket protocol and reconnect logic are written once and verified once via the Echo bot before the more complex bots are layered on top. F# discriminated unions are the right tool for Slack's heterogeneous message types, and the `task {}` computation expression is the correct async primitive for .NET BCL interop (not `async {}`).

The most dangerous risks concentrate in two areas: (1) WebSocket concurrency — `ClientWebSocket` does not allow concurrent `SendAsync` calls, which means acknowledgment sends and any heartbeat/ping sends must be serialized through a single send agent, and (2) the 3-second Slack acknowledgment window — the Claude bot's subprocess can take up to 120 seconds, so the ack must be sent immediately on envelope receipt with the handler running asynchronously afterward. A secondary risk is the `Process` stdout/stderr deadlock: reading both streams must happen concurrently with process execution, not sequentially. All three risks are well-understood with established mitigations.

## Key Findings

### Recommended Stack

The stack is entirely built-in .NET 10 primitives plus two small NuGet packages. .NET 10 is the correct target: it is an LTS release (Nov 2025, supported to Nov 2028), ships F# 10 with improved tail-call support, and is stable in production. The Alpine Docker runtime image (`mcr.microsoft.com/dotnet/runtime:10.0-alpine`) keeps the final image around 82MB — appropriate for long-running console bots.

See `.planning/research/STACK.md` for version details and installation commands.

**Core technologies:**
- **.NET 10 + F# 10**: Runtime and language — LTS, 3-year support, F# 10 included in SDK
- **`System.Net.WebSockets.ClientWebSocket`**: WebSocket client — built-in, zero-dependency, sufficient for a single persistent Socket Mode connection
- **`FSharp.Control.Websockets 0.3.0`**: F#-idiomatic WebSocket wrapper — thread-safe concurrent send/receive; alternative is raw `ClientWebSocket` with a hand-rolled send semaphore
- **`System.Text.Json` + `FSharp.SystemTextJson 1.4.36`**: JSON — built-in serializer plus F# discriminated union support (required; base `System.Text.Json` cannot handle DUs natively)
- **`System.Net.Http.HttpClient`**: Slack REST API calls — built-in, sufficient for the narrow API surface (3-5 endpoints)
- **`System.Diagnostics.Process`**: Claude CLI subprocess — built-in; `CliWrap` is available if subprocess logic grows complex
- **`mcr.microsoft.com/dotnet/runtime:10.0-alpine`**: Docker runtime — smallest runtime image, requires `<InvariantGlobalization>true</InvariantGlobalization>` in `.fsproj`

### Expected Features

The F# port is a 1:1 protocol-level reimplementation, not a new product. All table-stakes features are required on day one because they are the prerequisite chain for any bot to work at all.

See `.planning/research/FEATURES.md` for protocol-level detail and JSON payload shapes.

**Must have (table stakes — blocks all function if missing):**
- `apps.connections.open` call + WSS connection establishment
- Hello message parsing (validates connection)
- Envelope receive loop with 3-second acknowledgment (sent before any processing)
- `app_mention` event extraction and bot-mention stripping
- `chat.postMessage` with thread reply (`thread_ts` param)
- Disconnect message handling + reconnect loop (Slack URL expires every ~1 hour)
- WebSocket ping/pong (handled by `ClientWebSocket` automatically)

**Should have (required for production correctness before any bot ships):**
- Retry deduplication via `retry_attempt` field check (prevents double-execution in run/claude bots)
- In-process session guard via `ConcurrentDictionary.TryAdd` (claude bot — prevents overlapping subprocess)
- Output truncation to 3500 chars (`HAMA_MAX_REPLY_CHARS`) — Slack message limit is 4000 chars
- Structured stdout logging (connection events, acks, errors) — Docker captures stdout
- Graceful SIGTERM shutdown with WebSocket close code 1000

**Defer (nice-to-have, explicitly not needed for this port):**
- Envelope ID deduplication cache — `retry_attempt` check covers 99% of cases
- Proactive reconnect at 80% of connection lifetime — Slack's disconnect message handles it
- Rate limit (429) handling — bots send at most 1 reply per command; Tier 3 limits are not a concern

**Anti-features (do not build):**
- Shared WebSocket connection across bots — keep 3 separate processes
- HTTP Events API / webhook mode — requires public URL; Socket Mode is outbound-only
- Slash command or interactive component handling — not used by any of the 3 bots
- Message queuing broker (Redis, RabbitMQ) — in-process session guard is sufficient
- Multi-workspace support — single workspace, single token pair per bot

### Architecture Approach

The architecture is a single `.NET` solution (`Bots.sln`) with four projects. `Slack.Common` is a class library that owns the entire Socket Mode protocol: connection, receive loop, acknowledgment, reconnect, REST API calls, and all Slack types as discriminated unions. Each of the three bots is a thin console app that references `Slack.Common` and contributes only a handler function and bot-specific state. Bots run as separate processes — independently deployable and restartable.

See `.planning/research/ARCHITECTURE.md` for file layout, F# code patterns, and component boundaries.

**Major components:**
1. **`Slack.Common/Types.fs`** — Discriminated unions for all Slack message variants (`SocketModeMessage`, `SlackPayload`, `BotConfig`); pure types, no I/O
2. **`Slack.Common/Config.fs`** — `Result<BotConfig, string>` config loading from env vars; fail-fast at startup
3. **`Slack.Common/Api.fs`** — HTTP REST client: `apps.connections.open` (get WSS URL) and `chat.postMessage`
4. **`Slack.Common/SocketMode.fs`** — WebSocket connection, receive loop, dispatch to handler callback, reconnect logic; owns send serialization
5. **`Echo/Program.fs`**, **`Run/Program.fs`**, **`ClaudeBot/Program.fs`** — Bot entry points; wire config, call `SocketMode.run`, provide handler
6. **`ClaudeBot/State.fs`** — `ConcurrentDictionary` for per-thread working dirs and session guards; ClaudeBot-specific, not in shared lib

**Key architectural constraints:**
- F# file order within `.fsproj` is mandatory — `Types.fs` before `Api.fs` before `SocketMode.fs`
- `Slack.Common` is stateless; all bot-specific state lives in the bot project
- Use `task {}` throughout (not `async {}`) for WebSocket and HTTP interop
- ACK must be sent before handler executes — handler runs fire-and-forget after ack

### Critical Pitfalls

See `.planning/research/PITFALLS.md` for complete detail, detection signals, and phase-specific warnings.

1. **`ClientWebSocket` concurrent `SendAsync` crash** — Send acknowledgments and pings through a serialized send agent (`MailboxProcessor` or `SemaphoreSlim(1,1)`); never call `ws.SendAsync` directly from handler code. Surfaces as `InvalidOperationException` and bot disconnection.

2. **Slack 3-second ack window violated by long-running handlers** — Send `{"envelope_id": "<id>"}` immediately on envelope receipt; start the handler asynchronously afterward. Claude subprocess takes up to 120 seconds — if ack waits for it, Slack retries 2-3 times and duplicate subprocess calls fire.

3. **`Process` stdout+stderr buffer deadlock** — Read stdout and stderr concurrently with `Task.WhenAll`, not sequentially, and not after `WaitForExit`. Sequential reads deadlock when Claude CLI output fills the OS pipe buffer. Bot hangs indefinitely with no timeout firing.

4. **`Async.AwaitTask` wraps exceptions in `AggregateException`** — Use `task {}` CE throughout for WebSocket/HTTP code. C# `await` unwraps the first inner exception; `Async.AwaitTask` does not, causing `try/with` blocks to silently miss `WebSocketException` and reconnect logic to never trigger.

5. **`MailboxProcessor` silently dies on unhandled exception** — Subscribe to `agent.Error` event and wrap the body loop in `try/with` with restart semantics. Unhandled exceptions stop the agent with no visible signal — bot receives events but never processes them.

6. **Slack WebSocket URL expiry not handled** — Parse every incoming message for `type = "disconnect"`; on `refresh_requested`, call `apps.connections.open` again and reconnect. Without this, the bot silently stops receiving events after ~1 hour.

7. **F# `async {}` cold semantics** — `async {}` creates a cold computation; nothing runs until `Async.Start` is called. The common mistake of `let _ = handleEvent event` (where `handleEvent` returns `Async<unit>`) silently does nothing. Prefer `task {}` which is hot.

## Implications for Roadmap

Based on the dependency chain in FEATURES.md and the build-order constraint in ARCHITECTURE.md, the natural phase structure is: foundation first, validate with the simplest bot, then layer on complexity.

### Phase 1: Shared Library and Socket Mode Foundation

**Rationale:** Everything depends on `Slack.Common`. The WebSocket connection, receive loop, and acknowledgment logic must exist and be correct before any bot-specific logic can be written. This phase also forces resolution of the two most dangerous pitfalls (concurrent SendAsync, ack timing) before they can infect all three bots.

**Delivers:** A working `Slack.Common` library that can connect to Slack Socket Mode, receive envelopes, send acknowledgments, and reconnect on disconnect. Not yet wired to any bot handler.

**Addresses:** All table-stakes features (WSS connection, hello parsing, envelope loop, ack, disconnect handling), concurrent send serialization, cancellation token threading

**Avoids:** Pitfalls 1 (concurrent SendAsync), 4 (AggregateException), 6 (URL expiry), 7 (cold async), 11 (missing CancellationToken)

**Research flag:** Standard patterns — WebSocket client usage is well-documented. No additional research-phase needed.

### Phase 2: Echo Bot (Protocol Validation)

**Rationale:** The Echo bot is the simplest possible consumer of `Slack.Common` — it receives a mention and echoes it back. Implementing it validates the full protocol end-to-end before adding subprocess complexity. It also surfaces Pitfall 15 (missing `thread_ts`) and Pitfall 9 (cold async semantics) at low cost.

**Delivers:** A deployable Echo bot that correctly replies in-thread to `@mention` messages. Validates: `app_mention` extraction, bot-mention stripping, `chat.postMessage` with `thread_ts`, Docker packaging.

**Implements:** `Echo/Program.fs` (thin handler), multi-stage Dockerfile (runtime:10.0-alpine)

**Avoids:** Pitfalls 9 (cold async — catch here), 15 (missing thread_ts — fix here), 10 (SDK image in final Docker stage)

**Research flag:** Standard patterns — no additional research needed.

### Phase 3: Run Bot (Command Execution, Whitelist Logic)

**Rationale:** The Run bot adds command execution via `System.Diagnostics.Process` without the complexity of per-thread state or session guards. It is the right intermediate step: introduces subprocess management (Pitfall 3) in a context where outputs are short (no buffer deadlock risk) and commands are fast (no session guard needed).

**Delivers:** A deployable Run bot that executes whitelisted shell commands and returns output. Validates subprocess launch, output capture, and command parsing.

**Implements:** `Run/Program.fs`, process execution helper module

**Avoids:** Pitfall 3 (buffer deadlock — use concurrent reads even for short output as a discipline habit), Pitfall 12 (working directory)

**Research flag:** Standard patterns — `System.Diagnostics.Process` is well-documented.

### Phase 4: Claude Bot (Subprocess + Session State + Long-Running Operations)

**Rationale:** The Claude bot combines everything: subprocess management with large output (Pitfall 3 is critical here), per-thread session guards (Pitfall 6 and 5), and long-running handlers that require the ack-first pattern (Pitfall 2). This must come last because it depends on patterns validated in Phases 1-3.

**Delivers:** A deployable Claude bot that spawns the `claude` CLI, streams output, enforces per-thread session guards, supports `/cd` working directory changes, and truncates output to `HAMA_MAX_REPLY_CHARS`.

**Implements:** `ClaudeBot/State.fs` (ConcurrentDictionary for working dirs and session flags), `ClaudeBot/Program.fs`, subprocess timeout via `CancellationTokenSource`

**Avoids:** Pitfalls 2 (ack before subprocess), 3 (concurrent stdout/stderr reads), 5 (MailboxProcessor restart), 6 (mutable dict races), 12 (working directory), 14 (thread pool exhaustion)

**Research flag:** Claude CLI invocation specifics (flags, output format, exit codes) may need validation against the installed CLI version. Recommend a quick manual test of `claude --print "<prompt>"` before implementation.

### Phase 5: Hardening and Production Readiness

**Rationale:** Once all three bots work, apply the "should have" robustness features that are deferred from earlier phases to avoid scope creep. This includes retry deduplication, graceful SIGTERM, and Docker Compose orchestration.

**Delivers:** All three bots running under Docker Compose, with retry deduplication, graceful shutdown, and operational logging. Production-ready.

**Implements:** Retry deduplication (`retry_attempt` check in `SocketMode.fs`), SIGTERM handler, `docker-compose.yml` for all three bots, environment variable documentation

**Avoids:** Pitfall 8 (retry duplicates — formalize the check), Pitfall 11 (CancellationToken for clean shutdown)

**Research flag:** Standard patterns. No additional research needed.

### Phase Ordering Rationale

- Phases 1-2 are sequentially required: no bot can work without `Slack.Common`, and Echo validates the protocol before complexity is added.
- Phase 3 before Phase 4 because Run introduces subprocess patterns at low risk; Claude bot adds session state and long-running subprocess that require those patterns to be already working.
- Phase 5 last because hardening deferred features requires all three bots to be working, and the hardening is incremental rather than structural.
- The ack-first pattern (Pitfall 2) is established in Phase 1/2 and carries through to Phase 4 — the Claude bot's correctness depends on it being already implemented correctly in `SocketMode.fs`.

### Research Flags

Phases likely needing deeper research during planning:
- **Phase 4 (Claude Bot):** Validate the `claude` CLI invocation flags (`--print`, `--model`, output format, exit codes) against the installed version before committing to the subprocess interface. The research assumes `claude --print "<prompt>"` — verify this matches actual CLI behavior.

Phases with standard patterns (skip research-phase):
- **Phase 1 (Shared Library):** WebSocket client, HttpClient, System.Text.Json — all well-documented .NET primitives.
- **Phase 2 (Echo Bot):** Trivial handler wiring; Docker multi-stage build is a standard pattern.
- **Phase 3 (Run Bot):** `System.Diagnostics.Process` is standard .NET with documented pitfalls.
- **Phase 5 (Hardening):** SIGTERM handling, Docker Compose — standard operational patterns.

## Confidence Assessment

| Area | Confidence | Notes |
|------|------------|-------|
| Stack | HIGH | All packages verified on NuGet as of 2026-02-20. .NET 10 LTS confirmed. Only medium-confidence item is `FSharp.Control.Websockets` (low download count); raw `ClientWebSocket` is a viable drop-in if needed. |
| Features | HIGH | Slack Socket Mode protocol is documented by Slack. Protocol shapes verified against official docs and existing Python source. `retry_attempt` field behavior confirmed via bolt-python GitHub issues. |
| Architecture | HIGH | Solution structure and F# patterns are standard. `task {}` over `async {}` for .NET interop is confirmed by Microsoft docs. `ConcurrentDictionary.TryAdd` atomicity confirmed. File order constraint is a fundamental F# compiler requirement. |
| Pitfalls | HIGH | All critical pitfalls traced to dotnet/runtime GitHub issues or official Microsoft docs. `ClientWebSocket` concurrent SendAsync limitation documented in issue #15373. Process deadlock documented in `ProcessStartInfo.RedirectStandardOutput` remarks. `AggregateException` wrapping confirmed via fsharp/fslang-suggestions #840. |

**Overall confidence:** HIGH

### Gaps to Address

- **`FSharp.Control.Websockets` viability:** If the library causes issues (unmaintained, missing features), the fallback is a 20-line `SemaphoreSlim(1,1)` send serializer over raw `ClientWebSocket`. Plan for this substitution in Phase 1.
- **Claude CLI invocation flags:** The research assumes `claude --print "<prompt>"` as the invocation pattern (matching the Python source). Validate against the installed `claude` CLI binary before Phase 4 implementation begins.
- **`DotNetEnv` vs env-only config:** The architecture recommends `DotNetEnv` for `.env` file loading. If the bots will run only under Docker Compose (which can inject env vars directly), `DotNetEnv` adds an unnecessary dependency. Decide at Phase 1 project setup.

## Sources

### Primary (HIGH confidence)

- [.NET 10 Release — .NET Blog](https://devblogs.microsoft.com/dotnet/announcing-dotnet-10/) — .NET 10 LTS confirmation
- [.NET Support Policy — Microsoft](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) — LTS vs STS lifecycle
- [Slack Socket Mode docs](https://api.slack.com/apis/socket-mode) — protocol shapes, ACK requirement
- [Slack: Using Socket Mode](https://docs.slack.dev/apis/events-api/using-socket-mode/) — 3-second ACK window, retry behavior
- [NuGet: FSharp.SystemTextJson 1.4.36](https://www.nuget.org/packages/FSharp.SystemTextJson/) — verified, updated June 2025
- [NuGet: FSharp.Control.Websockets 0.3.0](https://www.nuget.org/packages/FSharp.Control.Websockets/) — verified
- [dotnet/runtime #15373](https://github.com/dotnet/runtime/issues/15373) — ClientWebSocket concurrent Send/Receive semantics
- [Microsoft Learn: ProcessStartInfo.RedirectStandardOutput](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandardoutput) — deadlock warning
- [Microsoft Learn: F# Task Expressions](https://learn.microsoft.com/en-us/dotnet/fsharp/language-reference/task-expressions) — `task {}` CE
- [dotnet-docker .NET 10.0 Alpine tags — GitHub discussion #6801](https://github.com/dotnet/dotnet-docker/discussions/6801) — Alpine image availability
- Existing Python source: `hama/hama_echo.py`, `hama/hama_run.py`, `claude/claude_persist.py` — ground truth for feature parity

### Secondary (MEDIUM confidence)

- [FSharp.Control.WebSockets — GitHub](https://github.com/TheAngryByrd/FSharp.Control.WebSockets) — library patterns; low download count is a concern
- [fsharp/fslang-suggestions #840](https://github.com/fsharp/fslang-suggestions/issues/840) — AggregateException wrapping in Async.AwaitTask
- [dotnet/fsharp #6285](https://github.com/dotnet/fsharp/issues/6285) — MailboxProcessor silent failure
- [slackapi/node-slack-sdk #1652](https://github.com/slackapi/node-slack-sdk/issues/1652) — Socket Mode URL expiry real-world evidence
- [System.Diagnostics.Process async patterns gist](https://gist.github.com/AlexMAS/276eed492bc989e13dcce7c78b9e179d) — subprocess stdout/stderr concurrent reads

### Tertiary (informational)

- [stevenpears.dev: Slack Socket Mode for .NET](https://stevenpears.dev/2021/01/16/slack-socket-support/) — dated (2021) but confirms protocol-level approach is viable without an SDK

---
*Research completed: 2026-02-20*
*Ready for roadmap: yes*
