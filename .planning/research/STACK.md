# Technology Stack: F# Slack Bot Development

**Project:** Porting Python Slack bots to F#
**Researched:** 2026-02-20
**Confidence:** HIGH (all versions verified against NuGet/official sources as of research date)

---

## Recommended Stack

### Runtime

| Technology | Version | Purpose | Why |
|------------|---------|---------|-----|
| .NET | 10.0 (LTS) | Runtime platform | Released November 2025. LTS means 3-year support to Nov 2028. Even-numbered releases get LTS; .NET 9 is STS (expires Nov 2026). Use 10 — it's stable, production-ready, and F# 10 ships with it. |
| F# | 10 (ships with .NET 10) | Language | Included in .NET 10 SDK. No separate install. F# 10 adds improved tail-call support relevant to recursive async event loops. |

**Confidence: HIGH.** .NET 10 released Nov 11, 2025 as LTS. Verified via Microsoft official release notes and InfoQ coverage.

### Project Structure

Each bot is a standalone `dotnet new console -lang F#` project. No solution file needed for 3 separate executables.

```
bots/
  claude-bot/
    claude-bot.fsproj    # <TargetFramework>net10.0</TargetFramework>
    Program.fs
    SlackSocket.fs
    SlackApi.fs
    Types.fs
  standup-bot/
    standup-bot.fsproj
    ...
  review-bot/
    review-bot.fsproj
    ...
```

F# project files compile sources in the order listed. **File order in `.fsproj` is mandatory** — dependencies must be declared before use.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <InvariantGlobalization>true</InvariantGlobalization>  <!-- Required for Alpine Docker -->
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="Types.fs" />
    <Compile Include="SlackApi.fs" />
    <Compile Include="SlackSocket.fs" />
    <Compile Include="Program.fs" />
  </ItemGroup>
</Project>
```

### WebSocket (Slack Socket Mode)

| Technology | Version | Purpose | Why |
|------------|---------|---------|-----|
| `System.Net.WebSockets.ClientWebSocket` | Built into .NET 10 | WebSocket client | Zero-dependency. Slack Socket Mode requires a plain WebSocket client — no server needed. Built-in is sufficient for a single persistent connection per bot. |
| `FSharp.Control.Websockets` | 0.3.0 | F#-idiomatic WebSocket wrapper | Wraps `ClientWebSocket` with async-friendly send/receive and a thread-safe variant for concurrent read/write. Last updated March 2024. Actively maintained. |

**Recommendation:** Use `FSharp.Control.Websockets 0.3.0` over raw `ClientWebSocket`. Slack Socket Mode requires concurrent reading (incoming events) and writing (acknowledgment), and the thread-safe variant handles this correctly without manual locking.

**Do NOT use** `Websocket.Client` (Marfusios) for this. It's a higher-level reconnecting client designed for C# event-driven patterns. Slack Socket Mode requires custom reconnect logic (the WebSocket URL expires and must be refreshed by calling `apps.connections.open` again) — the auto-reconnect in `Websocket.Client` would reconnect to the same stale URL.

**Confidence: HIGH** for the approach. MEDIUM for `FSharp.Control.Websockets` specifically — it has 0.3.0 from 2024 and low download counts (~50K total). The alternative of using `ClientWebSocket` directly with a small helper module is also viable and avoids the dependency entirely.

**Slack Socket Mode connection flow (no SDK required):**

1. Call `POST https://slack.com/api/apps.connections.open` with `Authorization: Bearer xapp-...` (app-level token)
2. Extract `url` from JSON response — this is a single-use, time-limited WebSocket URL
3. Connect via WebSocket; receive `{"type": "hello", "connection_info": {...}}`
4. Loop: receive events, send `{"envelope_id": "<id>"}` acknowledgment for each
5. On disconnect or `{"type": "disconnect"}` message: go to step 1 and get a new URL

### HTTP Client (Slack REST API)

| Technology | Version | Purpose | Why |
|------------|---------|---------|-----|
| `System.Net.Http.HttpClient` | Built into .NET 10 | Slack REST API calls | Standard .NET HTTP client. For the narrow use case of Slack API calls (post messages, call `apps.connections.open`), raw `HttpClient` is sufficient and adds no dependencies. |
| `FsHttp` | 15.0.3 | Optional: F#-idiomatic HTTP DSL | If the verbosity of raw `HttpClient` becomes painful, `FsHttp` provides a clean computation expression DSL. Current version 15.0.3, updated Oct 2025. Well-maintained under `fsprojects`. |

**Recommendation:** Start with raw `HttpClient` wrapped in a module. If the Slack API call surface expands beyond 3-4 endpoints, add `FsHttp`. For the porting project, `HttpClient` is sufficient — the Python bots use a narrow API surface (chat.postMessage, reactions.add, apps.connections.open).

