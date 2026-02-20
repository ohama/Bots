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
    { ClaudeBin = claudeBin; TimeoutSec = timeoutSec; MaxReplyChars = maxReplyChars; BaseDir = baseDir }

/// Invoke claude CLI in -p (non-interactive print) mode.
/// CRITICAL: psi.Environment.Remove("CLAUDECODE") — without this, Claude CLI refuses to start
/// inside a Claude Code session ("cannot be launched inside another Claude Code session").
/// CRITICAL: Start both ReadToEndAsync tasks BEFORE WaitForExitAsync — reversed order causes
/// deadlock when stdout/stderr pipe buffer (~64KB) fills on long responses.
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
        psi.Environment.Remove("CLAUDECODE") |> ignore
        use p = Process.Start(psi)
        // Both reads must start before WaitForExitAsync
        let stdoutTask = p.StandardOutput.ReadToEndAsync(cts.Token)
        let stderrTask = p.StandardError.ReadToEndAsync(cts.Token)
        try
            do! p.WaitForExitAsync(cts.Token)
            let! stdout = stdoutTask
            let! stderr = stderrTask
            return Ok (stdout + stderr)
        with
        | :? OperationCanceledException ->
            try p.Kill(entireProcessTree = true) with _ -> ()
            return Error (sprintf "timeout after %ds" timeoutSec)
        | ex ->
            return Error ex.Message
    }

/// Truncate string to maxChars with suffix if truncated. Port of Python clip().
let clip (maxChars: int) (s: string) : string =
    if s.Length <= maxChars then s
    else s.[..maxChars - 1] + "\n...(truncated)"
