module Bot.Claude.Program

open System
open System.IO
open System.Net.Http
open System.Runtime.InteropServices
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common
open Bot.Claude.ClaudeConfig
open Bot.Claude.SessionState

let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

let private expandHome (path: string) =
    if path.StartsWith("~") then
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path.[1..]
    else path

/// Handle an events_api envelope: dispatch /cd, /pwd, empty-input, concurrent-guard,
/// and Claude CLI invocations; reply in-thread for all cases.
let claudeHandler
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
                do! Api.postMessage http slackConfig.BotToken ev.channel "메시지를 입력해주세요." (Some threadKey)

            elif cleaned.StartsWith("/cd ") then
                let rawPath = cleaned.[4..].Trim()
                let expandedPath = expandHome rawPath
                if Directory.Exists expandedPath then
                    state.ThreadDirs.[threadKey] <- expandedPath
                    do! Api.postMessage http slackConfig.BotToken ev.channel (sprintf "cwd: %s" expandedPath) (Some threadKey)
                else
                    do! Api.postMessage http slackConfig.BotToken ev.channel (sprintf ":x: not dir: %s" expandedPath) (Some threadKey)

            elif cleaned = "/pwd" then
                let cwd =
                    match state.ThreadDirs.TryGetValue(threadKey) with
                    | true, dir -> dir
                    | false, _ -> claudeConfig.BaseDir
                do! Api.postMessage http slackConfig.BotToken ev.channel cwd (Some threadKey)

            else
                // Claude invocation with session guard
                if not (tryAcquireSession state threadKey) then
                    do! Api.postMessage http slackConfig.BotToken ev.channel "Claude is already processing in this thread. Please wait." (Some threadKey)
                else
                    try
                        let cwd =
                            match state.ThreadDirs.TryGetValue(threadKey) with
                            | true, dir -> dir
                            | false, _ -> claudeConfig.BaseDir
                        let sid = sessionId threadKey
                        let! result = invokeClaudeCli claudeConfig.ClaudeBin cleaned sid cwd claudeConfig.TimeoutSec
                        let reply =
                            match result with
                            | Ok out ->
                                let trimmed = out.Trim()
                                let clipped = clip claudeConfig.MaxReplyChars trimmed
                                if clipped = "" then
                                    "(no output)"
                                else
                                    sprintf "```\n%s\n```" clipped
                            | Error err ->
                                sprintf "error: %s" err
                        do! Api.postMessage http slackConfig.BotToken ev.channel reply (Some threadKey)
                    finally
                        releaseSession state threadKey

        | Types.SlackEvent.OtherEvent -> ()
    }

[<EntryPoint>]
let main _ =
    let slackConfig = Config.load()
    let claudeConfig = Bot.Claude.ClaudeConfig.load()
    let state = SessionState.create()
    use http = new HttpClient()
    use cts = new CancellationTokenSource()
    Console.CancelKeyPress.Add(fun args -> args.Cancel <- true; cts.Cancel())
    use _sigterm =
        PosixSignalRegistration.Create(
            PosixSignal.SIGTERM,
            fun ctx ->
                ctx.Cancel <- true   // suppress OS default immediate kill
                cts.Cancel())        // triggers CancellationToken → SocketEngine exits
    printfn "[Bot.Claude] Starting Claude bot..."
    SocketEngine.runAsync http slackConfig (claudeHandler http slackConfig claudeConfig state) cts.Token |> _.Wait()
    0
