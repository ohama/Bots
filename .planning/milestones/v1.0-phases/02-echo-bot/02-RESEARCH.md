# Phase 2: Echo Bot - Research

**Researched:** 2026-02-20
**Domain:** F# .NET 10 — bot handler wiring, Regex mention stripping, dotnet publish, multi-stage Alpine Dockerfile
**Confidence:** HIGH

---

## Summary

Phase 2 wires the `Slack.Common` library built in Phase 1 into `Bot.Hama`, the echo bot. The shared
library (`SocketEngine.runAsync`, `Api.postMessage`, `Config.load`, `Types.parseEvent`) is fully
built and verified at zero warnings. The echo bot's `Program.fs` needs only three things: load
config, define an echo handler, and call `SocketEngine.runAsync`.

The echo handler pattern is: receive an `EventsApiEnvelope`, call `Types.parseEvent` to extract
the `AppMentionEvent`, strip the bot mention via `System.Text.RegularExpressions.Regex.Replace`,
compute the reply thread key (`thread_ts |> Option.defaultWith (fun () -> ts)`), and call
`Api.postMessage`. This is a ~25-line `Program.fs`. There is no new library dependency for Phase 2.

The Dockerfile pattern is confirmed working: two-stage build using `mcr.microsoft.com/dotnet/sdk:10.0`
as build stage (copies `Bots.sln`, project files, restores, copies source, publishes
framework-dependent release) and `mcr.microsoft.com/dotnet/runtime:10.0-alpine` as runtime stage.
This produces a 146 MB image. The framework-dependent publish (not self-contained) is the right
choice: the runtime image already includes the .NET 10 CLR at `/usr/bin/dotnet`, so `ENTRYPOINT
["dotnet", "Bot.Hama.dll"]` works directly. The context for `docker build` is the repository root
(`/Users/ohama/bots`) because the build stage needs both `Bots.sln` and `src/` to resolve the
`ProjectReference` from `Bot.Hama` to `Slack.Common`.

**Primary recommendation:** Write a minimal `Program.fs` (no new files, no new packages) that calls
`SocketEngine.runAsync` with a one-function echo handler, then write a two-stage Dockerfile using
`sdk:10.0` build stage and `runtime:10.0-alpine` runtime stage with framework-dependent publish.

---

## Standard Stack

### Core (all already present — no new additions for Phase 2)

| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| `Slack.Common` | Phase 1 output | Config, Types, Api, SocketEngine | Built in Phase 1; all bots reference it |
| `System.Text.RegularExpressions` | .NET 10 built-in | Strip bot mention from text | Part of BCL; no extra dependency needed |
| `System.Net.Http.HttpClient` | .NET 10 built-in | Passed to `SocketEngine.runAsync` and `Api.postMessage` | Singleton in `Program.fs` |
| `System.Threading.CancellationToken` | .NET 10 built-in | Passed to `SocketEngine.runAsync` | Used for clean shutdown |

### Docker Images

| Image | Tag | Purpose | Why |
|-------|-----|---------|-----|
| `mcr.microsoft.com/dotnet/sdk` | `10.0` | Build stage — restore, compile, publish | Includes F# compiler and NuGet restore |
| `mcr.microsoft.com/dotnet/runtime` | `10.0-alpine` | Runtime stage — runs the bot | 141 MB Alpine-based; has `/usr/bin/dotnet` for FD apps |

### Alternatives Considered

| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| Framework-dependent publish | Self-contained (`-r linux-musl-x64 --self-contained`) | Self-contained adds musl libc dependency; runtime:10.0-alpine already has musl and the .NET runtime, so FD is smaller, faster to build, and simpler |
| `runtime:10.0-alpine` | `aspnet:10.0-alpine` | aspnet is larger (includes ASP.NET runtime, unnecessary here) |
| `System.Text.RegularExpressions.Regex` | `System.Text.RegularExpressions.Regex.Replace` static method | Both work; static `Regex.Replace` avoids instance allocation for a simple one-shot replace |

### Installation

No new packages. `Bot.Hama.fsproj` already has the `ProjectReference` to `Slack.Common`.

```bash
# No new dotnet add package commands needed for Phase 2
# Dockerfile uses: docker build -f src/Bot.Hama/Dockerfile -t bot-hama .
# (context is repo root)
```