**Key HttpClient pattern for F#:**

```fsharp
// Shared HttpClient — DO NOT create per-request (socket exhaustion)
let httpClient = new HttpClient()

let postToSlack (token: string) (channel: string) (text: string) =
    task {
        let content = JsonContent.Create({| channel = channel; text = text |})
        httpClient.DefaultRequestHeaders.Authorization <-
            AuthenticationHeaderValue("Bearer", token)
        let! response = httpClient.PostAsync("https://slack.com/api/chat.postMessage", content)
        let! body = response.Content.ReadAsStringAsync()
        return body
    }
```

**Confidence: HIGH.** `HttpClient` is standard .NET. `FsHttp 15.0.3` verified on NuGet.

### JSON Serialization

| Technology | Version | Purpose | Why |
|------------|---------|---------|-----|
| `System.Text.Json` | Built into .NET 10 | Base serializer | Fast, zero-allocation, built-in. Handles simple records and anonymous types well. |
| `FSharp.SystemTextJson` | 1.4.36 | F# type support | Adds converters for discriminated unions, option types, and F# records. Required because `System.Text.Json` does not support F# DUs natively. Version 1.4.36 released June 13, 2025 — actively maintained. |

**Recommendation:** Use `FSharp.SystemTextJson 1.4.36` from the start. Slack API payloads map naturally to F# discriminated unions (different event types), and trying to model them with plain classes to avoid this library creates awkward code.

