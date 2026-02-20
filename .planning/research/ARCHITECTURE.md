# Architecture Patterns

**Domain:** F# Slack bots with Socket Mode WebSocket connections and shared library
**Researched:** 2026-02-20
**Confidence:** HIGH

---

## Recommended Architecture

A single .NET solution (`Bots.sln`) containing four projects:

```
bots-fsharp/
├── Bots.sln
├── src/
│   ├── Slack.Common/          # Shared library (.fsproj, classlib)
│   │   ├── Config.fs          # Environment variable parsing
│   │   ├── Types.fs           # Discriminated unions for Slack events
│   │   ├── SocketMode.fs      # WebSocket connection + receive loop
│   │   ├── Api.fs             # Slack REST API client (post_message)
│   │   └── Slack.Common.fsproj
│   ├── Echo/                  # Echo bot console app
│   │   ├── Program.fs
│   │   └── Echo.fsproj
│   ├── Run/                   # Command runner bot console app
│   │   ├── Program.fs
│   │   └── Run.fsproj
│   └── ClaudeBot/             # Claude CLI bot console app
│       ├── State.fs           # Per-thread mutable state (ConcurrentDictionary)
│       ├── Program.fs
│       └── ClaudeBot.fsproj
└── Makefile                   # Build, run, Docker targets
```

**Key constraint:** F# requires files within a project to be listed in dependency order in the `.fsproj` `<Compile>` element list. `Types.fs` must precede `SocketMode.fs`, which must precede `Api.fs`. The compiler enforces this strictly.

---

## Component Boundaries

| Component | Responsibility | Communicates With |
|-----------|---------------|-------------------|
| `Slack.Common / Config.fs` | Read env vars, validate required keys, expose typed config record | Bot `Program.fs` (consumed at startup) |
| `Slack.Common / Types.fs` | Define DUs for all Slack message types, event payloads, API responses | All other modules (pure types, no I/O) |
| `Slack.Common / SocketMode.fs` | Connect WebSocket, run receive loop, dispatch events to handler callback | `Api.fs` (for wss URL), `Types.fs` (for parsed events) |
| `Slack.Common / Api.fs` | HTTP REST calls: `apps.connections.open` (get WSS URL), `chat.postMessage` | `SocketMode.fs`, bot `Program.fs` |
| `Echo / Program.fs` | Wire `Config` → `Api` → `SocketMode` with echo handler | `Slack.Common` |
| `Run / Program.fs` | Wire config, implement whitelist command handler | `Slack.Common` |
| `ClaudeBot / State.fs` | Thread-keyed ConcurrentDictionary for working dirs + session guards | `ClaudeBot / Program.fs` |
| `ClaudeBot / Program.fs` | Wire config, implement Claude CLI subprocess handler with session guard | `Slack.Common`, `State.fs` |

**Boundary rule:** `Slack.Common` has zero knowledge of bot-specific logic. Bots depend on `Slack.Common`; `Slack.Common` never depends on bots. Bot-specific state (e.g., per-thread working directory) lives only in the bot project.

---

## Data Flow

### WebSocket → Handler → API Response

```
1. STARTUP
   Program.fs
     → Config.fs: read env vars → BotConfig record (fail fast if missing)
     → Api.fs: POST apps.connections.open → get wss:// URL
     → SocketMode.fs: ClientWebSocket.ConnectAsync wss:// URL

2. RECEIVE LOOP (long-running async loop)
   SocketMode.fs receive loop
     → ClientWebSocket.ReceiveAsync → raw UTF-8 bytes
     → JsonSerializer.Deserialize → SocketModeEnvelope DU
     → match envelope.type with
         | "hello"      → log connection established, start ping
         | "disconnect" → reconnect (call step 1 again)
         | "events_api" → deserialize payload → SlackEvent DU
             → match event.type with
                 | AppMention → extract text, strip bot mention
                 → call handler: appMentionHandler config event
                     → handler returns: Async<string> (reply text)
                 → Api.fs: chat.postMessage reply
             → send ACK: { "envelope_id": envelope.envelope_id }

3. ACK (must send before handler completes for events_api)
   SocketMode.fs
     → immediately send ACK JSON after receiving envelope
     → handler runs concurrently (fire-and-forget for slow handlers)
```