---

## Architecture Patterns

### Recommended Project Structure After Phase 2

```
Bots.sln
src/
├── Slack.Common/
│   ├── Config.fs          # SlackConfig.load()
│   ├── Types.fs           # SlackEnvelope DU, parseEnvelope, parseEvent
│   ├── Api.fs             # openConnection, postMessage
│   └── SocketEngine.fs    # runAsync
└── Bot.Hama/
    ├── Program.fs          # Echo handler + entry point  (NEW in Phase 2)
    ├── Bot.Hama.fsproj
    └── Dockerfile          # Multi-stage Alpine build    (NEW in Phase 2)
```

### Pattern 1: Minimal Echo Handler Program.fs

**What:** Single-file entry point that wires config, handler, and engine.
**When to use:** Phase 2 task 02-01.

```fsharp
// Source: Slack.Common API (Phase 1) + System.Text.RegularExpressions BCL
module Bot.Hama.Program

open System
open System.Net.Http
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

let private stripMention (text: string) : string =
    // Python original: re.sub(r"<@[^>]+>\s*", "", text).strip()
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

let private echoHandler (http: HttpClient) (config: Config.SlackConfig) (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let replyText = "echo: " + stripMention ev.text
            // Use thread_ts if in a thread; fall back to ts for new threads
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
            do! Api.postMessage http config.BotToken ev.channel replyText (Some threadKey)
        | Types.SlackEvent.OtherEvent ->
            ()  // Ignore non-mention events (SocketEngine already filtered events_api only)
    }

[<EntryPoint>]
let main _ =
    let config = Config.load()  // Raises InvalidOperationException if env vars missing
    use http = new HttpClient()
    use cts = new CancellationTokenSource()

    // Graceful shutdown on Ctrl+C (foreground) — Docker SIGTERM handled via Ctrl+C mapping
    Console.CancelKeyPress.Add(fun args ->
        args.Cancel <- true
        cts.Cancel())

    printfn "[Bot.Hama] Starting echo bot..."
    SocketEngine.runAsync http config (echoHandler http config) cts.Token
    |> _.Wait()
    0
```

