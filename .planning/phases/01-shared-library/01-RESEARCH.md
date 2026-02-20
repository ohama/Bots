# Phase 1: Shared Library - Research

**Researched:** 2026-02-20
**Domain:** F# / .NET 10 — Slack Socket Mode WebSocket client, discriminated union modeling, task-based async
**Confidence:** HIGH

---

## Summary

This phase builds `Slack.Common`, a pure F# .NET 10 library that owns the entire Slack Socket Mode
connection lifecycle. The existing Python bots (`claude/claude_persist.py`, `hama/hama_echo.py`,
`hama/hama_run.py`) use `slack_bolt` + `SocketModeHandler`, which abstract away all WebSocket and
ACK logic. The F# rewrite implements that abstraction layer from scratch using only .NET primitives.

The standard approach is: `ClientWebSocket` (built-in) for the WebSocket connection, `HttpClient`
(built-in) for `apps.connections.open`, `System.Text.Json` + `FSharp.SystemTextJson` for envelope
deserialization into discriminated unions, and `FSharp.Control.Websockets.TPL` for serialized
(FIFO) WebSocket sends. The `task {}` computation expression is used throughout — not `async {}` —
because .NET BCL APIs (`ReceiveAsync`, `SendAsync`, `PostAsync`, etc.) return `Task<T>` directly and
awaiting them inside `async {}` would require `Async.AwaitTask` wrappers everywhere, introduce
`AggregateException` wrapping on exceptions, and lose debugging fidelity.

Key planning constraint: the receive loop must ACK (`envelope_id` echo back over the same WebSocket)
within 3 seconds of receiving any `events_api` envelope — before executing any handler logic. The
WebSocket send path must be serialized because .NET's `ClientWebSocket.SendAsync` throws
`InvalidOperationException` if two concurrent sends are in flight simultaneously.

**Primary recommendation:** Use `FSharp.Control.Websockets.TPL 0.3.0` for thread-safe sends.
If that library is unavailable or problematic, fall back to a `SemaphoreSlim(1,1)` guard around
`SendAsync` — this is a ~10-line fallback that is well-understood and has no extra dependencies.

---

## Standard Stack

### Core

| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| `System.Net.WebSockets.ClientWebSocket` | .NET 10 built-in | WebSocket client — connect, receive, send, close | No dependency; .NET BCL; HTTP/1.1 wss:// support by default |
| `System.Net.Http.HttpClient` | .NET 10 built-in | POST to `apps.connections.open`, POST to `chat.postMessage` | Standard BCL HTTP client; singleton-safe |
| `System.Text.Json` | .NET 10 built-in | JSON serialization/deserialization of Slack envelopes and API requests | Fast, allocating-light, built-in |
| `FSharp.SystemTextJson` | **1.4.36** (Jun 2025) | Adds discriminated union + option support to `System.Text.Json` | Only maintained library bridging F# DUs and STJ; supports `JsonUnionEncoding` |
| `FSharp.Control.Websockets.TPL` | **0.3.0** | Thread-safe WebSocket send/receive via FIFO channel | Prevents `InvalidOperationException` on concurrent sends; uses `task {}` API |

### Supporting

| Library | Version | Purpose | When to Use |
|---------|---------|---------|-------------|
| `Microsoft.IO.RecyclableMemoryStream` | Pulled in by FSharp.Control.Websockets.TPL | Low-alloc stream pooling for WebSocket frame buffers | Automatically used by TPL library; no direct usage needed |

### Alternatives Considered

| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| `FSharp.Control.Websockets.TPL` | `SemaphoreSlim(1,1)` guard | Fallback is ~10 lines, no dep, slightly more boilerplate but fully correct |
| `FSharp.SystemTextJson` | Manual `JsonDocument` parsing | Manual parsing avoids a dependency but requires writing a custom `type`-field dispatcher; worthwhile only if DU count is small |
| `FSharp.SystemTextJson` | `Newtonsoft.Json` | Newtonsoft supports F# DUs via `DiscriminatedUnionConverter` but adds heavier dependency with slower cold start |
| `ClientWebSocket` (HTTP/1.1) | HTTP/2 WebSocket variant | Slack uses standard `wss://` — HTTP/1.1 is correct; HTTP/2 WebSocket needs `HttpMessageInvoker` and is unnecessary here |