**Do NOT use:**
- `Newtonsoft.Json` — performant but adds 2x memory overhead vs `System.Text.Json`. No reason to add it.
- `Thoth.Json` — designed for cross-platform (F#/JS/Python) use cases. Adds complexity and overhead not needed for a server-side bot.

**Setup:**

```fsharp
open System.Text.Json
open System.Text.Json.Serialization

let jsonOptions =
    JsonFSharpOptions.Default()
        .WithUnionInternalTag()
        .WithUnionTagName("type")
        .ToJsonSerializerOptions()

// Serialize/deserialize using these options
let deserialize<'T> (json: string) =
    JsonSerializer.Deserialize<'T>(json, jsonOptions)
```

**Confidence: HIGH.** FSharp.SystemTextJson 1.4.36 verified on NuGet, actively maintained. DU serialization limitation in base `System.Text.Json` confirmed via GitHub issue #55744.

### Process Management (Claude CLI subprocess)

| Technology | Version | Purpose | Why |
|------------|---------|---------|-----|
| `System.Diagnostics.Process` | Built into .NET 10 | Spawn Claude CLI subprocess | Native .NET API. Sufficient for: launch process, redirect stdout/stderr, async read, wait for exit, capture exit code. |
| `CliWrap` | 3.10.0 | Optional: clean process API | If `Process` handling grows complex (piped output, cancellation, error handling). CliWrap 3.10.0 released Nov 2025. Works directly from F# via `.NET` interop. |

**Recommendation:** Use `System.Diagnostics.Process` with `RedirectStandardOutput = true` and `UseShellExecute = false`. The Claude CLI interaction pattern (spawn, stream output, await completion) is straightforward with the built-in API. Add `CliWrap` only if the process management logic becomes a maintenance burden.

**Pattern for streaming Claude CLI output:**

```fsharp
open System.Diagnostics

let runClaude (prompt: string) =
    task {
        let psi = ProcessStartInfo("claude")
        psi.Arguments <- $"--print \"{prompt}\""
        psi.UseShellExecute <- false
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true

        use proc = new Process()
        proc.StartInfo <- psi
        proc.Start() |> ignore

        let! output = proc.StandardOutput.ReadToEndAsync()
        do! proc.WaitForExitAsync()
        return output
    }
```

**Confidence: HIGH.** `System.Diagnostics.Process` is stable .NET API. `CliWrap 3.10.0` verified on NuGet.

### Docker

| Technology | Version | Purpose | Why |
|------------|---------|---------|-----|
| `mcr.microsoft.com/dotnet/sdk:10.0` | 10.0 | Build stage | Official Microsoft SDK image for building F# projects |
| `mcr.microsoft.com/dotnet/runtime:10.0-alpine` | 10.0-alpine | Runtime stage | Alpine variant is smallest runtime image (~82MB). Suitable for console apps. |

**Multi-stage Dockerfile pattern:**

```dockerfile
# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY claude-bot.fsproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app/publish

# Runtime stage
FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "claude-bot.dll"]
```

**InvariantGlobalization requirement:** Alpine images require `<InvariantGlobalization>true</InvariantGlobalization>` in the `.fsproj`. This is fine for Slack bots — no locale-dependent behavior needed.

**Do NOT use** `mcr.microsoft.com/dotnet/aspnet:10.0` — that image is for ASP.NET Core apps and includes ~20MB of web framework overhead. Console apps use `runtime`, not `aspnet`.

**Confidence: HIGH.** Alpine 10.0 tags verified via dotnet/dotnet-docker GitHub discussion #6801.

---

## Alternatives Considered

| Category | Recommended | Alternative | Why Not |
|----------|-------------|-------------|---------|
| .NET version | .NET 10 (LTS) | .NET 9 (STS) | .NET 9 expires Nov 2026 — too soon for a production bot. .NET 10 has 3-year support. |
| WebSocket | FSharp.Control.Websockets | Websocket.Client (Marfusios) | Marfusios auto-reconnects to same URL; Slack WebSocket URLs expire and require re-calling `apps.connections.open`. Wrong tool for Slack's reconnect model. |
| JSON | FSharp.SystemTextJson + System.Text.Json | Thoth.Json | Thoth is cross-platform (F#/JS/Python). Overkill for server-side. Slower. FSharp.SystemTextJson solves the DU problem at the serializer level cleanly. |
| JSON | FSharp.SystemTextJson + System.Text.Json | Newtonsoft.Json | 2x memory usage, no DU support, outdated. Microsoft actively recommends migrating away from it. |
| HTTP | HttpClient (built-in) | RestSharp / Refit | Additional dependencies for a narrow use case. Slack bots call 3-5 API endpoints. Raw HttpClient is sufficient. |
| Process | System.Diagnostics.Process | CliWrap | CliWrap adds a dependency for marginal API improvement. Use built-in first; add CliWrap if subprocess logic expands. |
| Docker runtime | runtime:10.0-alpine | runtime:10.0 (Debian) | Alpine is ~200MB smaller. No globalization required for Slack bots. |

---

## Complete Dependency List

### Required (add to each `.fsproj`)

```xml
<PackageReference Include="FSharp.SystemTextJson" Version="1.4.36" />
<PackageReference Include="FSharp.Control.Websockets" Version="0.3.0" />
```

### Optional (add if needed)

```xml
<!-- If HttpClient verbosity becomes painful -->
<PackageReference Include="FsHttp" Version="15.0.3" />

<!-- If subprocess logic grows complex -->
<PackageReference Include="CliWrap" Version="3.10.0" />
```

### Install commands

```bash
# Navigate to bot project directory first
dotnet add package FSharp.SystemTextJson --version 1.4.36
dotnet add package FSharp.Control.Websockets --version 0.3.0

# Optional
dotnet add package FsHttp --version 15.0.3
dotnet add package CliWrap --version 3.10.0
```

---

## Confidence Summary

| Area | Confidence | Notes |
|------|------------|-------|
| .NET 10 as target | HIGH | LTS, stable, verified |
| F# project structure | HIGH | Standard dotnet CLI patterns |
| FSharp.Control.Websockets 0.3.0 | MEDIUM | Low download count; thin wrapper over built-in. If maintenance concern, use ClientWebSocket directly. |
| FSharp.SystemTextJson 1.4.36 | HIGH | Actively maintained, updated June 2025 |
| HttpClient for Slack REST | HIGH | Standard .NET pattern |
| System.Diagnostics.Process for Claude CLI | HIGH | Built-in, well-understood API |
| Docker runtime:10.0-alpine | HIGH | Verified tags, standard multi-stage pattern |

---

## Sources

- [.NET 10 Release Announcement — .NET Blog](https://devblogs.microsoft.com/dotnet/announcing-dotnet-10/)
- [.NET Support Policy — Microsoft](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)
- [Get started with F# command-line tools — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/fsharp/get-started/get-started-command-line)
- [NuGet: FSharp.Control.Websockets 0.3.0](https://www.nuget.org/packages/FSharp.Control.Websockets/)
- [NuGet: FSharp.SystemTextJson 1.4.36](https://www.nuget.org/packages/FSharp.SystemTextJson/)
- [NuGet: FsHttp 15.0.3](https://www.nuget.org/packages/FsHttp)
- [NuGet: CliWrap 3.10.0](https://www.nuget.org/packages/CliWrap)
- [.NET Container Images — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/core/docker/container-images)
- [dotnet-docker .NET 10.0 Alpine tags — GitHub discussion](https://github.com/dotnet/dotnet-docker/discussions/6801)
- [Slack Socket Mode implementation guide — Slack API docs](https://api.slack.com/apis/connections/socket-implement)
- [System.Text.Json F# DU issue #55744 — dotnet/runtime](https://github.com/dotnet/runtime/issues/55744)
- [FSharp.Control.WebSockets source — GitHub](https://github.com/TheAngryByrd/FSharp.Control.WebSockets)
- [HttpClient guidelines — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/fundamentals/networking/http/httpclient-guidelines)
