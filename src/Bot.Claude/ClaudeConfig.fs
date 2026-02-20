module Bot.Claude.ClaudeConfig

open System
open System.Diagnostics
open System.IO
open System.Threading
open System.Threading.Tasks

type ClaudeConfig = {
    ClaudeBin: string
    TimeoutSec: int
    MaxReplyChars: int
    BaseDir: string
    TemplateDir: string option
}

let expandHome (path: string) =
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
    let templateDir =
        match Environment.GetEnvironmentVariable("HAMA_TEMPLATE_DIR") with
        | null | "" -> None
        | v ->
            let expanded = expandHome v
            if Directory.Exists expanded then Some expanded else None
    { ClaudeBin = claudeBin; TimeoutSec = timeoutSec; MaxReplyChars = maxReplyChars; BaseDir = baseDir; TemplateDir = templateDir }

/// Run claude CLI process with given arguments.
/// CRITICAL: psi.Environment.Remove("CLAUDECODE") — without this, Claude CLI refuses to start
/// inside a Claude Code session ("cannot be launched inside another Claude Code session").
/// CRITICAL: Start both ReadToEndAsync tasks BEFORE WaitForExitAsync — reversed order causes
/// deadlock when stdout/stderr pipe buffer (~64KB) fills on long responses.
let private runClaude
    (claudeBin: string)
    (args: string list)
    (cwd: string)
    (timeoutSec: int) : Task<Result<string, string>> =
    task {
        use cts = new CancellationTokenSource(TimeSpan.FromSeconds(float timeoutSec))
        let psi = ProcessStartInfo(claudeBin)
        for arg in args do psi.ArgumentList.Add(arg)
        psi.WorkingDirectory <- cwd
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        psi.Environment.Remove("CLAUDECODE") |> ignore
        use p = Process.Start(psi)
        let stdoutTask = p.StandardOutput.ReadToEndAsync(cts.Token)
        let stderrTask = p.StandardError.ReadToEndAsync(cts.Token)
        try
            do! p.WaitForExitAsync(cts.Token)
            let! stdout = stdoutTask
            let! stderr = stderrTask
            if p.ExitCode = 0 then return Ok stdout
            else return Error ((stdout + stderr).Trim())
        with
        | :? OperationCanceledException ->
            try p.Kill(entireProcessTree = true) with _ -> ()
            return Error (sprintf "timeout after %ds" timeoutSec)
        | ex ->
            return Error ex.Message
    }

/// Invoke claude CLI in -p (non-interactive print) mode with session continuity.
/// Strategy: try --resume first (works for existing sessions + bot restarts),
/// fall back to fresh call (no session flag) if resume fails.
let invokeClaudeCli
    (claudeBin: string)
    (prompt: string)
    (sessionId: string)
    (cwd: string)
    (timeoutSec: int) : Task<Result<string, string>> =
    task {
        // Try --resume first (handles existing sessions and bot restarts)
        let dangerFlag = "--dangerously-skip-permissions"
        let! result = runClaude claudeBin ["-p"; prompt; "--resume"; sessionId; dangerFlag] cwd timeoutSec
        match result with
        | Ok _ -> return result
        | Error err when err.Contains("Session") || err.Contains("session") ->
            // Session doesn't exist yet — start fresh without session flag
            printfn "[Bot.Claude] resume failed, starting fresh session"
            return! runClaude claudeBin ["-p"; prompt; dangerFlag] cwd timeoutSec
        | _ -> return result
    }

/// Truncate string to maxChars with suffix if truncated. Port of Python clip().
let clip (maxChars: int) (s: string) : string =
    if s.Length <= maxChars then s
    else s.[..maxChars - 1] + "\n...(truncated)"