### Installation

```bash
# Add to Slack.Common library project
dotnet add src/Slack.Common/Slack.Common.fsproj package FSharp.SystemTextJson
dotnet add src/Slack.Common/Slack.Common.fsproj package FSharp.Control.Websockets.TPL
```

---

## Architecture Patterns

### Recommended Project Structure

```
Bots.sln
├── src/
│   ├── Slack.Common/
│   │   ├── Slack.Common.fsproj     # <OutputType>Library</OutputType>, net10.0, F#
│   │   ├── Config.fs               # Env-var loader — SLACK_BOT_TOKEN, SLACK_APP_TOKEN
│   │   ├── Types.fs                # Discriminated unions for all Slack message variants
│   │   ├── Api.fs                  # apps.connections.open + chat.postMessage (HttpClient)
│   │   └── SocketEngine.fs         # WebSocket connect, receive loop, ACK, reconnect
│   ├── Bot.Hama/
│   │   ├── Bot.Hama.fsproj         # Console app stub; references Slack.Common
│   │   └── Program.fs              # Entry point placeholder
│   ├── Bot.Claude/
│   │   ├── Bot.Claude.fsproj       # Console app stub; references Slack.Common
│   │   └── Program.fs
│   └── Bot.Third/
│       ├── Bot.Third.fsproj        # Console app stub; references Slack.Common
│       └── Program.fs
```

F# files within a project are compiled in declaration order. The `.fsproj` must list files in
dependency order: `Config.fs` → `Types.fs` → `Api.fs` → `SocketEngine.fs`.

### Pattern 1: Solution + Library + Console App Scaffold

**What:** CLI commands to create solution, library, three console stubs, and wire references.
**When to use:** Task 01-01 (solution scaffold).

```bash
# Create solution
dotnet new sln -n Bots

# Create shared library
dotnet new classlib -lang "F#" -o src/Slack.Common
dotnet sln add src/Slack.Common/Slack.Common.fsproj

# Create three bot console app stubs
dotnet new console -lang "F#" -o src/Bot.Hama
dotnet new console -lang "F#" -o src/Bot.Claude
dotnet new console -lang "F#" -o src/Bot.Third

dotnet sln add src/Bot.Hama/Bot.Hama.fsproj
dotnet sln add src/Bot.Claude/Bot.Claude.fsproj
dotnet sln add src/Bot.Third/Bot.Third.fsproj

# Wire library references into each console app
dotnet add src/Bot.Hama/Bot.Hama.fsproj reference src/Slack.Common/Slack.Common.fsproj
dotnet add src/Bot.Claude/Bot.Claude.fsproj reference src/Slack.Common/Slack.Common.fsproj
dotnet add src/Bot.Third/Bot.Third.fsproj reference src/Slack.Common/Slack.Common.fsproj
```

Verification: `dotnet build Bots.sln` must succeed with zero errors.

### Pattern 2: Discriminated Unions for Slack Messages (Types.fs)

**What:** Model the three Slack Socket Mode message variants as a DU.
**When to use:** Task 01-02 (types and config).

```fsharp
// Source: Slack Socket Mode docs + FSharp.SystemTextJson
module Slack.Common.Types

open System.Text.Json.Serialization

[<JsonFSharpConverter(JsonUnionEncoding.UntaggedUnion)>]
type SlackEnvelope =
    | Hello of helloPayload: HelloPayload
    | EventsApi of eventsApiPayload: EventsApiEnvelope
    | Disconnect of disconnectPayload: DisconnectPayload

type HelloPayload = {
    connection_info: {| app_id: string |}
    num_connections: int
}

type EventsApiEnvelope = {
    envelope_id: string
    payload: EventsApiPayload
    accepts_response_payload: bool
    retry_attempt: int option    // present on retry; 0 = first delivery
    retry_reason: string option
}

type EventsApiPayload = {
    event: SlackEvent
}

[<JsonFSharpConverter(JsonUnionEncoding.UntaggedUnion)>]
type SlackEvent =
    | AppMention of appMentionEvent: AppMentionEvent
    | OtherEvent

type AppMentionEvent = {
    text: string
    ts: string
    thread_ts: string option
    channel: string
    user: string
}

type DisconnectPayload = {
    reason: string  // "link_disabled" | "warning" | "refresh_requested"
    debug_info: {| host: string |}
}
```