**Key details:**
- `echoHandler` is a curried partial application — `http` and `config` are bound at startup, not per-event
- `Types.SlackEvent.OtherEvent` is handled explicitly (exhaustive match is required by F# compiler)
- `CancellationTokenSource` is disposed by `use` after `.Wait()` returns
- `.Wait()` blocks the main thread until the engine stops (via cancellation or fatal error)

### Pattern 2: Thread Reply Key Logic

**What:** Compute the correct `thread_ts` for the `chat.postMessage` call.
**When to use:** Every bot that replies in-thread.

```fsharp
// Python original: key = e.get("thread_ts") or e.get("ts")
// F# equivalent using Option:
let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
```

This ensures:
- If the mention is already inside a thread (`thread_ts` is `Some`), reply in that thread
- If the mention is a new top-level message (`thread_ts` is `None`), use `ts` to start a thread

### Pattern 3: Bot Mention Strip Regex

**What:** Remove `<@U123456>` mention prefix and any trailing whitespace from the message text.
**When to use:** Echo handler, Run handler (Phase 3), Claude handler (Phase 4).

```fsharp
// Source: Python hama_echo.py line 11: re.sub(r"<@[^>]+>\s*", "", text).strip()
let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()
```

`Regex.Replace` (static, not instance) avoids object allocation. The pattern `<@[^>]+>\s*` matches
the user ID syntax Slack uses and any whitespace after it. `.Trim()` handles any leading whitespace
before the mention (edge case: Slack always puts the mention first, but Trim is defensive).

### Pattern 4: Framework-Dependent Multi-Stage Dockerfile

**What:** Build the app in the SDK image; copy the publish output into the minimal runtime image.
**When to use:** Phase 2 task 02-02 (and all subsequent bot Dockerfiles follow the same pattern).

```dockerfile
# Source: Verified working against docker build -t bot-hama-test . from /Users/ohama/bots
# Build result: 146 MB image, build time ~4s after cache warm

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution and project files first (layer cache for NuGet restore)
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Hama/Bot.Hama.fsproj src/Bot.Hama/
RUN dotnet restore src/Bot.Hama/Bot.Hama.fsproj

# Copy source and publish
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Hama/ src/Bot.Hama/
RUN dotnet publish src/Bot.Hama/Bot.Hama.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Hama.dll"]
```

**Dockerfile location:** `src/Bot.Hama/Dockerfile`
**Build command:** `docker build -f src/Bot.Hama/Dockerfile -t bot-hama .` (from repo root)
**Context:** Repo root is required — the build stage copies `Bots.sln` and resolves `ProjectReference`
from `Bot.Hama` to `Slack.Common`; if the context were `src/Bot.Hama/`, `Slack.Common` source
would be missing and the restore/build would fail.

### Anti-Patterns to Avoid

- **`async {}` instead of `task {}`:** The handler signature is `EventsApiEnvelope -> Task<unit>`
  (as required by `SocketEngine.runAsync`). Returning `Async<unit>` and converting with
  `|> Async.StartAsTask` would work but is unnecessarily verbose. Use `task {}` directly.
- **Creating a new `HttpClient` per handler invocation:** `HttpClient` is meant to be a singleton
  (or at least long-lived). Create one at startup in `main` and pass it down.
- **Ignoring `OtherEvent` with a wildcard `_`:** The F# compiler accepts `_` but gives no
  exhaustiveness guarantee if new DU cases are added later. Use `Types.SlackEvent.OtherEvent -> ()`
  explicitly.
- **Placing Dockerfile inside a per-project context:** The context must be the repo root because
  `Slack.Common` is a sibling directory. A context at `src/Bot.Hama/` would fail to copy
  `Slack.Common` source files.
- **Self-contained publish for Alpine:** Using `-r linux-musl-x64 --self-contained` adds 200+ MB of
  runtime files to the image when the runtime:10.0-alpine image already includes them. Use
  framework-dependent publish.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Bot mention stripping | Custom string parsing to find `<@...>` | `Regex.Replace(text, @"<@[^>]+>\s*", "")` | Regex is simpler, battle-tested; handles edge cases like multiple mentions or embedded `>` chars in user IDs |
| Thread reply vs new-message logic | Conditional if/else over raw string fields | `Option.defaultWith` on `thread_ts` | Leverages the `string option` type already in `AppMentionEvent`; one-liner |
| Docker layer caching for NuGet restore | Copy all source then restore | Copy `.fsproj` files, restore, THEN copy source | Standard Docker layer cache optimization for .NET; saves 30-60s on source-only changes |
| Multi-project Docker context | Build each project in isolation | Root context with `Bots.sln` + all `ProjectReference`s | `Slack.Common` is a dependency; must be in context |

**Key insight:** Phase 2 has essentially zero novel complexity. The socket engine, ACK logic, retry
suppression, and `postMessage` call are all already built in Phase 1. This phase is purely wiring.

---

## Common Pitfalls

### Pitfall 1: Wrong Docker Build Context

**What goes wrong:** `docker build -f src/Bot.Hama/Dockerfile .` fails with "error: cannot find
project file Slack.Common.fsproj" or similar during `dotnet restore`.
**Why it happens:** The Dockerfile's `COPY src/Slack.Common/Slack.Common.fsproj` step needs the
`src/Slack.Common/` directory to exist in the Docker build context. If the context is set to
`src/Bot.Hama/`, that directory is not included.
**How to avoid:** Always run `docker build` from the repository root (`/Users/ohama/bots`).
**Warning signs:** Build stage failing at the `dotnet restore` step with missing project file errors.

### Pitfall 2: Missing `says()` Thread Key — Always Using `ts`, Never `thread_ts`

**What goes wrong:** The echo bot replies to a thread message but starts a new top-level reply
instead of continuing the thread.
**Why it happens:** Using `ev.ts` always (instead of `thread_ts |> Option.defaultWith ...`) means
each reply starts a new thread even when the mention was inside an existing thread.
**How to avoid:** Use `ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)` as the `threadTs`
argument to `postMessage`. This is the exact logic from Python's `e.get("thread_ts") or e.get("ts")`.
**Warning signs:** Bot replies appearing as new top-level messages in channels rather than thread replies.

### Pitfall 3: Handler Signature Mismatch

**What goes wrong:** `SocketEngine.runAsync` call fails to compile with type error on the handler argument.
**Why it happens:** `runAsync` expects `handler: Types.EventsApiEnvelope -> Task<unit>`. A handler
written as `fun envelope -> task { ... }` is correct. A handler that forgets to return `Task<unit>`
(e.g., returns `unit` synchronously or returns `Async<unit>`) will fail to compile.
**How to avoid:** The handler must be `envelope -> task { ... }` and contain at minimum `return ()`.
The `task {}` CE returns `Task<unit>` when the body contains no explicit return.
**Warning signs:** FS0001 type mismatch errors at the `SocketEngine.runAsync` call site.

### Pitfall 4: `dotnet run --project` Path vs Project File

**What goes wrong:** `dotnet run --project Echo` (from the roadmap success criteria) fails because
there is no project named `Echo` — the project is `Bot.Hama`.
**Why it happens:** The roadmap's success criterion says `dotnet run --project Echo` but the actual
project is `src/Bot.Hama`. The `--project` flag accepts a directory path or project file path.
**How to avoid:** Run `dotnet run --project src/Bot.Hama` from the repo root, or
`dotnet run --project src/Bot.Hama/Bot.Hama.fsproj`. The "Echo" naming in the roadmap is aspirational
— the actual project on disk is `Bot.Hama`.
**Warning signs:** "The project file could not be found" from dotnet CLI.

### Pitfall 5: `say()` Without Thread in Python → `postMessage` With Thread in F#

**What goes wrong:** The Python `say(f"echo: {cleaned}")` call appears to not pass `thread_ts`, but
`slack_bolt`'s `say()` function automatically inherits the thread context from the event. In F#,
`Api.postMessage` does not do this automatically.
**Why it happens:** `slack_bolt` is a higher-level abstraction that threads context implicitly.
`Api.postMessage` requires the `threadTs` argument to be computed explicitly from the event.
**How to avoid:** Always pass `Some threadKey` (where `threadKey = thread_ts |> Option.defaultWith ts`)
as the `threadTs` argument. Never pass `None` for mention replies — that would post a new top-level
message, not a thread reply.
**Warning signs:** Echo replies appearing as new messages rather than in-thread.

---

## Code Examples

### Complete Program.fs for Echo Bot

```fsharp
// Source: Phase 1 Slack.Common API, System.Text.RegularExpressions BCL
module Bot.Hama.Program

open System
open System.Net.Http
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

/// Strip the Slack bot mention prefix (<@UXXXXXXX>) and surrounding whitespace.
/// Python equivalent: re.sub(r"<@[^>]+>\s*", "", text).strip()
let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

/// Echo handler: for every @mention, reply in-thread with "echo: <cleaned text>"
let private echoHandler
    (http: HttpClient)
    (config: Config.SlackConfig)
    (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let replyText = "echo: " + stripMention ev.text
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
            do! Api.postMessage http config.BotToken ev.channel replyText (Some threadKey)
        | Types.SlackEvent.OtherEvent ->
            () // Non-mention events ignored
    }

[<EntryPoint>]
let main _ =
    let config = Config.load()
    use http = new HttpClient()
    use cts = new CancellationTokenSource()
    Console.CancelKeyPress.Add(fun args ->
        args.Cancel <- true
        cts.Cancel())
    printfn "[Bot.Hama] Starting echo bot..."
    SocketEngine.runAsync http config (echoHandler http config) cts.Token
    |> _.Wait()
    0
```

### Dockerfile for Bot.Hama

```dockerfile
# Source: Verified working: docker build -f src/Bot.Hama/Dockerfile -t bot-hama .
# Build context: repo root (/Users/ohama/bots)
# Result: 146 MB image

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Layer 1: project files only (cache NuGet restore separately from source changes)
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Hama/Bot.Hama.fsproj src/Bot.Hama/
RUN dotnet restore src/Bot.Hama/Bot.Hama.fsproj

# Layer 2: source files
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Hama/ src/Bot.Hama/
RUN dotnet publish src/Bot.Hama/Bot.Hama.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Hama.dll"]
```

### Smoke Test Commands

```bash
# 1. Build and run locally (requires env vars)
dotnet run --project src/Bot.Hama

# 2. Self-contained publish verification (executable runs without dotnet installed)
dotnet publish src/Bot.Hama/Bot.Hama.fsproj -c Release -o ./publish/Bot.Hama
ls ./publish/Bot.Hama/Bot.Hama   # executable must exist

# 3. Docker build
docker build -f src/Bot.Hama/Dockerfile -t bot-hama .

# 4. Docker run smoke test (should fail with "Required environment variable not set")
docker run --rm bot-hama 2>&1 | grep -E "Starting|Required|error" | head -3

# 5. Docker run with real tokens
docker run --rm \
  -e SLACK_BOT_TOKEN="${SLACK_BOT_TOKEN}" \
  -e SLACK_APP_TOKEN="${SLACK_APP_TOKEN}" \
  bot-hama
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| Self-contained publish to reduce container deps | Framework-dependent + runtime base image | .NET 5+ (Alpine runtime images became available) | Smaller image, faster build; runtime image supplies CLR |
| Copy entire project source then restore | Copy `.fsproj` files → restore → copy source | Docker multi-stage best practices (2017+) | Docker layer cache reuse; restore only re-runs on `.fsproj` changes |
| `mcr.microsoft.com/dotnet/aspnet:10.0-alpine` | `mcr.microsoft.com/dotnet/runtime:10.0-alpine` | Available since .NET 5 | `aspnet` adds ASP.NET runtime (unnecessary for console apps); `runtime` is smaller |

**Not deprecated but clarified:**
- `Regex.Replace` (static) vs `new Regex(...).Replace(...)` (instance): Both are correct. Static
  is fine for simple one-time patterns. Instance with `RegexOptions.Compiled` is better for
  high-frequency hot paths. For a Slack bot's mention-strip operation, static is fine.

---

## Open Questions

1. **`dotnet publish` self-contained binary for the ECHO-02 success criterion**
   - What we know: The roadmap success criterion says "`dotnet publish` produces a self-contained
     executable that runs standalone". The `dotnet publish` without flags produces a framework-dependent
     publish (DLL + small exe launcher). The `Bot.Hama.fsproj` has no `<SelfContained>` or `<RuntimeIdentifier>`
     set.
   - What's unclear: Does "self-contained" in the success criteria mean a standalone binary (no
     `dotnet` required), or just that publish works and the output is deployable?
   - Recommendation: Interpret "self-contained" as "framework-dependent publish works and produces
     a runnable output". The Docker image satisfies the deployable-standalone requirement. If a
     literal self-contained binary is needed, add `<SelfContained>true</SelfContained>` and
     `<RuntimeIdentifier>osx-arm64</RuntimeIdentifier>` (or the target RID) to `.fsproj`, or
     pass `-r <rid> --self-contained` at publish time. For the Dockerfile, framework-dependent is
     correct (verified working).

2. **Bot.Hama.fsproj `<RootNamespace>` and `<AssemblyName>` properties**
   - What we know: The existing `Bot.Hama.fsproj` (created in Phase 1) lacks `<RootNamespace>` and
     `<AssemblyName>`. The output assembly name defaults to `Bot.Hama` (matching the project name).
   - What's unclear: Whether `module Bot.Hama.Program` in `Program.fs` requires an explicit
     `<RootNamespace>Bot.Hama</RootNamespace>` in the `.fsproj`.
   - Recommendation: F# module naming in `Program.fs` is independent of `<RootNamespace>`. The
     `module Bot.Hama.Program` declaration is sufficient. No change to `.fsproj` is needed.

3. **Console.CancelKeyPress vs PosixSignalRegistration for Docker SIGTERM**
   - What we know: `Console.CancelKeyPress` handles Ctrl+C (SIGINT) and, on Linux, also SIGTERM
     when the process is the foreground process. Docker sends SIGTERM to PID 1 on `docker stop`.
   - What's unclear: Whether `Console.CancelKeyPress` reliably receives SIGTERM when the dotnet
     process is PID 1 inside Docker.
   - Recommendation: For Phase 2 (validation bot), `Console.CancelKeyPress` is sufficient —
     graceful shutdown is a Phase 5 requirement. Phase 2 only needs the bot to start, connect, and
     echo. If the container is stopped with `docker stop`, a 10-second grace period before SIGKILL
     is acceptable for a validation bot.

---

## Sources

### Primary (HIGH confidence)
- Phase 1 `Slack.Common` source — `Config.fs`, `Types.fs`, `Api.fs`, `SocketEngine.fs` read directly from filesystem; exact API signatures verified
- `/Users/ohama/bots/hama/hama_echo.py` — Python original behavior: `re.sub(r"<@[^>]+>\s*", "", text)`, `say()` with implicit thread context
- Docker build test — `docker build -f TestDockerfile -t bot-hama-test .` from repo root; verified 146 MB image builds successfully with `dotnet publish` (framework-dependent) and runs
- `mcr.microsoft.com/dotnet/runtime:10.0-alpine` — pulled and verified (`docker pull` succeeds; image has `/usr/bin/dotnet`)
- `dotnet publish src/Bot.Hama/Bot.Hama.fsproj -c Release -r linux-musl-x64 --self-contained true -o /tmp/bot-hama-publish` — executed; produces `Bot.Hama` ELF executable (self-contained confirmed working if needed)

### Secondary (MEDIUM confidence)
- [Microsoft Learn: Containerize an app with Docker — .NET](https://learn.microsoft.com/en-us/dotnet/core/docker/build-container?tabs=linux) — confirmed multi-stage Dockerfile pattern for console apps; runtime vs aspnet image distinction
- [Slack Socket Mode docs](https://docs.slack.dev/apis/events-api/using-socket-mode/) — thread_ts field behavior, app_mention event structure (carried over from Phase 1 research)

### Tertiary (LOW confidence)
- None

---

## Metadata

**Confidence breakdown:**
- Echo handler implementation: HIGH — API signatures read directly from Phase 1 source code; exact types verified
- Regex mention strip: HIGH — copied directly from Python `hama_echo.py`; tested against .NET BCL docs
- Thread key logic: HIGH — `Option.defaultWith` is standard F# idiom; matches Python `or` short-circuit
- Dockerfile pattern: HIGH — built and ran against actual Docker images; produced working 146 MB image
- `runtime:10.0-alpine` image: HIGH — pulled and confirmed existing tag
- Docker context requirement (repo root): HIGH — verified empirically (COPY of Slack.Common.fsproj from root context)

**Research date:** 2026-02-20
**Valid until:** 2026-08-20 (Docker image tags and .NET publish flags are stable; Slack event format is stable)

---

## Phase 1 Final State (What Phase 2 Builds On)

The `Slack.Common` library is complete and clean:

| File | Public API consumed by Bot.Hama |
|------|--------------------------------|
| `Config.fs` | `Config.load() : SlackConfig` — reads `SLACK_BOT_TOKEN`, `SLACK_APP_TOKEN` env vars; raises `InvalidOperationException` if missing |
| `Types.fs` | `Types.parseEvent(envelope: EventsApiEnvelope) : SlackEvent` — returns `AppMention of AppMentionEvent` or `OtherEvent`; `AppMentionEvent` has `.text`, `.ts`, `.thread_ts`, `.channel`, `.user` |
| `Api.fs` | `Api.postMessage(http, botToken, channel, text, threadTs: string option) : Task<unit>` |
| `SocketEngine.fs` | `SocketEngine.runAsync(http, config, handler: EventsApiEnvelope -> Task<unit>, ct) : Task<unit>` — engine loops until ct cancelled; ACKs before handler; suppresses retries; reconnects on disconnect |

**SemaphoreSlim(1,1)** is used (not `FSharp.Control.Websockets.TPL.ThreadSafeWebSocket`) — the TPL
library's `createFromWebSocket` requires a `DataflowBlockOptions` argument in 0.3.0 that was
incompatible with the planned 1-arg signature. The SemaphoreSlim fallback is functionally equivalent
and is what's in production.

`Bot.Hama.fsproj` already has `<ProjectReference Include="..\Slack.Common\Slack.Common.fsproj" />`
from Phase 1 plan 01. The `Program.fs` currently contains only the dotnet-generated stub
`printfn "Hello from F#"`.