**Critical timing:** Slack requires ACK within 3 seconds or it retries. Send ACK immediately on receipt; run the handler concurrently. For fast handlers (Echo, Run), sequential is fine. For ClaudeBot (subprocess may take 120s), ACK must be sent before spawning the subprocess.

### State Flow (ClaudeBot only)

```
AppMention received
  → tkey = thread_ts ?? ts
  → State.fs: check SESSION_RUNNING[tkey]
      → if true: reply "already running", return
      → if false: set SESSION_RUNNING[tkey] = true
  → run claude subprocess (async with timeout)
  → State.fs: SESSION_RUNNING[tkey] = false
  → post result to Slack thread
```

---

## Patterns to Follow

### Pattern 1: Discriminated Unions for Slack Message Types

**What:** Model all Slack Socket Mode message variants as a discriminated union, not as stringly-typed JSON access.

**When:** Always. F# DUs give exhaustive match compilation checks.

```fsharp
// Types.fs
type SocketModeMessage =
    | Hello of numConnections: int
    | EventsApi of envelopeId: string * payload: SlackPayload * retryNum: int option
    | Disconnect of reason: string
    | Unknown of rawJson: string

type SlackPayload =
    | AppMention of channelId: string * text: string * ts: string * threadTs: string option
    | UnhandledEvent of eventType: string

type BotConfig = {
    BotToken: string
    AppToken: string
}
```

**Benefit:** The compiler warns if a new message type is added but not handled. No runtime `KeyNotFoundException` from dict access.

### Pattern 2: task { } Over async { } for WebSocket I/O

**What:** Use `task { }` computation expression for the receive loop and HTTP calls, because `System.Net.WebSockets.ClientWebSocket` and `System.Net.Http.HttpClient` expose `Task<T>` APIs.

**When:** Any code calling .NET BCL async APIs (WebSocket, HttpClient, Process).

```fsharp
// SocketMode.fs
let receiveLoop (ws: ClientWebSocket) (handler: SocketModeMessage -> Task<unit>) =
    task {
        let buffer = ArraySegment<byte>(Array.zeroCreate 65536)
        while ws.State = WebSocketState.Open do
            let! result = ws.ReceiveAsync(buffer, CancellationToken.None)
            let json = Encoding.UTF8.GetString(buffer.Array, 0, result.Count)
            let msg = parseMessage json
            do! handler msg
    }
```

**When to use async { } instead:** If composing pure F# async workflows without .NET BCL interop (e.g., Async.Parallel, Async.StartChild for managing multiple bots in one process). However, for this project each bot is its own process, so `task { }` is the right choice throughout.

**Converting between them:** Use `Async.AwaitTask` to consume a `Task<T>` from `async { }`, or `|> Async.StartAsTask` to expose an `Async<T>` to Task-based callers.

### Pattern 3: Result Type for Configuration Validation

**What:** Return `Result<BotConfig, string>` from config loading rather than throwing exceptions. Fail fast at startup with a clear error message.

**When:** Reading required environment variables at startup.

```fsharp
// Config.fs
let load () : Result<BotConfig, string> =
    match Environment.GetEnvironmentVariable("SLACK_BOT_TOKEN"),
          Environment.GetEnvironmentVariable("SLACK_APP_TOKEN") with
    | null, _ -> Error "SLACK_BOT_TOKEN is not set"
    | _, null -> Error "SLACK_APP_TOKEN is not set"
    | token, appToken -> Ok { BotToken = token; AppToken = appToken }

// Program.fs
[<EntryPoint>]
let main _ =
    match Config.load() with
    | Error msg ->
        eprintfn "Config error: %s" msg
        1
    | Ok config ->
        // start bot
        0
```

