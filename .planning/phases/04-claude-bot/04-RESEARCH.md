# Phase 4: Claude Bot - Research

**Researched:** 2026-02-20
**Domain:** F# .NET 10 — Claude CLI subprocess, per-thread session state, ConcurrentDictionary guard, UUID5, process timeout
**Confidence:** HIGH

---

## Summary

Phase 4 ports `claude_persist.py` to `Bot.Claude` (F# .NET 10). The Slack infrastructure (SocketEngine, Api, Types, Config) is unchanged — this phase adds a Claude CLI subprocess layer and per-thread state management on top of the existing pattern.

The critical blocker from STATE.md is resolved: `claude -p "<prompt>" --session-id <uuid>` is the exact correct invocation. The `-p` flag (alias: `--print`) puts the CLI in non-interactive mode. `--session-id` accepts a standard UUID string and provides conversation continuity. Default `--output-format text` is correct — the response arrives on stdout, status/errors on stderr. There is one non-obvious discovery: **the `CLAUDECODE=1` environment variable is set by the running Claude Code session and blocks nested `claude` subprocess invocations** with an error "cannot be launched inside another Claude Code session." The child process's `ProcessStartInfo.Environment` must have `CLAUDECODE` removed before spawning.

The three other new domain areas are all verified: UUID5 generation in F# using `System.Security.Cryptography.SHA1` matches Python's `uuid.uuid5(uuid.NAMESPACE_URL, ...)` exactly. `ConcurrentDictionary<string, bool>.TryAdd()` is atomic and replaces Python's `threading.Lock()` + dict guard with a lock-free equivalent. `CancellationTokenSource` timeout works cleanly with `Process.WaitForExitAsync(cts.Token)` and `Process.Kill(entireProcessTree: true)` on .NET 10. The Dockerfile needs `~/.claude.json` and `~/.claude/` mounted (OAuth auth) — `ANTHROPIC_API_KEY` is not used; auth is via claude.ai OAuth.

**Primary recommendation:** Implement in three files: `ClaudeConfig.fs` (bot-specific env vars), `SessionState.fs` (ConcurrentDictionary state + UUID5), `Program.fs` (handler wiring). Keep `Slack.Common.Config.SlackConfig` unchanged.

---

## Standard Stack

### Core (no new NuGet packages — all BCL)

| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| `System.Diagnostics.Process` | .NET 10 built-in | Invoke `claude` CLI subprocess | Same as Bot.Third; BCL; no NuGet |
| `System.Collections.Concurrent.ConcurrentDictionary` | .NET 10 built-in | Per-thread session guard + working dirs | Lock-free atomic TryAdd for guard; replaces Python threading.Lock + dict |
| `System.Security.Cryptography.SHA1` | .NET 10 built-in | UUID5 deterministic session ID generation | Matches Python `uuid.uuid5(uuid.NAMESPACE_URL, ...)` exactly (verified) |
| `System.Text.RegularExpressions` | .NET 10 built-in | Strip `<@UXXXXXXX>` mention from text | Identical to Bot.Hama/Bot.Third `stripMention` |
| `System.Threading.CancellationTokenSource` | .NET 10 built-in | 120-second process timeout | Integrates with `WaitForExitAsync(ct)` directly |
| `Slack.Common` | Phase 1 output | Config, Types, Api, SocketEngine | ProjectReference already in Bot.Claude.fsproj |

### Alternatives Considered

| Instead of | Could Use | Why Not |
|------------|-----------|---------|
| `ConcurrentDictionary.TryAdd()` for session guard | `SemaphoreSlim(1,1)` per thread | TryAdd is simpler and lock-free; SemaphoreSlim requires lifecycle management per thread key |
| `CancellationTokenSource(TimeSpan)` timeout | Manual `Task.Delay` + `Task.WhenAny` | CTS timeout is cleaner; directly integrates with `WaitForExitAsync` |
| SHA1-based UUID5 (custom) | `Guid.NewGuid()` (random) | UUID5 provides deterministic session IDs — same thread_ts always maps to same session, enabling Claude to remember prior turns |
| Separate `ClaudeConfig` type in Bot.Claude | Extend `Slack.Common.Config.SlackConfig` | Claude-specific env vars don't belong in the shared library; separation of concerns |

### Installation

No new `dotnet add package` commands needed.

```bash
# Bot.Claude.fsproj already has the ProjectReference to Slack.Common
# Build as usual:
dotnet build Bots.sln
```

---

## Architecture Patterns

### Recommended Project Structure After Phase 4

```
src/Bot.Claude/
├── Bot.Claude.fsproj   # Add ClaudeConfig.fs + SessionState.fs to Compile order
├── ClaudeConfig.fs     # Claude-specific env vars (CLAUDE_BIN, HAMA_*, etc.)
├── SessionState.fs     # UUID5 function + ClaudeState record + helpers
├── Program.fs          # claudeHandler, /cd, /pwd, main entry point
└── Dockerfile          # Line-for-line copy of Bot.Third/Dockerfile with Bot.Claude substituted
```

**Compile order in `.fsproj`:**
```xml
<Compile Include="ClaudeConfig.fs" />
<Compile Include="SessionState.fs" />
<Compile Include="Program.fs" />
```

### Pattern 1: Claude CLI Subprocess with Concurrent I/O and Timeout

**What:** Invoke `claude -p <prompt> --session-id <uuid>` as a child process, read stdout+stderr concurrently (deadlock prevention), terminate on 120s timeout via CancellationTokenSource.
**When to use:** Task 04-01 (the core subprocess task).

```fsharp
// Source: Verified via dotnet fsi tests 2026-02-20
let invokeClaudeCli
    (claudeBin: string)
    (prompt: string)
    (sessionId: string)
    (cwd: string)
    (timeoutSec: int) : Task<Result<string, string>> =
    task {
        use cts = new CancellationTokenSource(TimeSpan.FromSeconds(float timeoutSec))
        let psi = ProcessStartInfo(claudeBin)
        psi.ArgumentList.Add("-p")
        psi.ArgumentList.Add(prompt)
        psi.ArgumentList.Add("--session-id")
        psi.ArgumentList.Add(sessionId)
        psi.WorkingDirectory <- cwd
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        // CRITICAL: Remove CLAUDECODE to allow nested claude invocation
        // Without this, claude refuses to start: "cannot be launched inside another Claude Code session"
        psi.Environment.Remove("CLAUDECODE") |> ignore

        use p = Process.Start(psi)

        // Start BOTH reads BEFORE WaitForExitAsync — matches Bot.Third pattern.
        // Reversed order (WaitForExit first) causes deadlock when stdout/stderr buffer fills.
        let stdoutTask = p.StandardOutput.ReadToEndAsync(cts.Token)
        let stderrTask = p.StandardError.ReadToEndAsync(cts.Token)

        try
            do! p.WaitForExitAsync(cts.Token)
            let! stdout = stdoutTask
            let! stderr = stderrTask
            return Ok (stdout + stderr)
        with
        | :? OperationCanceledException ->
            // Timeout: kill the process tree
            try p.Kill(entireProcessTree = true) with _ -> ()
            return Error (sprintf "timeout after %ds" timeoutSec)
        | ex ->
            return Error ex.Message
    }
```

### Pattern 2: UUID5 Deterministic Session ID

**What:** Generate a deterministic UUID5 from thread key using SHA1 + NAMESPACE_URL, matching Python `uuid.uuid5(uuid.NAMESPACE_URL, f"hama:{key}")` exactly.
**When to use:** Task 04-02 (SessionState.fs).

```fsharp
// Source: Verified via dotnet fsi — output matches Python uuid.uuid5 exactly for same input
open System
open System.Security.Cryptography
open System.Text

let private namespaceUrl = Guid("6ba7b811-9dad-11d1-80b4-00c04fd430c8")

let uuid5 (ns: Guid) (name: string) : Guid =
    let nsBytes = ns.ToByteArray()  // .NET uses little-endian
    // Convert to network byte order (big-endian) for SHA1 hashing per RFC 4122
    let nsNet = Array.copy nsBytes
    nsNet.[0] <- nsBytes.[3]; nsNet.[1] <- nsBytes.[2]
    nsNet.[2] <- nsBytes.[1]; nsNet.[3] <- nsBytes.[0]
    nsNet.[4] <- nsBytes.[5]; nsNet.[5] <- nsBytes.[4]
    nsNet.[6] <- nsBytes.[7]; nsNet.[7] <- nsBytes.[6]
    let nameBytes = Encoding.UTF8.GetBytes(name)
    let hash = SHA1.HashData(Array.append nsNet nameBytes)
    // Set version to 5 (high nibble of byte 6)
    hash.[6] <- (hash.[6] &&& 0x0Fuy) ||| 0x50uy
    // Set variant to RFC 4122 (high 2 bits of byte 8)
    hash.[8] <- (hash.[8] &&& 0x3Fuy) ||| 0x80uy
    // Take first 16 bytes; convert back from network to .NET byte order
    let result = Array.init 16 (fun i -> hash.[i])
    let swap (arr: byte[]) i j =
        let tmp = arr.[i] in arr.[i] <- arr.[j]; arr.[j] <- tmp
    swap result 0 3; swap result 1 2; swap result 4 5; swap result 6 7
    Guid(result)

/// Generate session ID for a thread key — deterministic, matches Python uuid.uuid5
let sessionId (threadKey: string) : string =
    uuid5 namespaceUrl (sprintf "hama:%s" threadKey) |> string
```

### Pattern 3: ConcurrentDictionary Session Guard

**What:** Atomic check-and-set using `TryAdd` prevents duplicate Claude CLI invocations per thread. `TryAdd` returns `false` if key already exists — no explicit lock needed.
**When to use:** Task 04-02 (SessionState.fs) + Task 04-03 (handler).

```fsharp
// Source: Verified via dotnet fsi — TryAdd is atomic (lock-free)
open System.Collections.Concurrent

type ClaudeState = {
    /// Per-thread working directory. Key = thread_ts (or ts if no thread).
    ThreadDirs: ConcurrentDictionary<string, string>
    /// Session guard: key present = processing in progress for that thread.
    /// TryAdd returns false if thread already running — no lock needed.
    SessionGuard: ConcurrentDictionary<string, bool>
    /// Default base directory (from HAMA_BASE_DIR env var, fallback ~/bots then ~/)
    BaseDir: string
}

/// Try to acquire exclusive processing rights for a thread.
/// Returns true if acquired (caller should process), false if already running.
let tryAcquireSession (state: ClaudeState) (threadKey: string) : bool =
    state.SessionGuard.TryAdd(threadKey, true)

/// Release processing rights after Claude CLI completes (or errors/times out).
let releaseSession (state: ClaudeState) (threadKey: string) : unit =
    state.SessionGuard.TryRemove(threadKey) |> ignore
```

### Pattern 4: Claude Handler with /cd and /pwd Commands

**What:** The full handler following the Bot.Third/Bot.Hama partial application pattern. Uses session guard, subprocess invoke, truncation, and command dispatch.
**When to use:** Task 04-03 (Program.fs).

```fsharp
// Source: Derived from Bot.Third.Program pattern + python claude_persist.py port
let private claudeHandler
    (http: HttpClient)
    (slackConfig: Config.SlackConfig)
    (claudeConfig: ClaudeConfig)
    (state: ClaudeState)
    (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
            let cleaned = stripMention ev.text

            if cleaned = "" then
                do! Api.postMessage http slackConfig.BotToken ev.channel
                        "메시지를 입력해주세요." (Some threadKey)

            elif cleaned.StartsWith("/cd ") then
                let path = expandHome (cleaned.[4..].Trim())
                if not (Directory.Exists path) then
                    do! Api.postMessage http slackConfig.BotToken ev.channel
                            (sprintf ":x: not dir: %s" path) (Some threadKey)
                else
                    state.ThreadDirs.[threadKey] <- path
                    do! Api.postMessage http slackConfig.BotToken ev.channel
                            (sprintf ":file_folder: cwd set to: %s" path) (Some threadKey)

            elif cleaned = "/pwd" then
                let cwd =
                    match state.ThreadDirs.TryGetValue(threadKey) with
                    | true, dir -> dir
                    | false, _ -> state.BaseDir
                do! Api.postMessage http slackConfig.BotToken ev.channel
                        (sprintf ":file_folder: cwd is: %s" cwd) (Some threadKey)

            else
                if not (tryAcquireSession state threadKey) then
                    do! Api.postMessage http slackConfig.BotToken ev.channel
                            "Claude is already processing in this thread. Please wait."
                            (Some threadKey)
                else
                    try
                        let cwd =
                            match state.ThreadDirs.TryGetValue(threadKey) with
                            | true, dir -> dir
                            | false, _ -> state.BaseDir
                        let sid = sessionId threadKey
                        let! result = invokeClaudeCli claudeConfig.ClaudeBin cleaned sid cwd claudeConfig.TimeoutSec
                        let reply =
                            match result with
                            | Ok out ->
                                let text = clip claudeConfig.MaxReplyChars (out.Trim())
                                if text = "" then "(no output)" else sprintf "```%s```" text
                            | Error err -> sprintf "error: %s" err
                        do! Api.postMessage http slackConfig.BotToken ev.channel reply (Some threadKey)
                    finally
                        releaseSession state threadKey

        | Types.SlackEvent.OtherEvent -> ()
    }
```

### Pattern 5: ClaudeConfig — Bot-Specific Environment Variables

**What:** Separate config type for claude-specific env vars. `Slack.Common.Config.SlackConfig` is NOT modified.
**When to use:** Task 04-03, loaded in `main`.

```fsharp
// In ClaudeConfig.fs
module Bot.Claude.ClaudeConfig

open System
open System.IO

type ClaudeConfig = {
    ClaudeBin: string
    TimeoutSec: int
    MaxReplyChars: int
    BaseDir: string
}

let private expandHome (path: string) =
    if path.StartsWith("~") then
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path.[1..]
    else path

let load () : ClaudeConfig =
    let claudeBin =
        match Environment.GetEnvironmentVariable("CLAUDE_BIN") with
        | null | "" -> "/Users/ohama/.local/bin/claude"
        | v -> v
    let timeoutSec =
        match Environment.GetEnvironmentVariable("HAMA_CLAUDE_TIMEOUT_SEC") with
        | null | "" -> 120
        | v -> Int32.Parse(v)
    let maxReplyChars =
        match Environment.GetEnvironmentVariable("HAMA_MAX_REPLY_CHARS") with
        | null | "" -> 3500
        | v -> Int32.Parse(v)
    let baseDir =
        let raw =
            match Environment.GetEnvironmentVariable("HAMA_BASE_DIR") with
            | null | "" -> "~/bots"
            | v -> v
        let expanded = expandHome raw
        if Directory.Exists expanded then expanded
        else expandHome "~"
    {
        ClaudeBin = claudeBin
        TimeoutSec = timeoutSec
        MaxReplyChars = maxReplyChars
        BaseDir = baseDir
    }
```

### Pattern 6: Output Truncation (clip function)

**What:** Truncate string to MaxReplyChars (default 3500) with `...(truncated)` suffix. Port of Python `clip()`.
**When to use:** Task 04-03, inside handler before postMessage.

```fsharp
// Source: Direct port of Python clip() function
let private clip (maxChars: int) (s: string) : string =
    if s.Length <= maxChars then s
    else s.[..maxChars - 1] + "\n...(truncated)"
```

### Anti-Patterns to Avoid

- **Recursive task {} for long operations:** The receive loop in SocketEngine already uses `while` — don't introduce recursive `task {}` for subprocess calls either. The handler is called once per event (not recursive).
- **WaitForExitAsync before ReadToEndAsync:** Reversed order causes deadlock when stdout/stderr pipe buffer (64KB) fills. Always start both `ReadToEndAsync` tasks FIRST.
- **Not removing CLAUDECODE from child env:** Claude CLI refuses to start inside another Claude Code session. `psi.Environment.Remove("CLAUDECODE")` is mandatory.
- **Extending SlackConfig with Claude fields:** Claude-specific fields belong in `ClaudeConfig` (Bot.Claude module), not the shared library. Keep `Slack.Common.Config` clean.
- **Using random Guid.NewGuid() for session IDs:** Sessions must be deterministic per thread_ts so Claude remembers prior turns. UUID5 is the correct approach.
- **Not releasing session guard on exception:** The session guard `releaseSession` must be in a `finally` block — if Claude subprocess throws, the guard must still release or that thread is permanently blocked.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Lock-free concurrent session guard | Custom lock + dictionary | `ConcurrentDictionary.TryAdd()` | TryAdd is atomic; returns false on duplicate; no explicit lock |
| Deterministic session UUID | Timestamp-based or random UUID | UUID5 with SHA1 (custom 15 lines) | RFC 4122 standard; matches Python exactly; no NuGet needed |
| Process timeout | `Task.Delay + Task.WhenAny` race | `CancellationTokenSource(TimeSpan)` + `WaitForExitAsync(ct)` | CTS integrates directly with async I/O; cleaner cancellation |
| Output reading from both streams | Sequential stdout then stderr | Concurrent `ReadToEndAsync` tasks started before `WaitForExitAsync` | Sequential reads deadlock when buffer fills; concurrent reads don't |

**Key insight:** Every problem in this phase has a BCL solution. No NuGet packages are needed beyond what's already in the project.

---

## Common Pitfalls

### Pitfall 1: Nested Claude Session Blocked by CLAUDECODE

**What goes wrong:** `claude -p "prompt"` exits immediately with "Claude Code cannot be launched inside another Claude Code session."
**Why it happens:** Claude Code sets `CLAUDECODE=1` in its own process environment. Child processes inherit this. Claude CLI detects `CLAUDECODE=1` and refuses to start.
**How to avoid:** Call `psi.Environment.Remove("CLAUDECODE")` before `Process.Start(psi)`. This removes the variable from the child process's inherited environment.
**Warning signs:** Immediate non-zero exit code, error text contains "nested sessions share runtime resources".

### Pitfall 2: Pipe Deadlock on Large Output

**What goes wrong:** Bot hangs indefinitely on long Claude responses.
**Why it happens:** `p.WaitForExitAsync()` waits for the process to exit. The process can't exit because it's blocked writing to stdout (pipe buffer ~64KB full). Neither side makes progress — deadlock.
**How to avoid:** Start `stdoutTask = p.StandardOutput.ReadToEndAsync(cts.Token)` and `stderrTask = p.StandardError.ReadToEndAsync(cts.Token)` BEFORE calling `p.WaitForExitAsync(cts.Token)`.
**Warning signs:** Bot hangs on responses > ~64KB; never times out; no output in Slack.

### Pitfall 3: Session Guard Not Released on Exception

**What goes wrong:** After one Claude CLI error, the thread is permanently blocked — all future messages to that thread receive "Claude is already processing."
**Why it happens:** `releaseSession` is not called if the subprocess code throws an exception.
**How to avoid:** Wrap the subprocess block in `try ... finally releaseSession state threadKey`. The `finally` block runs even if the `task {}` throws.
**Warning signs:** Thread stops responding after any error; other threads work fine.

### Pitfall 4: Docker Auth — ~/.claude.json Not Mounted

**What goes wrong:** Claude CLI exits immediately with authentication error inside Docker container.
**Why it happens:** Claude CLI uses OAuth auth stored in `~/.claude.json` (not an API key env var). The Docker container doesn't have this file.
**How to avoid:** Mount `~/.claude.json` and `~/.claude/` as volumes in Docker, OR set `ANTHROPIC_API_KEY` env var if using API key auth. Current setup uses claude.ai OAuth.
**Warning signs:** Immediate exit from Claude CLI inside container with auth/login error.

### Pitfall 5: /cd Path Not Validated

**What goes wrong:** `/cd nonexistent-dir` sets an invalid working directory; subsequent Claude invocations fail with "No such file or directory."
**Why it happens:** Python source validates `os.path.isdir(path)` before setting — this must be preserved.
**How to avoid:** Check `Directory.Exists(expandHome path)` before setting `state.ThreadDirs.[threadKey]`. Return `:x: not dir:` error if invalid.
**Warning signs:** Claude subprocess exits with working directory error after /cd to non-existent path.

### Pitfall 6: task {} CE — Missing Branch Return Type Constraint

**What goes wrong:** Compiler error: "All branches of an if/else in a task {} CE must return the same type."
**Why it happens:** Same constraint as Bot.Third — if the `/cd` branch doesn't have a matching type with the Claude branch, compilation fails.
**How to avoid:** Extract `dispatchCommand` (returns `Task<string>`) or ensure all branches do `do! Api.postMessage ...` and return `unit`. The handler returning `Task<unit>` simplifies this — all branches just do `do! postMessage`.
**Warning signs:** FS0001 type mismatch errors at branches in `task {}`.

---

## Code Examples

### Full UUID5 Implementation (Verified Against Python)

```fsharp
// Source: dotnet fsi verification — matches Python uuid.uuid5(uuid.NAMESPACE_URL, "hama:key")
open System
open System.Security.Cryptography
open System.Text

let private namespaceUrl = Guid("6ba7b811-9dad-11d1-80b4-00c04fd430c8")

let private uuid5 (ns: Guid) (name: string) : Guid =
    let nsBytes = ns.ToByteArray()
    let nsNet = Array.copy nsBytes
    // Swap to network byte order for first 3 groups
    nsNet.[0] <- nsBytes.[3]; nsNet.[1] <- nsBytes.[2]
    nsNet.[2] <- nsBytes.[1]; nsNet.[3] <- nsBytes.[0]
    nsNet.[4] <- nsBytes.[5]; nsNet.[5] <- nsBytes.[4]
    nsNet.[6] <- nsBytes.[7]; nsNet.[7] <- nsBytes.[6]
    let nameBytes = Encoding.UTF8.GetBytes(name)
    let hash = SHA1.HashData(Array.append nsNet nameBytes)
    hash.[6] <- (hash.[6] &&& 0x0Fuy) ||| 0x50uy  // version = 5
    hash.[8] <- (hash.[8] &&& 0x3Fuy) ||| 0x80uy  // variant = RFC 4122
    let result = Array.init 16 (fun i -> hash.[i])
    let swap (arr: byte[]) i j =
        let tmp = arr.[i] in arr.[i] <- arr.[j]; arr.[j] <- tmp
    swap result 0 3; swap result 1 2; swap result 4 5; swap result 6 7
    Guid(result)

// Usage: sessionId "1234567890.123456" -> "9f675036-057c-591f-b070-4aac3176271a" (example)
let sessionId (threadKey: string) : string =
    uuid5 namespaceUrl (sprintf "hama:%s" threadKey) |> string
```

### Process Environment Variable Removal

```fsharp
// Source: dotnet fsi verification — removes CLAUDECODE from child process env
let psi = ProcessStartInfo(claudeBin)
psi.UseShellExecute <- false
psi.RedirectStandardOutput <- true
psi.RedirectStandardError <- true
// Remove CLAUDECODE so nested claude invocation is allowed
psi.Environment.Remove("CLAUDECODE") |> ignore
```

### Session Guard Usage in Handler

```fsharp
// Source: Derived from Python SESSION_RUNNING + threading.Lock pattern
if not (tryAcquireSession state threadKey) then
    do! Api.postMessage http slackConfig.BotToken ev.channel
            "Claude is already processing in this thread. Please wait." (Some threadKey)
else
    try
        // ... invoke Claude CLI ...
    finally
        releaseSession state threadKey  // MUST be in finally — releases on exception too
```

### Dockerfile (Bot.Claude — Line-for-Line of Bot.Third with Bot.Claude substituted)

```dockerfile
# Source: Bot.Third/Dockerfile pattern, verified in Phase 3
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Bots.sln .
COPY src/Slack.Common/Slack.Common.fsproj src/Slack.Common/
COPY src/Bot.Claude/Bot.Claude.fsproj src/Bot.Claude/
RUN dotnet restore src/Bot.Claude/Bot.Claude.fsproj

COPY src/Slack.Common/ src/Slack.Common/
COPY src/Bot.Claude/ src/Bot.Claude/
RUN dotnet publish src/Bot.Claude/Bot.Claude.fsproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine AS runtime
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["dotnet", "Bot.Claude.dll"]
```

**Note:** The Docker image does NOT contain `claude` CLI. CLAUDE_BIN must point to a mounted binary. `~/.claude.json` must be mounted for auth. See Open Questions.

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| Python `threading.Lock()` + dict | `ConcurrentDictionary.TryAdd()` | F# port | Lock-free; no deadlock risk from lock misuse |
| Python `subprocess.run(capture_output=True)` | `Process` + concurrent `ReadToEndAsync` tasks | .NET idiom | Explicit concurrent reads prevent pipe deadlock; `WaitForExitAsync` is non-blocking |
| Python `uuid.uuid5` | Custom SHA1-based UUID5 (15 lines) | F# port | No NuGet; exact same algorithm; verified output matches |
| Python `timeout=TIMEOUT_SEC` in `subprocess.run` | `CancellationTokenSource(TimeSpan)` + `WaitForExitAsync(ct)` | .NET idiom | CTS integrates with async I/O; more composable |

**Deprecated/outdated:**
- `Process.WaitForExit()` (blocking): Use `WaitForExitAsync()` — established pattern from Phase 3.
- `SemaphoreSlim` per-thread: `ConcurrentDictionary.TryAdd` is simpler for binary guard.

---

## Open Questions

1. **Docker: Claude CLI binary in container**
   - What we know: Claude CLI is installed at `/Users/ohama/.local/bin/claude` on host. Alpine runtime image doesn't have it.
   - What's unclear: The Dockerfile for CLDE-09 needs to either (a) install `claude` CLI inside the Alpine image or (b) mount the host binary into the container. The binary is architecture-specific (macOS ARM64) and won't run on Linux Alpine.
   - Recommendation: For task 04-04, use a bind mount (`-v /path/to/claude:/usr/local/bin/claude`) or install claude CLI via its Linux installer inside the Dockerfile. The HAMA_BASE_DIR and auth files also need to be mounted. This is a Docker-specific concern; the F# code itself is correct regardless.

2. **Claude CLI output: stdout vs stderr split**
   - What we know: In `-p` mode, the assistant response goes to stdout. Status/progress may go to stderr. Python does `p.stdout + p.stderr` to capture both.
   - What's unclear: Exact content of stderr in production (progress bars, model names, etc.) vs actual error messages.
   - Recommendation: Concatenate stdout + stderr as Python does. The `clip()` function handles truncation regardless of which stream contributed. If stderr noise is a problem, filter `stderr` for non-empty content before including.

3. **--output-format text vs json for session_id feedback**
   - What we know: `--output-format text` (default) gives clean text. `--output-format json` gives `{"type":"result","subtype":"success","result":"...","session_id":"...","cost_usd":...}`.
   - What's unclear: Whether the JSON format's `session_id` field ever differs from what we supplied.
   - Recommendation: Use text format (default). We generate session_id deterministically from thread_ts — we don't need to parse it from the response. Text format is simpler and directly postable.

---

## Sources

### Primary (HIGH confidence)

- `claude --help` output (v2.1.49) — verified all flags: `-p`, `--session-id <uuid>`, `--output-format`, `--permission-mode`, `--no-session-persistence`
- `dotnet fsi /tmp/test_uuid5.fsx` — UUID5 implementation verified to match Python output exactly for same input (`hama:test-thread-ts` → `9f675036-057c-591f-b070-4aac3176271a`)
- `dotnet fsi /tmp/test_session_guard.fsx` — `ConcurrentDictionary.TryAdd()` atomicity verified
- `dotnet fsi /tmp/test_process_timeout.fsx` — `CancellationTokenSource` + `WaitForExitAsync` + `Kill(entireProcessTree: true)` verified
- `dotnet fsi /tmp/test_env_task.fsx` — `psi.Environment.Remove("CLAUDECODE")` verified to remove from child process env
- `claude auth status` — confirmed OAuth auth via claude.ai, `~/.claude.json` is the credential file
- Existing `Bot.Third/Program.fs` — `ReadToEndAsync + WaitForExitAsync` pattern, `task {}` CE constraints confirmed

### Secondary (MEDIUM confidence)

- `printenv | grep -i claude` — confirmed `CLAUDECODE=1` is the env var causing nested session block
- `~/.claude/settings.json` — confirmed `skipDangerousModePermissionPrompt: true` (present in settings; subprocess invocation in `-p` mode skips permission prompts automatically per help text)

### Tertiary (LOW confidence)

- Assumption: Claude CLI on Linux for Docker will require a separate install step. Not tested (macOS development environment). Docker plan (04-04) should validate.

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — All BCL, no new packages, same pattern as Bot.Third
- Claude CLI flags: HIGH — Verified against installed binary v2.1.49; `-p`, `--session-id`, `--output-format text` confirmed
- CLAUDECODE env var blocker: HIGH — Verified via `printenv`; `psi.Environment.Remove()` fix verified
- UUID5 implementation: HIGH — Output verified to match Python `uuid.uuid5` exactly
- ConcurrentDictionary guard: HIGH — `TryAdd` atomicity verified via dotnet fsi
- Process timeout/kill: HIGH — `CancellationTokenSource` + `WaitForExitAsync` + `Kill` verified
- Docker auth: MEDIUM — `~/.claude.json` identified as auth file; Linux binary question open
- Architecture: HIGH — Directly follows Bot.Third pattern with additions

**Research date:** 2026-02-20
**Valid until:** 2026-03-20 (30 days — Claude CLI version may change; re-verify `claude --help` if flags are uncertain)