**Note on DU JSON deserialization:** Slack uses a `"type"` field to discriminate message variants
(`"hello"`, `"events_api"`, `"disconnect"`). `FSharp.SystemTextJson` with
`JsonUnionEncoding.InternalTag` and `JsonUnionEncoding.UnwrapOption` is the correct encoding.
Alternatively, deserialize to `JsonDocument` first, read `root.GetProperty("type").GetString()`,
then pattern-match to deserialize the remainder into the appropriate record type. The manual
`JsonDocument` approach is simpler for exactly 3 variants and avoids DU encoding complexity.

**Recommended: use manual JsonDocument dispatch** (no custom union encoding needed):

```fsharp
// Simpler alternative — no FSharp.SystemTextJson DU encoding config needed
let parseEnvelope (json: string) : SlackEnvelope =
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    match root.GetProperty("type").GetString() with
    | "hello"      -> Hello (JsonSerializer.Deserialize<HelloPayload>(root))
    | "events_api" -> EventsApi (JsonSerializer.Deserialize<EventsApiEnvelope>(root))
    | "disconnect" -> Disconnect (JsonSerializer.Deserialize<DisconnectPayload>(root))
    | other        -> failwithf "Unknown Slack envelope type: %s" other
```

`FSharp.SystemTextJson` is still needed for serializing F# records/options in API request/response
types but the top-level envelope dispatch is cleaner as a manual switch.

### Pattern 3: Config Loading from Environment Variables (Config.fs)

**What:** Load `SLACK_BOT_TOKEN`, `SLACK_APP_TOKEN` at startup; fail fast if missing.
**When to use:** Task 01-02 (types and config).

```fsharp
module Slack.Common.Config

open System

type SlackConfig = {
    BotToken: string      // xoxb-... — used for chat.postMessage
    AppToken: string      // xapp-... — used for apps.connections.open
}

let load () : SlackConfig =
    let require name =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> failwithf "Required env var not set: %s" name
        | v -> v
    {
        BotToken = require "SLACK_BOT_TOKEN"
        AppToken = require "SLACK_APP_TOKEN"
    }
```

### Pattern 4: apps.connections.open API Call (Api.fs)

**What:** POST to Slack REST API with `Authorization: Bearer <xapp-token>`, parse `url` from JSON.
**When to use:** Task 01-03 (API layer).

```fsharp
// Source: Slack docs — POST https://slack.com/api/apps.connections.open
// Auth: app-level token (SLACK_APP_TOKEN / xapp-...) in Authorization header
// Body: empty or application/x-www-form-urlencoded
// Response: { "ok": true, "url": "wss://..." }
module Slack.Common.Api

open System.Net.Http
open System.Text.Json
open System.Threading.Tasks

let openConnection (http: HttpClient) (appToken: string) : Task<string> =
    task {
        use req = new HttpRequestMessage(HttpMethod.Post, "https://slack.com/api/apps.connections.open")
        req.Headers.Authorization <- Headers.AuthenticationHeaderValue("Bearer", appToken)
        req.Content <- new StringContent("", System.Text.Encoding.UTF8, "application/x-www-form-urlencoded")
        let! resp = http.SendAsync(req)
        resp.EnsureSuccessStatusCode() |> ignore
        let! body = resp.Content.ReadAsStringAsync()
        use doc = JsonDocument.Parse(body)
        let ok = doc.RootElement.GetProperty("ok").GetBoolean()
        if not ok then
            let err = doc.RootElement.GetProperty("error").GetString()
            failwithf "apps.connections.open failed: %s" err
        return doc.RootElement.GetProperty("url").GetString()
    }

let postMessage (http: HttpClient) (botToken: string) (channel: string) (text: string) (threadTs: string option) : Task<unit> =
    task {
        // Serialize payload as JSON for chat.postMessage
        let payload =
            match threadTs with
            | Some ts -> {| channel=channel; text=text; thread_ts=ts |}
            | None    -> {| channel=channel; text=text; thread_ts="" |}
        let json = JsonSerializer.Serialize(payload)
        use req = new HttpRequestMessage(HttpMethod.Post, "https://slack.com/api/chat.postMessage")
        req.Headers.Authorization <- Headers.AuthenticationHeaderValue("Bearer", botToken)
        req.Content <- new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        let! resp = http.SendAsync(req)
        resp.EnsureSuccessStatusCode() |> ignore
    }
```