### Pattern 4: ConcurrentDictionary for Per-Thread State (ClaudeBot)

**What:** Use `System.Collections.Concurrent.ConcurrentDictionary<string, string>` for working directories and `ConcurrentDictionary<string, bool>` for session guards. This directly mirrors the Python `threading.Lock` + dict pattern.

**When:** ClaudeBot only. Echo and Run bots are stateless.

```fsharp
// State.fs
open System.Collections.Concurrent

let private threadDirs = ConcurrentDictionary<string, string>()
let private sessionRunning = ConcurrentDictionary<string, bool>()

let getDir (threadKey: string) (baseDir: string) =
    match threadDirs.TryGetValue(threadKey) with
    | true, dir -> dir
    | false, _ -> baseDir

let setDir (threadKey: string) (path: string) =
    threadDirs.[threadKey] <- path

/// Returns true if acquired (session was not running), false if already running.
let tryAcquireSession (threadKey: string) : bool =
    sessionRunning.TryAdd(threadKey, true)

let releaseSession (threadKey: string) =
    sessionRunning.TryRemove(threadKey) |> ignore
```

**Note:** `ConcurrentDictionary.TryAdd` is atomic — it returns `false` if the key already exists. This replaces the Python `threading.Lock` + `SESSION_RUNNING[key]` pattern cleanly.

### Pattern 5: Subprocess Execution with Timeout (ClaudeBot)

**What:** Use `System.Diagnostics.Process` with async stdout/stderr capture and a `CancellationTokenSource` timeout.

**When:** ClaudeBot subprocess calls to the claude CLI.

```fsharp
let runProcess (bin: string) (args: string list) (cwd: string) (timeoutSec: int) =
    task {
        use cts = new CancellationTokenSource(TimeSpan.FromSeconds(float timeoutSec))
        use p = new Process()
        p.StartInfo.FileName <- bin
        p.StartInfo.Arguments <- String.concat " " args
        p.StartInfo.WorkingDirectory <- cwd
        p.StartInfo.RedirectStandardOutput <- true
        p.StartInfo.RedirectStandardError <- true
        p.StartInfo.UseShellExecute <- false
        p.Start() |> ignore
        let! stdout = p.StandardOutput.ReadToEndAsync(cts.Token)
        let! stderr = p.StandardError.ReadToEndAsync(cts.Token)
        do! p.WaitForExitAsync(cts.Token)
        return Ok (stdout + stderr)
    }
    |> Task.catch  // wrap OperationCanceledException → Error "timeout"
```

**Known issue:** Reading stdout and stderr sequentially can deadlock if the process fills one buffer. Read both concurrently using `Task.WhenAll`. See the data flow section — this is a known .NET pitfall.

### Pattern 6: File Order in .fsproj

**What:** F# requires source files to be in compilation order within the `.fsproj`. Types must be declared before they are used.

**When:** Every F# project.

```xml
<!-- Slack.Common.fsproj -->
<ItemGroup>
  <Compile Include="Config.fs" />    <!-- no deps -->
  <Compile Include="Types.fs" />     <!-- no deps -->
  <Compile Include="Api.fs" />       <!-- depends on Types, Config -->
  <Compile Include="SocketMode.fs" /> <!-- depends on Types, Api -->
</ItemGroup>
```

---

## Anti-Patterns to Avoid

### Anti-Pattern 1: Shared Mutable Global State Across Bots

**What:** Putting per-bot state (thread dirs, session flags) into `Slack.Common`.

**Why bad:** Bots run as separate processes. State in a shared library that is compiled into each binary is fine, but state in a shared *service* or *singleton* would not be. More importantly, ClaudeBot's state is bot-specific — embedding it in the shared lib violates separation of concerns and makes the shared lib harder to reuse.

**Instead:** Keep `ConcurrentDictionary` state in the `ClaudeBot` project only. `Slack.Common` is stateless.

