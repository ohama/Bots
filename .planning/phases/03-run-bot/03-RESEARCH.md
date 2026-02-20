# Phase 3: Run Bot - Research

**Researched:** 2026-02-20
**Domain:** F# .NET 10 — subprocess execution, whitelist dispatch, output truncation, Dockerfile replication
**Confidence:** HIGH

---

## Summary

Phase 3 ports `hama_run.py` (Python `subprocess.check_output`) to `Bot.Third` (F# `System.Diagnostics.Process`). The bot receives `app_mention` events via the existing `SocketEngine` / `Slack.Common` infrastructure from Phase 1-2 — no new libraries or framework changes are needed.

The handler pattern is structurally identical to `Bot.Hama`'s echo handler: receive `EventsApiEnvelope`, call `Types.parseEvent`, extract `AppMentionEvent`, parse the text, and call `Api.postMessage` with a thread reply. The only new domain is subprocess execution: `System.Diagnostics.Process` with `RedirectStandardOutput = true`, `UseShellExecute = false`, and `WaitForExitAsync()` (fully non-blocking, available since .NET 5).

The Dockerfile for `Bot.Third` is a direct copy-and-rename of the `Bot.Hama` Dockerfile with `Bot.Third` substituted for `Bot.Hama` in project paths and the `ENTRYPOINT`. All four whitelisted commands (`pwd`, `ls`, `uptime`, `whoami`) exist in `mcr.microsoft.com/dotnet/runtime:10.0-alpine` — confirmed by running `which pwd; which ls; which uptime; which whoami` in the Alpine container.

**Primary recommendation:** Write a single `Program.fs` that mirrors `Bot.Hama`'s structure — partial application for `runHandler`, whitelist as `Map<string, string>`, `Process`+`WaitForExitAsync` for execution, slice truncation for 3000-char limit — then write a Dockerfile that is line-for-line identical to `Bot.Hama`'s Dockerfile with `Bot.Third` substituted.

---

## Standard Stack

### Core (all already present — no new additions for Phase 3)

| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| `Slack.Common` | Phase 1 output | Config, Types, Api, SocketEngine | Identical to Bot.Hama; ProjectReference already in Bot.Third.fsproj |
| `System.Diagnostics.Process` | .NET 10 built-in | Execute whitelisted shell commands | BCL; no extra package; direct port of Python `subprocess.check_output` |
| `System.Text.RegularExpressions` | .NET 10 built-in | Strip bot mention from text | Same pattern as Bot.Hama's `stripMention` |
| `System.Threading.Tasks` | .NET 10 built-in | `task {}` CE, `WaitForExitAsync()` | Required by codebase convention and .NET BCL |

### Docker Images

| Image | Tag | Purpose | Verified |
|-------|-----|---------|----------|
| `mcr.microsoft.com/dotnet/sdk` | `10.0` | Build stage | Working in Bot.Hama |
| `mcr.microsoft.com/dotnet/runtime` | `10.0-alpine` | Runtime stage | `pwd`/`ls`/`uptime`/`whoami` all present at `/bin/pwd`, `/bin/ls`, `/usr/bin/uptime`, `/usr/bin/whoami` |

### Alternatives Considered

| Instead of | Could Use | Why Not |
|------------|-----------|---------|
| `System.Diagnostics.Process` | `Diagnostics.Process` via `ChildProcess` NuGet | No NuGet needed; BCL Process covers the exact use case |
| `WaitForExitAsync()` | `WaitForExit()` (blocking) | `WaitForExit()` blocks a thread pool thread; `WaitForExitAsync()` is a first-class `Task`, correct inside `task {}` CE |
| `Map<string, string>` whitelist | `HashSet<string>` | Map also stores the executable name (useful if cmd name != exec name); Map.tryFind returns Option cleanly |
| Direct `ProcessStartInfo(cmd)` | `/bin/sh -c cmd` | Direct exec is safer (no shell injection risk); all four commands are found by PATH in Alpine |

### Installation

No new packages. `Bot.Third.fsproj` already has `<ProjectReference Include="..\Slack.Common\Slack.Common.fsproj" />`.

```bash
# No new dotnet add package commands needed
# Dockerfile: docker build -f src/Bot.Third/Dockerfile -t bot-third .
# (context is repo root)
```

---

## Architecture Patterns

### Recommended Project Structure After Phase 3

```
Bots.sln
src/
├── Slack.Common/          # (Phase 1, unchanged)
├── Bot.Hama/              # (Phase 2, unchanged)
└── Bot.Third/
    ├── Program.fs         # Run handler + entry point   (REPLACE stub)
    ├── Bot.Third.fsproj   # (unchanged — already has Slack.Common ref)
    └── Dockerfile         # Multi-stage Alpine build    (NEW)
```

### Pattern 1: Run Handler — Partial Application (mirrors Bot.Hama)

**What:** Handler function bound to `http` and `config` at startup via partial application. Exact structural match to `echoHandler` in `Bot.Hama/Program.fs`.
**When to use:** Task 03-01.

```fsharp
// Source: mirrors Bot.Hama/Program.fs; System.Diagnostics.Process from .NET BCL
module Bot.Third.Program

open System
open System.Diagnostics
open System.Net.Http
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

/// Strip <@UXXXXXXX> mention prefixes from text and trim whitespace.
/// Identical to Bot.Hama.Program.stripMention.
let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

/// Whitelist: maps command keyword to executable name.
/// Python equivalent: ALLOWED = { "pwd": ["pwd"], "ls": ["ls"], ... }
let private allowed: Map<string, string> = Map.ofList [
    "pwd",    "pwd"
    "ls",     "ls"
    "uptime", "uptime"
    "whoami", "whoami"
]

/// Execute a whitelisted command and return its stdout as a string.
/// Exceptions (e.g. executable not found) are surfaced as their message string.
let private executeCommand (cmd: string) : Task<string> =
    task {
        let psi = ProcessStartInfo(cmd)
        psi.RedirectStandardOutput <- true
        psi.UseShellExecute <- false
        use p = Process.Start(psi)
        let! output = p.StandardOutput.ReadToEndAsync()
        do! p.WaitForExitAsync()
        return output
    }

/// Handle an events_api envelope: whitelist check, execute, truncate, thread reply.
let private runHandler
    (http: HttpClient)
    (config: Config.SlackConfig)
    (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let cleaned = stripMention ev.text
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
            let replyText =
                if not (cleaned.StartsWith("run ")) then
                    "usage: @run-bot run <cmd>"
                else
                    let cmd = cleaned.[4..].Trim()
                    match Map.tryFind cmd allowed with
                    | None -> sprintf "not allowed: %s" cmd
                    | Some _ -> ""   // placeholder — see note below
            // For the execution path, we need Task-returning logic:
            // (see full pattern in Code Examples section)
            do! Api.postMessage http config.BotToken ev.channel replyText (Some threadKey)
        | Types.SlackEvent.OtherEvent -> ()
    }
```

**Note on the async execution branch:** Because the whitelist-miss path returns a plain string but the execution path returns a `Task<string>`, the full handler uses a nested `task {}` block for the execution branch. See the Code Examples section for the complete implementation.

### Pattern 2: Dockerfile for Bot.Third

**What:** Line-for-line copy of `Bot.Hama/Dockerfile` with `Bot.Hama` → `Bot.Third` substitution.
**When to use:** Task 03-02.

```dockerfile
# Source: src/Bot.Hama/Dockerfile — identical structure, Bot.Third substituted
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Third/Bot.Third.fsproj src/Bot.Third/
RUN dotnet restore src/Bot.Third/Bot.Third.fsproj
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Third/ src/Bot.Third/
RUN dotnet publish src/Bot.Third/Bot.Third.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Third.dll"]
```

### Anti-Patterns to Avoid

- **`UseShellExecute = true` (the default):** When `UseShellExecute` is true, `RedirectStandardOutput` cannot be set — the process runs in a shell and stdout is not captured. Always set `UseShellExecute = false` and `RedirectStandardOutput = true` together.
- **`WaitForExit()` (blocking) inside `task {}`:** `WaitForExit()` blocks a thread pool thread. Use `WaitForExitAsync()` (available since .NET 5, confirmed on .NET 10) for truly non-blocking behavior inside `task {}`.
- **`async {}` CE (F# native async):** The codebase decision is `task {}` throughout. `Process.WaitForExitAsync()` returns `Task`, which `task {}` handles with `do! WaitForExitAsync()`. Using `async {}` would require `Async.AwaitTask` wrappers.
- **Wildcard match on `OtherEvent`:** The existing codebase explicitly matches `Types.SlackEvent.OtherEvent` (not `_`). Follow the same pattern — match explicitly, not with a wildcard.
- **Reading stdout after `WaitForExit()`:** If you call `WaitForExit()` before `ReadToEnd()`, and the process's stdout buffer fills up (e.g. large `ls` output), the process blocks waiting for the buffer to drain while the caller waits for the process to exit — deadlock. Always `ReadToEndAsync()` first, then `WaitForExitAsync()`.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Shell command execution | Custom pipe/stream code | `System.Diagnostics.Process` with `RedirectStandardOutput` | BCL provides all needed primitives; established pattern |
| Thread-safe output capture | Manual byte buffer reads | `p.StandardOutput.ReadToEndAsync()` | Built-in async stream reader; handles all buffer sizes correctly |
| Whitelist lookup | Custom string matching | `Map.ofList [...] \|> Map.tryFind` | Idiomatic F#; returns `string option` that matches cleanly |
| Mention stripping | New regex logic | Copy `stripMention` from `Bot.Hama/Program.fs` | Identical problem — identical solution, no divergence |

**Key insight:** Every non-trivial piece of this phase has an existing solution: the Slack plumbing is from `Slack.Common`, mention stripping is from `Bot.Hama`, subprocess execution is from `System.Diagnostics.Process`, and the Dockerfile is from `Bot.Hama/Dockerfile`. The work is assembly, not invention.

---

## Common Pitfalls

### Pitfall 1: ReadToEnd/WaitForExit Deadlock

**What goes wrong:** `p.WaitForExit()` called before `p.StandardOutput.ReadToEnd()` causes a deadlock when stdout output is large enough to fill the pipe buffer (~4KB on Linux).
**Why it happens:** The child process blocks trying to write to stdout; the parent blocks waiting for exit. Neither can proceed.
**How to avoid:** Always `ReadToEndAsync()` first, then `WaitForExitAsync()`.
**Warning signs:** Bot appears to hang on `ls` output (if listing a large directory) but works fine for `pwd`.

### Pitfall 2: UseShellExecute Default

**What goes wrong:** `ProcessStartInfo.UseShellExecute` defaults to `true` in .NET on Windows (and `false` on Linux/macOS). But the code must work in Docker (Linux), so the default varies by platform.
**Why it happens:** Platform-specific defaults; `RedirectStandardOutput = true` with `UseShellExecute = true` throws `InvalidOperationException`.
**How to avoid:** Always explicitly set `UseShellExecute = false` regardless of platform.
**Warning signs:** `InvalidOperationException: StandardOutput has not been redirected` at runtime.

### Pitfall 3: Message Body Exceeds Slack Limit

**What goes wrong:** Slack's `chat.postMessage` rejects messages over 4000 characters (the `text` field limit). The requirement says truncate at 3000 chars — the code block wrapping (` ```\n...\n``` `) adds ~8 chars overhead.
**Why it happens:** Command output is unbounded; `ls` on a large directory or `uptime` with long hostname could theoretically be long.
**How to avoid:** Truncate to 3000 chars before wrapping in backticks: `output.[..2999]` (F# slice is inclusive on both ends — use `if output.Length > 3000 then output.[..2999] else output`).
**Warning signs:** Slack API returns `msg_too_long` error.

### Pitfall 4: F# Slice Index Is Inclusive

**What goes wrong:** F# range `s.[..2999]` gives characters at indices 0..2999 (inclusive), which is 3000 characters. Python `output[:3000]` is also 3000 characters. They match. But if you write `s.[..3000]` thinking you want 3000 chars, you get 3001.
**Why it happens:** F# slice end index is inclusive; Python slice end is exclusive.
**How to avoid:** Use `s.[..limit-1]` where `limit = 3000`, or write the condition `if s.Length > 3000 then s.[..2999] else s`.

### Pitfall 5: `task {}` CE Mixing Branches of Different Types

**What goes wrong:** The handler has branches that return plain strings (usage message, rejection) and a branch that needs a `Task<string>` (subprocess execution). Trying to use `if/else` with a `let!` in only one branch fails to compile.
**Why it happens:** `task {}` CE requires all branches to return the same type.
**How to avoid:** Factor the command-dispatch into a helper function `dispatchCommand : string -> Task<string>` that handles all branches uniformly — usage, rejection, and execution — each returning `Task<string>`. The outer handler calls `let! replyText = dispatchCommand cleaned` then calls `Api.postMessage`.

---

## Code Examples

Verified patterns from codebase exploration and local `dotnet fsi` testing:

### Complete Program.fs for Bot.Third

```fsharp
// Source: verified via dotnet fsi; mirrors Bot.Hama/Program.fs structure exactly
module Bot.Third.Program

open System
open System.Diagnostics
open System.Net.Http
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

let private allowed: Map<string, string> = Map.ofList [
    "pwd",    "pwd"
    "ls",     "ls"
    "uptime", "uptime"
    "whoami", "whoami"
]

let private truncate (limit: int) (s: string) : string =
    if s.Length > limit then s.[..limit-1] else s

let private executeCommand (cmd: string) : Task<string> =
    task {
        let psi = ProcessStartInfo(cmd)
        psi.RedirectStandardOutput <- true
        psi.UseShellExecute <- false
        use p = Process.Start(psi)
        let! output = p.StandardOutput.ReadToEndAsync()
        do! p.WaitForExitAsync()
        return output
    }

let private dispatchCommand (cleaned: string) : Task<string> =
    task {
        if not (cleaned.StartsWith("run ")) then
            return "usage: @run-bot run <cmd>"
        else
            let cmd = cleaned.[4..].Trim()
            match Map.tryFind cmd allowed with
            | None ->
                return sprintf "not allowed: %s" cmd
            | Some execCmd ->
                try
                    let! output = executeCommand execCmd
                    let truncated = truncate 3000 output
                    return sprintf "```\n%s\n```" truncated
                with ex ->
                    return ex.Message
    }

let private runHandler
    (http: HttpClient)
    (config: Config.SlackConfig)
    (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let cleaned = stripMention ev.text
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
            let! replyText = dispatchCommand cleaned
            do! Api.postMessage http config.BotToken ev.channel replyText (Some threadKey)
        | Types.SlackEvent.OtherEvent -> ()
    }

[<EntryPoint>]
let main _ =
    let config = Config.load()
    use http = new HttpClient()
    use cts = new CancellationTokenSource()
    Console.CancelKeyPress.Add(fun args -> args.Cancel <- true; cts.Cancel())
    printfn "[Bot.Third] Starting run bot..."
    SocketEngine.runAsync http config (runHandler http config) cts.Token |> _.Wait()
    0
```

### Process Execution — Core Pattern

```fsharp
// Source: verified via dotnet fsi on .NET 10.0.102 (F# 10.0)
// ReadToEndAsync() first, WaitForExitAsync() second — avoids deadlock
let executeCommand (cmd: string) : Task<string> =
    task {
        let psi = ProcessStartInfo(cmd)
        psi.RedirectStandardOutput <- true
        psi.UseShellExecute <- false
        use p = Process.Start(psi)
        let! output = p.StandardOutput.ReadToEndAsync()
        do! p.WaitForExitAsync()   // .NET 5+; fully async; correct inside task {}
        return output
    }
```

### Whitelist Map Lookup

```fsharp
// Source: verified via dotnet fsi
let allowed: Map<string, string> = Map.ofList [
    "pwd",    "pwd"
    "ls",     "ls"
    "uptime", "uptime"
    "whoami", "whoami"
]

// Map.tryFind returns string option — clean pattern match
match Map.tryFind cmd allowed with
| None      -> return sprintf "not allowed: %s" cmd
| Some exec -> ...
```

### Output Truncation

```fsharp
// Source: verified via dotnet fsi; matches Python output[:3000]
let truncate (limit: int) (s: string) : string =
    if s.Length > limit then s.[..limit-1] else s
// s.[..2999] gives indices 0..2999 inclusive = 3000 chars (matches Python [:3000])
```

### Dockerfile for Bot.Third

```dockerfile
# Source: src/Bot.Hama/Dockerfile — Bot.Hama → Bot.Third substitution only
# Build context: repo root (/Users/ohama/bots) — same reason as Bot.Hama
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Third/Bot.Third.fsproj src/Bot.Third/
RUN dotnet restore src/Bot.Third/Bot.Third.fsproj
COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Third/ src/Bot.Third/
RUN dotnet publish src/Bot.Third/Bot.Third.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Third.dll"]
```

### Smoke Test Commands

```bash
# 1. Build locally (requires SLACK_BOT_TOKEN, SLACK_APP_TOKEN)
dotnet run --project src/Bot.Third

# 2. Verify publish produces runnable output
dotnet publish src/Bot.Third/Bot.Third.fsproj -c Release -o ./publish/Bot.Third
ls ./publish/Bot.Third/Bot.Third.dll   # must exist

# 3. Docker build (context = repo root)
docker build -f src/Bot.Third/Dockerfile -t bot-third .

# 4. Docker smoke test (should fail with env var error)
docker run --rm bot-third 2>&1 | grep -E "Starting|Required" | head -3

# 5. Docker run with real tokens
docker run --rm \
  -e SLACK_BOT_TOKEN="${SLACK_BOT_TOKEN}" \
  -e SLACK_APP_TOKEN="${SLACK_APP_TOKEN}" \
  bot-third
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| `Process.WaitForExit()` (blocking) | `Process.WaitForExitAsync()` | .NET 5 (2020) | Truly non-blocking inside async code; required for correct `task {}` usage |
| `proc.StandardOutput.ReadToEnd()` synchronous | `ReadToEndAsync()` | .NET 2.0+ (async streams) | Non-blocking; avoids thread pool starvation |
| `UseShellExecute = true` (historical default) | `UseShellExecute = false` always set explicitly | Always required for output redirect | Prevents `InvalidOperationException` on output redirect |

**Not deprecated but confirmed:**
- `Map.ofList` for small whitelists: idiomatic F#, O(log n) lookup (fine for 4 entries).
- `Regex.Replace` static method: fine for low-frequency mention stripping.

---

## Open Questions

1. **`dispatchCommand` as a separate helper vs inline in `runHandler`**
   - What we know: The `task {}` CE cannot have `let!` in only one branch of an `if/else`. The `dispatchCommand` helper approach resolves this cleanly.
   - What's unclear: Whether the planner prefers a named helper or an inline `task {}` inside the match arm.
   - Recommendation: Named `dispatchCommand` is cleaner, more testable, and follows the single-responsibility principle. The planner should specify `dispatchCommand` as a private helper in `Program.fs`.

2. **`exe` vs `dll` naming for ENTRYPOINT in Alpine**
   - What we know: `dotnet publish` (framework-dependent) produces `Bot.Third.dll` plus a small `Bot.Third` launcher executable. The `ENTRYPOINT ["dotnet", "Bot.Third.dll"]` pattern is verified working for `Bot.Hama`.
   - What's unclear: Nothing — this is identical to the `Bot.Hama` pattern.
   - Recommendation: Use `ENTRYPOINT ["dotnet", "Bot.Third.dll"]` — identical to Bot.Hama.

3. **Message format for rejection: plain text vs emoji**
   - What we know: The Python bot uses `f"❌ not allowed: {cmd}"` (with emoji). The success criterion says "returns a rejection message, not command execution." No emoji requirement is stated in the F# requirements.
   - What's unclear: Whether to include the emoji in the F# port.
   - Recommendation: Use plain text `"not allowed: {cmd}"` (no emoji) to match the codebase style (the echo bot uses plain text replies). The success criterion cares about rejection behavior, not format.

---

## Sources

### Primary (HIGH confidence)

- `/Users/ohama/bots/src/Bot.Hama/Program.fs` — read directly; exact handler pattern replicated
- `/Users/ohama/bots/src/Bot.Hama/Dockerfile` — read directly; Dockerfile pattern for Bot.Third
- `/Users/ohama/bots/src/Slack.Common/*.fs` — read directly; `Config`, `Types`, `Api`, `SocketEngine` API signatures confirmed
- `/Users/ohama/bots/src/Bot.Third/Bot.Third.fsproj` — read directly; confirms `ProjectReference` to `Slack.Common` already present, `<OutputType>Exe</OutputType>` set
- `/Users/ohama/bots/hama/hama_run.py` — read directly; Python original behavior confirmed
- `dotnet fsi /tmp/test_full_handler.fsx` — executed; full handler logic (stripMention, whitelist, execute, truncate) verified locally on .NET 10.0.102 / F# 10.0
- `docker run --rm mcr.microsoft.com/dotnet/runtime:10.0-alpine sh -c "which pwd; which ls; which uptime; which whoami"` — executed; all four commands confirmed present in Alpine image at `/bin/pwd`, `/bin/ls`, `/usr/bin/uptime`, `/usr/bin/whoami`
- `dotnet fsi /tmp/test_waitasync.fsx` — executed; `Process.WaitForExitAsync()` confirmed working on .NET 10

### Secondary (MEDIUM confidence)

- Phase 2 research (`02-RESEARCH.md`) — Dockerfile pattern, `runtime:10.0-alpine` image confirmed, partial application handler pattern documented

### Tertiary (LOW confidence)

- None

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — no new dependencies; BCL Process and existing Slack.Common
- Architecture: HIGH — direct structural parallel to Bot.Hama; verified via dotnet fsi
- Subprocess execution: HIGH — `Process` + `ReadToEndAsync` + `WaitForExitAsync` verified locally and pattern is .NET standard
- Dockerfile: HIGH — line-for-line copy with name substitution; underlying pattern verified in Phase 2
- Alpine command availability: HIGH — verified via `docker run` against actual image
- Pitfalls: HIGH — deadlock pitfall is well-known; F# slice semantics confirmed via testing

**Research date:** 2026-02-20
**Valid until:** 2026-08-20 (BCL Process API is stable; Alpine image tags are stable; Slack event format is stable)

---

## Existing State of Bot.Third (What Phase 3 Replaces)

| File | Current State | Phase 3 Action |
|------|---------------|----------------|
| `src/Bot.Third/Program.fs` | Stub: `printfn "Hello from F#"` | Replace entirely with run handler |
| `src/Bot.Third/Bot.Third.fsproj` | Has `<ProjectReference>` to Slack.Common; `<OutputType>Exe</OutputType>` | No changes needed |
| `src/Bot.Third/Dockerfile` | Does not exist | Create (copy Bot.Hama Dockerfile with name substitution) |