**Key:** `apps.connections.open` requires the **app-level token** (`xapp-...`), NOT the bot token.
Sending the token as a POST body parameter instead of the `Authorization` header results in an error.

### Pattern 5: Socket Mode Engine — Receive Loop + ACK (SocketEngine.fs)

**What:** Connect WebSocket, loop receiving messages, ACK immediately, dispatch to handler, reconnect on disconnect.
**When to use:** Task 01-04 (Socket Mode engine).

```fsharp
// Source: System.Net.WebSockets docs + FSharp.Control.Websockets.TPL README
module Slack.Common.SocketEngine

open System
open System.Net.WebSockets
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open FSharp.Control.Websockets.TPL

// ACK an envelope_id back over the WebSocket (must happen within 3 seconds)
let private sendAck (tsws: ThreadSafeWebSocket) (envelopeId: string) (ct: CancellationToken) : Task<unit> =
    task {
        let ackJson = JsonSerializer.Serialize({| envelope_id = envelopeId |})
        let! result = ThreadSafeWebSocket.sendMessageAsUTF8 tsws ct ackJson
        match result with
        | Error ex -> ex.Throw()
        | Ok () -> ()
    }

// Main connection loop — reconnects on disconnect message
let runAsync
    (http: System.Net.Http.HttpClient)
    (appToken: string)
    (handler: Types.EventsApiEnvelope -> Task<unit>)
    (ct: CancellationToken) : Task<unit> =
    task {
        let mutable keepRunning = true
        while keepRunning && not ct.IsCancellationRequested do
            // 1. Get WSS URL
            let! wssUrl = Api.openConnection http appToken
            use ws = new ClientWebSocket()
            do! ws.ConnectAsync(Uri(wssUrl), ct)
            let tsws = ThreadSafeWebSocket.createFromWebSocket ws

            // 2. Receive loop
            let mutable connected = true
            while connected && ws.State = WebSocketState.Open do
                let! received = ThreadSafeWebSocket.receiveMessageAsUTF8 tsws ct

                match received with
                | Error ex ->
                    eprintfn "WebSocket receive error: %A" ex.SourceException
                    connected <- false
                | Ok (WebSocket.ReceiveUTF8Result.Closed _) ->
                    connected <- false
                | Ok (WebSocket.ReceiveUTF8Result.String json) ->
                    match Types.parseEnvelope json with
                    | Types.Hello _ ->
                        printfn "Slack Socket Mode: connected"
                    | Types.Disconnect _ ->
                        printfn "Slack: disconnect received, reconnecting..."
                        connected <- false  // exits inner loop, outer loop reconnects
                    | Types.EventsApi envelope ->
                        // ACK BEFORE handler — within 3 seconds required
                        do! sendAck tsws envelope.envelope_id ct
                        // Ignore retries (retry_attempt > 0 means duplicate)
                        let isRetry = envelope.retry_attempt |> Option.exists (fun n -> n > 0)
                        if not isRetry then
                            do! handler envelope
    }
```

### Pattern 6: SemaphoreSlim Fallback (if FSharp.Control.Websockets.TPL is not used)

**What:** Serialize WebSocket sends with a `SemaphoreSlim(1,1)` guard.
**When to use:** If the TPL library causes issues (dependency conflict, API mismatch).