### Anti-Pattern 2: Synchronous WebSocket Blocking on Main Thread

**What:** Calling `Async.RunSynchronously` or `.Result` on the receive loop from `Program.fs` in a way that blocks OS thread allocation.

**Why bad:** `ClientWebSocket.ReceiveAsync` parks efficiently on I/O completion ports. Blocking a thread on it wastes resources and can deadlock under certain scheduler conditions.

**Instead:** Use `task { }` throughout and end `Program.fs` with:

```fsharp
receiveLoop ws handler |> _.Wait()
```

Or use `Async.RunSynchronously` at the outermost level only (once, at the entry point).

### Anti-Pattern 3: Deserializing Slack JSON Eagerly Into a Full Object Graph

**What:** Defining one giant F# record that maps every possible Slack event field, then deserializing all incoming messages into it.

**Why bad:** Slack events are heterogeneous. A `hello` message has completely different fields than an `events_api` message. A monolithic record will have many `option` fields, and new event types can break deserialization.

**Instead:** Two-phase deserialization: first deserialize only `type` and `envelope_id`, then dispatch to type-specific deserialization based on `type`. Use a DU to represent the result.

### Anti-Pattern 4: One Project for All Three Bots

**What:** Putting Echo, Run, and ClaudeBot handlers into a single executable with a command-line switch to choose which bot to run.

**Why bad:** Harder to deploy independently (must stop/start all bots to deploy one), harder to size Docker containers differently, loses the clean separation of concerns.

**Instead:** Three separate console app projects in the same solution. `dotnet build` builds all. Each has its own `Dockerfile` and Docker Compose entry.

### Anti-Pattern 5: Ignoring Slack Retry Headers

**What:** Processing all incoming Socket Mode events without checking `retry_num` / `retry_reason`.

**Why bad:** If ACK is slow or missed, Slack resends the event. The ClaudeBot would spawn a duplicate subprocess call (120s timeout each).

**Instead:** In `SocketMode.fs`, check the `RetryAttempt` field on `EventsApi` messages and skip re-delivery if `retryAttempt > 0`:

```fsharp
| EventsApi(_, _, Some retryNum) when retryNum > 0 ->
    // ACK but do not handle
    do! sendAck envelopeId ws
```

---

## Build Order

Build the shared library first, then the bot projects (the .NET build system handles this automatically via `ProjectReference`).

**Recommended build order for manual understanding:**

1. `Slack.Common` — no dependencies, builds first
2. `Echo` — depends on `Slack.Common`
3. `Run` — depends on `Slack.Common`
4. `ClaudeBot` — depends on `Slack.Common`

**CLI setup commands:**

```bash
# Create solution
dotnet new sln -o bots-fsharp
cd bots-fsharp

# Create shared library
dotnet new classlib -lang "F#" -o src/Slack.Common
dotnet sln add src/Slack.Common/Slack.Common.fsproj

# Create bot executables
dotnet new console -lang "F#" -o src/Echo
dotnet new console -lang "F#" -o src/Run
dotnet new console -lang "F#" -o src/ClaudeBot
dotnet sln add src/Echo/Echo.fsproj src/Run/Run.fsproj src/ClaudeBot/ClaudeBot.fsproj

# Wire dependencies
dotnet add src/Echo/Echo.fsproj reference src/Slack.Common/Slack.Common.fsproj
dotnet add src/Run/Run.fsproj reference src/Slack.Common/Slack.Common.fsproj
dotnet add src/ClaudeBot/ClaudeBot.fsproj reference src/Slack.Common/Slack.Common.fsproj

# Add NuGet packages to shared lib
cd src/Slack.Common
dotnet add package System.Net.WebSockets.Client   # included in .NET 8, no separate package needed
dotnet add package System.Text.Json               # included in .NET 8
dotnet add package DotNetEnv                      # for .env file loading
```

**Phase implication:** Build `Slack.Common` (Phase 1) before any bot (Phase 2+). Do not start bot implementations until `Slack.Common` compiles and the Socket Mode receive loop is verified end-to-end with a test harness or the Echo bot.

