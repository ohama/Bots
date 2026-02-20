module Bot.Shell.Program

open System
open System.Diagnostics
open System.Net.Http
open System.Runtime.InteropServices
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

/// Strip <@UXXXXXXX> mention prefixes — identical to Bot.Echo.Program.stripMention
let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

/// Truncate string to limit characters (F# slice end is inclusive)
let private truncate (limit: int) (s: string) : string =
    if s.Length > limit then s.[..limit-1] else s

/// Execute a shell command via /bin/sh and return stdout + stderr.
/// ReadToEndAsync() MUST come before WaitForExitAsync() — see deadlock pitfall in RESEARCH.md.
let private executeShell (cmd: string) : Task<string> =
    task {
        let psi = ProcessStartInfo("/bin/sh", $"-c \"{cmd}\"")
        psi.RedirectStandardOutput <- true
        psi.RedirectStandardError <- true
        psi.UseShellExecute <- false
        use p = Process.Start(psi)
        let! stdout = p.StandardOutput.ReadToEndAsync()
        let! stderr = p.StandardError.ReadToEndAsync()
        do! p.WaitForExitAsync()
        let output = if String.IsNullOrEmpty stderr then stdout else stdout + stderr
        return output
    }

/// Dispatch mention text to shell execution.
let private dispatchCommand (cleaned: string) : Task<string> =
    task {
        if String.IsNullOrWhiteSpace cleaned then
            return "usage: @shell <shell command>"
        else
            try
                let! output = executeShell cleaned
                let truncated = truncate 3000 output
                return sprintf "```\n%s\n```" truncated
            with ex ->
                return ex.Message
    }

/// Handle an events_api envelope: execute shell command, reply in thread.
let private shellHandler
    (http: HttpClient)
    (config: Config.SlackConfig)
    (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let cleaned = stripMention ev.text
            printfn "[Bot.Shell] recv channel=%s user=%s cmd=%s" ev.channel ev.user cleaned
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
            let! replyText =
                if cleaned = "/help" then
                    task { return "*Shell Bot*\n셸 명령을 실행하고 결과를 반환합니다.\n\n`@shell <명령>` — 셸 명령 실행\n`@shell /help` — 이 도움말\n\n출력 최대 3000자." }
                else
                    dispatchCommand cleaned
            printfn "[Bot.Shell] send channel=%s reply_len=%d" ev.channel replyText.Length
            do! Api.postMessage http config.BotToken ev.channel replyText None
        | Types.SlackEvent.Message _ | Types.SlackEvent.OtherEvent -> ()
    }

[<EntryPoint>]
let main _ =
    let config = Config.load()
    use http = new HttpClient()
    use cts = new CancellationTokenSource()
    Console.CancelKeyPress.Add(fun args -> args.Cancel <- true; cts.Cancel())
    use _sigterm =
        PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            fun ctx ->
                ctx.Cancel <- true   // suppress OS default immediate kill
                cts.Cancel())        // triggers CancellationToken → SocketEngine exits
    printfn "[Bot.Shell] Starting shell bot..."
    SocketEngine.runAsync http config (shellHandler http config) cts.Token |> _.Wait()
    0