```fsharp
let private sendSem = new SemaphoreSlim(1, 1)

let private sendJson (ws: ClientWebSocket) (json: string) (ct: CancellationToken) : Task<unit> =
    task {
        do! sendSem.WaitAsync(ct)
        try
            let bytes = Encoding.UTF8.GetBytes(json)
            do! ws.SendAsync(
                    ArraySegment<byte>(bytes),
                    WebSocketMessageType.Text,
                    endOfMessage = true,
                    cancellationToken = ct)
        finally
            sendSem.Release() |> ignore
    }
```

### Anti-Patterns to Avoid

- **`async {}` instead of `task {}`:** All .NET WebSocket and HttpClient APIs return `Task<T>`.
  Using `async {}` requires `Async.AwaitTask` on every call, wraps exceptions in `AggregateException`,
  and degrades debuggability. Use `task {}` exclusively.
- **Recursive `task {}` loops for the receive loop:** `task {}` does not support tail-calls.
  A recursive `task {}` function that calls itself with `return!` creates an unbounded chain of
  tasks. Use `while` loops inside a single `task {}` block instead.
- **Calling `SendAsync` concurrently:** .NET's `ClientWebSocket.SendAsync` throws
  `InvalidOperationException` if two sends are in flight simultaneously. ACKs and any proactive
  sends (e.g., from handler callbacks) must be serialized. Use `FSharp.Control.Websockets.TPL` or
  `SemaphoreSlim(1,1)`.
- **Sending the app token as a POST body parameter to `apps.connections.open`:** Slack requires
  the token in the `Authorization: Bearer` header. Body parameter auth returns an error.
- **Skipping `hello` message validation:** The first message after WebSocket connect is always
  `hello`. If the first message is not `hello`, the connection is malformed.
- **Not appending `?debug_reconnects=true` during development:** This shortens the disconnect
  timeout to 360 seconds so reconnect logic can be tested faster.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Serialized WebSocket sends | Custom lock or channel | `FSharp.Control.Websockets.TPL 0.3.0` (or `SemaphoreSlim(1,1)` fallback) | .NET WebSocket crashes on concurrent sends; the FIFO pattern has edge cases around error propagation |
| Multi-frame WebSocket message buffering | Manual byte-array accumulation loop | `FSharp.Control.Websockets.TPL` `receiveMessageAsUTF8` | Correctly accumulates frames until `EndOfMessage=true`; handles encoding correctly |
| F# record JSON deserialization | `JsonDocument` field-by-field extraction for every record | `System.Text.Json` with `FSharp.SystemTextJson` | F# records with `option` fields are not natively supported by `System.Text.Json`; manual extraction is error-prone |
| Connection URL caching | Store WSS URL, reuse across reconnects | Always call `apps.connections.open` fresh | WSS URLs are temporary credentials; they expire; reuse will fail |

**Key insight:** The only truly custom piece is the envelope dispatch logic and the ACK-before-handler
pattern. Everything else (HTTP, WebSocket, JSON, send serialization) has established library or BCL
solutions that handle edge cases the hand-rolled version would miss.

---

## Common Pitfalls

### Pitfall 1: Recursive `task {}` Causes Stack Overflow
**What goes wrong:** Writing the receive loop as a tail-recursive `task {}` function (e.g., `let rec loop() = task { ...; return! loop() }`) causes an unbounded chain of `Task` allocations and eventual `StackOverflowException` at high message volumes.
**Why it happens:** Unlike `async {}`, `task {}` does not optimize tail-calls. Each `return!` registers the current task as awaiting the next.
**How to avoid:** Use `while ws.State = WebSocketState.Open do` inside a single `task {}` block.
**Warning signs:** Stack depth growing proportionally to message count; `StackOverflowException` after extended uptime.

### Pitfall 2: Concurrent WebSocket Sends Crash the Connection
**What goes wrong:** If the ACK send and a handler-initiated `chat.postMessage` reply race on the same WebSocket send path, `InvalidOperationException: There is already one outstanding 'SendAsync' call` is thrown, killing the connection.
**Why it happens:** `ClientWebSocket.SendAsync` is documented as allowing at most one outstanding send at a time.
**How to avoid:** All sends go through `ThreadSafeWebSocket` (TPL library) or through a `SemaphoreSlim(1,1)` guard. Never call `ws.SendAsync` directly from multiple concurrent code paths.
**Warning signs:** `InvalidOperationException` in logs; connection drops under load.