---

## Scalability Considerations

These bots are single-instance, long-running processes. Slack Socket Mode supports at most one active connection per app token. Scalability is not a concern for this project, but resource hygiene is.

| Concern | Approach |
|---------|----------|
| WebSocket receive buffer | Use `ArraySegment<byte>` with adequate size (65536); handle multi-frame messages by accumulating until `EndOfMessage` |
| Subprocess concurrency (ClaudeBot) | Per-thread session guard via `ConcurrentDictionary.TryAdd` prevents parallel subprocess runs per thread; threads can run concurrently |
| Memory: per-thread state growth | No eviction policy in Python version; F# port should match (no eviction). Acceptable for a personal bot with bounded thread count |
| Reconnection | `SocketMode.fs` should implement exponential backoff reconnect on `disconnect` message or WebSocket close |

---

## Configuration Pattern

Use `DotNetEnv` to load `.env` files at startup (preserving parity with Python's dotenv pattern), then read via `System.Environment.GetEnvironmentVariable`. Do not use `Microsoft.Extensions.Configuration` — it adds unnecessary complexity for single-binary console apps with no DI container.

```fsharp
// Program.fs (each bot)
[<EntryPoint>]
let main _ =
    DotNetEnv.Env.Load()   // loads .env from current directory
    match Config.load() with
    | Error msg -> eprintfn "%s" msg; 1
    | Ok cfg   -> runBot cfg; 0
```

Environment variables used (from existing Python bots):

| Variable | Required By | Default |
|----------|-------------|---------|
| `SLACK_BOT_TOKEN` | All bots | (required) |
| `SLACK_APP_TOKEN` | All bots | (required) |
| `CLAUDE_BIN` | ClaudeBot | `/Users/ohama/.local/bin/claude` |
| `HAMA_BASE_DIR` | ClaudeBot | `~/bots` |
| `HAMA_CLAUDE_TIMEOUT_SEC` | ClaudeBot | `120` |
| `HAMA_MAX_REPLY_CHARS` | ClaudeBot | `3500` |

---

## Sources

- [F# Get Started with Command-Line Tools — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/fsharp/get-started/get-started-command-line) — multi-project solution structure (HIGH confidence)
- [Async and Task Programming — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/fsharp/tutorials/async) — async vs task CE guidance (HIGH confidence)
- [Task Expressions — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/fsharp/language-reference/task-expressions) — task { } for .NET interop (HIGH confidence)
- [FSharp.Control.WebSockets — GitHub](https://github.com/TheAngryByrd/FSharp.Control.WebSockets) — F# WebSocket receive loop patterns (MEDIUM confidence — library exists but project should use raw ClientWebSocket for zero extra deps)
- [Slack Socket Mode Protocol](https://api.slack.com/apis/socket-mode) — envelope format, ACK requirement, message types (HIGH confidence)
- [Using Socket Mode — Slack Developer Docs](https://docs.slack.dev/apis/events-api/using-socket-mode/) — 3-second ACK window, retry behavior (HIGH confidence)
- [ConcurrentDictionary — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/api/system.collections.concurrent.concurrentdictionary-2) — thread-safe TryAdd for session guard (HIGH confidence)
- [Results — F# Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/fsharp/language-reference/results) — Result type usage (HIGH confidence)
- [System.Diagnostics.Process async patterns — GitHub gist](https://gist.github.com/AlexMAS/276eed492bc989e13dcce7c78b9e179d) — subprocess stdout/stderr async capture (MEDIUM confidence — known deadlock pitfall)
- [F# for Fun and Profit — Organizing Modules](https://fsharpforfunandprofit.com/posts/recipe-part3/) — F# file ordering constraint (HIGH confidence)
- [DotNetEnv — Dusted Codes](https://dusted.codes/dotenv-in-dotnet) — .env loading in .NET (HIGH confidence)
