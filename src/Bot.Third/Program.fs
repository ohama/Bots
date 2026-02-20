module Bot.Third.Program

open System
open System.Diagnostics
open System.Net.Http
open System.Runtime.InteropServices
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

/// Strip <@UXXXXXXX> mention prefixes — identical to Bot.Hama.Program.stripMention
let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

/// Whitelist: maps command keyword to executable name
let private allowed: Map<string, string> = Map.ofList [
    "pwd",    "pwd"
    "ls",     "ls"
    "uptime", "uptime"
    "whoami", "whoami"
]

/// Truncate string to limit characters (F# slice end is inclusive)
let private truncate (limit: int) (s: string) : string =
    if s.Length > limit then s.[..limit-1] else s

/// Execute a whitelisted command and return its stdout.
/// ReadToEndAsync() MUST come before WaitForExitAsync() — see deadlock pitfall in RESEARCH.md.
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

/// Dispatch cleaned text to usage/rejection/execution branches.
/// Returns Task<string> from all branches — resolves task {} CE branch type constraint.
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

/// Handle an events_api envelope: parse mention, dispatch, reply in thread.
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
    use _sigterm =
        PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            fun ctx ->
                ctx.Cancel <- true   // suppress OS default immediate kill
                cts.Cancel())        // triggers CancellationToken → SocketEngine exits
    printfn "[Bot.Third] Starting run bot..."
    SocketEngine.runAsync http config (runHandler http config) cts.Token |> _.Wait()
    0