### Pitfall 3: ACK After Handler Causes Slack Retries
**What goes wrong:** If the handler (which may call `claude` subprocess or do other slow work) runs before the ACK is sent, the 3-second window expires, Slack retries, and the event is processed twice.
**Why it happens:** Handlers for the `claude` bot take up to 120 seconds (subprocess timeout).
**How to avoid:** Always send the ACK on `envelope_id` immediately upon receiving an `events_api` message, before awaiting the handler. Then `do! handler envelope` after.
**Warning signs:** Duplicate Slack messages; `retry_attempt > 0` events arriving frequently.

### Pitfall 4: Using Bot Token for `apps.connections.open`
**What goes wrong:** `apps.connections.open` returns `{ "ok": false, "error": "invalid_auth" }` or similar.
**Why it happens:** `apps.connections.open` requires an **app-level token** (`xapp-...`, `SLACK_APP_TOKEN`). Bot tokens (`xoxb-...`) are rejected.
**How to avoid:** Use `SLACK_APP_TOKEN` for `apps.connections.open`; use `SLACK_BOT_TOKEN` for `chat.postMessage`.
**Warning signs:** `ok: false` response on startup before WebSocket connect.

### Pitfall 5: F# File Order in .fsproj
**What goes wrong:** `Types.fs` references a type from `Config.fs` but `Types.fs` is listed first in the `.fsproj` `<Compile>` items — compiler error about undefined type.
**Why it happens:** F# compiles files strictly in the order listed in `.fsproj`. Unlike C#, there is no cross-file forward reference.
**How to avoid:** List files in dependency order: `Config.fs` → `Types.fs` → `Api.fs` → `SocketEngine.fs`.
**Warning signs:** "The value or constructor 'X' is not defined" at compile time.

### Pitfall 6: Multi-Frame WebSocket Messages
**What goes wrong:** A large Slack envelope is split across two WebSocket frames. Reading only the first frame produces malformed JSON; `JsonDocument.Parse` throws.
**Why it happens:** `ClientWebSocket.ReceiveAsync` returns one frame at a time. `EndOfMessage` is `false` when more frames follow.
**How to avoid:** Use `FSharp.Control.Websockets.TPL`'s `receiveMessageAsUTF8` which accumulates frames until `EndOfMessage = true`. If implementing manually, loop on `ReceiveAsync` writing to a `MemoryStream` until `result.EndOfMessage`.
**Warning signs:** Intermittent `JsonException` on large payloads.

---

## Code Examples

Verified patterns from official sources:

### Solution Scaffold (dotnet CLI)
```bash
# Source: https://learn.microsoft.com/en-us/dotnet/fsharp/get-started/get-started-command-line
dotnet new sln -n Bots
dotnet new classlib -lang "F#" -o src/Slack.Common
dotnet sln add src/Slack.Common/Slack.Common.fsproj
dotnet new console -lang "F#" -o src/Bot.Hama
dotnet sln add src/Bot.Hama/Bot.Hama.fsproj
dotnet add src/Bot.Hama/Bot.Hama.fsproj reference src/Slack.Common/Slack.Common.fsproj
```

### Minimal .fsproj for Slack.Common Library
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <RootNamespace>Slack.Common</RootNamespace>
    <AssemblyName>Slack.Common</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Config.fs" />
    <Compile Include="Types.fs" />
    <Compile Include="Api.fs" />
    <Compile Include="SocketEngine.fs" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="FSharp.SystemTextJson" Version="1.4.36" />
    <PackageReference Include="FSharp.Control.Websockets.TPL" Version="0.3.0" />
  </ItemGroup>
</Project>
```

### task {} Receive Loop with KeepAlive (PING/PONG, .NET 9+)
```fsharp
// Source: https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/websockets
// .NET 9+ supports PING/PONG keep-alive — use it to detect dead connections
let ws = new ClientWebSocket()
ws.Options.KeepAliveInterval <- TimeSpan.FromSeconds(20)
ws.Options.KeepAliveTimeout <- TimeSpan.FromSeconds(10)  // enables PING/PONG (vs unsolicited PONG)
// IMPORTANT: must have an outstanding ReceiveAsync at all times for PONG processing
do! ws.ConnectAsync(uri, ct)
```

### Slack Socket Mode Full Envelope Shapes (for Type modeling)
```
// hello (no envelope_id, no ACK needed)
{ "type": "hello", "connection_info": { "app_id": "A..." }, "num_connections": 1, "debug_info": {...} }

// events_api (must ACK within 3 seconds)
{
  "type": "events_api",
  "envelope_id": "uuid-string",
  "accepts_response_payload": false,
  "retry_attempt": 0,      // > 0 means retry — ignore
  "retry_reason": "",
  "payload": {
    "token": "...",
    "team_id": "T...",
    "api_app_id": "A...",
    "event": {
      "type": "app_mention",
      "text": "<@U...> hello bot",
      "user": "U...",
      "ts": "1234567890.123456",
      "channel": "C...",
      "thread_ts": "1234567890.123456"   // present if in thread
    },
    "type": "event_callback",
    "event_id": "Ev...",
    "event_time": 1234567890
  }
}

// disconnect (no envelope_id, no ACK needed — just reconnect)
{ "type": "disconnect", "reason": "refresh_requested", "debug_info": { "host": "wss-..." } }

// ACK format (send back over WebSocket):
{ "envelope_id": "<same uuid>" }
```

### apps.connections.open Response
```json
{
  "ok": true,
  "url": "wss://wss.slack.com/link/?ticket=..."
}
```
The `url` field is the WebSocket URL. Append `&debug_reconnects=true` for local testing.

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| `async {}` + `Async.AwaitTask` for .NET interop | `task {}` CE natively | F# 6 / .NET 6 (2021) | Direct `Task<T>` authoring, no wrapping, better perf and debug |
| `Newtonsoft.Json` for F# DU serialization | `System.Text.Json` + `FSharp.SystemTextJson` | FSharp.STJ 1.0 (Sep 2022) | No Newtonsoft dependency; faster cold start |
| Unsolicited PONG keep-alive only | PING/PONG with `KeepAliveTimeout` | .NET 9 (Nov 2024) | True dead-connection detection within timeout window |
| WebSocket HTTP/1.1 only | HTTP/2 WebSocket multiplexing available | .NET 7 | Not relevant here — Slack uses standard wss:// |

**Deprecated/outdated:**
- `async {}` for new .NET-interop code: Requires `Async.AwaitTask` everywhere; wraps exceptions in `AggregateException`; no tail-call for this purpose anyway since WebSocket loops need `while`.
- `Newtonsoft.Json` (`DiscriminatedUnionConverter`): Still works but heavier; `FSharp.SystemTextJson` is now the standard F# + STJ bridge.

---

## Open Questions

1. **`retry_attempt` field presence**
   - What we know: The Go SDK's `socketmode.Event` struct includes `RetryAttempt int` and `RetryReason string`. Slack's official docs show these fields in the outer envelope. Python `slack_bolt` checks `context.get("retry_num")`.
   - What's unclear: Whether `retry_attempt` is always present (even as `0`) or only present on actual retries. If absent on first delivery, `Option<int>` is the correct F# type.
   - Recommendation: Model as `retry_attempt: int option` and treat `None` or `Some 0` as first delivery; treat `Some n` where `n > 0` as a retry to ignore.

2. **`FSharp.Control.Websockets.TPL` .NET 10 compatibility**
   - What we know: Latest release is 0.3.0 (stable). The library targets `netstandard2.0` which is compatible with .NET 10.
   - What's unclear: Whether `BufferBlock<T>` (from `System.Threading.Tasks.Dataflow`) is included in .NET 10 without extra packages. It is — `System.Threading.Tasks.Dataflow` is in-box since .NET 5.
   - Recommendation: Install the package; if build fails with missing reference, add `<PackageReference Include="System.Threading.Tasks.Dataflow" Version="*" />` as fallback.

3. **Top-level `type` field collision in `events_api` payload**
   - What we know: The outer envelope has `"type": "events_api"`. The inner `payload` also contains `"type": "event_callback"`. The inner `event` object also has `"type": "app_mention"`.
   - What's unclear: If using `FSharp.SystemTextJson` union encoding, the discriminator field name conflicts across levels need careful configuration.
   - Recommendation: Use the manual `JsonDocument` dispatch at the outer envelope level (avoids any union encoding config). Use plain record deserialization for `EventsApiPayload` and `AppMentionEvent` — no DU encoding needed for inner types.

---

## Sources

### Primary (HIGH confidence)
- [Slack Socket Mode docs](https://docs.slack.dev/apis/events-api/using-socket-mode/) — envelope shapes, hello/events_api/disconnect JSON, ACK format, reconnect procedure
- [apps.connections.open reference](https://docs.slack.dev/reference/methods/apps.connections.open) — auth token type, response shape
- [Microsoft: Task expressions (F#)](https://learn.microsoft.com/en-us/dotnet/fsharp/language-reference/task-expressions) — task CE syntax, let!, return!, while, no-tailcall limitation
- [Microsoft: WebSockets in .NET](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/websockets) — ClientWebSocket connect/receive patterns, PING/PONG keep-alive (.NET 9+)
- [Microsoft: F# CLI get started](https://learn.microsoft.com/en-us/dotnet/fsharp/get-started/get-started-command-line) — exact CLI commands for sln/classlib/console/reference

### Secondary (MEDIUM confidence)
- [FSharp.Control.WebSockets GitHub README](https://github.com/TheAngryByrd/FSharp.Control.WebSockets) — ThreadSafeWebSocket pattern, TPL variant API
- [FSharp.Control.Websockets.TPL source](https://github.com/TheAngryByrd/FSharp.Control.WebSockets/blob/master/src/FSharp.Control.Websockets.TPL/FSharp.Control.Websockets.TPL.fs) — sendMessageAsUTF8 / receiveMessageAsUTF8 signatures
- [FSharp.SystemTextJson GitHub](https://github.com/Tarmil/FSharp.SystemTextJson) — version 1.4.36, DU encoding options
- [NuGet: FSharp.Control.Websockets.TPL 0.3.0](https://www.nuget.org/packages/FSharp.Control.Websockets.TPL) — stable release confirmed

### Tertiary (LOW confidence)
- Go SDK `socketmode` package docs — `retry_attempt`/`retry_reason` field names inferred from Go struct; not directly from Slack's canonical JSON schema

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — all libraries are stable releases; .NET 10 is confirmed installed (`dotnet --version` = 10.0.102)
- Architecture: HIGH — F# CLI scaffold commands verified against official MS docs; file-order constraint is a firm F# language rule
- Slack protocol: HIGH — envelope shapes, ACK format, reconnect procedure from official Slack docs
- Pitfalls: HIGH — `task {}` no-tailcall and concurrent-send crash are from official .NET docs; ACK timing from Slack docs
- `retry_attempt` field: MEDIUM — field existence confirmed via Go SDK; exact JSON key name consistent across sources

**Research date:** 2026-02-20
**Valid until:** 2026-08-20 (Slack protocol is stable; FSharp.SystemTextJson and TPL library have slow release cadence)

---

## Existing Python Bot Reference

The three existing Python bots reveal the expected bot behavior patterns to replicate in F#:

| Pattern | Python (existing) | F# equivalent |
|---------|-------------------|---------------|
| Retry guard | `if context.get("retry_num"): return` | Check `retry_attempt > 0` on outer envelope, skip handler |
| App mention handler | `@app.event("app_mention")` | Match `AppMention` DU case in `events_api` inner event |
| Mention text stripping | `re.sub(r"<@[^>]+>\s*", "", text)` | Regex replace `<@[^>]+>\s*` with empty string |
| Thread reply | `say(..., thread_ts=key)` | `chat.postMessage` with `thread_ts` from event |
| Thread key | `e.get("thread_ts") or e.get("ts")` | `thread_ts |> Option.defaultValue ts` |
| Token sources | `SLACK_BOT_TOKEN`, `SLACK_APP_TOKEN` env vars | Same env var names |
| Bot entry point | `SocketModeHandler(app, SLACK_APP_TOKEN).start()` | `SocketEngine.runAsync` called from console app |
