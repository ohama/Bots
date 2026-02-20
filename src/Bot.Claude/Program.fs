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

/// Recursively copy a directory tree (cp -r equivalent).
let rec private copyDirectory (src: string) (dst: string) =
    Directory.CreateDirectory(dst) |> ignore
    for file in Directory.GetFiles(src) do
        File.Copy(file, Path.Combine(dst, Path.GetFileName(file)))
    for dir in Directory.GetDirectories(src) do
        copyDirectory dir (Path.Combine(dst, Path.GetFileName(dir)))

let private expandHome (path: string) =
    if path.StartsWith("~") then
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path.[1..]
    else path

/// Process a message (from @mention or thread auto-reply) through command dispatch and Claude CLI.
let private processMessage
    (http: HttpClient)
    (slackConfig: Config.SlackConfig)
    (claudeConfig: ClaudeConfig)
    (state: ClaudeState)
    (channel: string)
    (threadKey: string)
    (cleaned: string) : Task<unit> =
    task {
        if cleaned = "/help" then
            let help = "*Claude Bot*\nClaude CLI를 호출하여 AI 응답을 생성합니다.\n\n`@claude <메시지>` — Claude에게 질문\n`@claude /cd <경로>` — 작업 디렉토리 변경\n`@claude /pwd` — 현재 작업 디렉토리\n`@claude /help` — 이 도움말\n\n스레드에서는 @mention 없이 대화 가능\n스레드별 세션 유지 | 타임아웃 120초 | 응답 최대 3500자"
            do! Api.postMessage http slackConfig.BotToken channel help (Some threadKey)

        elif cleaned = "" then
            do! Api.postMessage http slackConfig.BotToken channel "메시지를 입력해주세요." (Some threadKey)

        elif cleaned.StartsWith("/cd ") then
            let rawPath = cleaned.[4..].Trim()
            let cwd =
                match state.ThreadDirs.TryGetValue(threadKey) with
                | true, dir -> dir
                | false, _ -> claudeConfig.BaseDir
            let expandedPath =
                let p = expandHome rawPath
                if Path.IsPathRooted p then p else Path.GetFullPath(Path.Combine(cwd, p))
            if Directory.Exists expandedPath then
                state.ThreadDirs.[threadKey] <- expandedPath
                do! Api.postMessage http slackConfig.BotToken channel (sprintf "cwd: %s" expandedPath) (Some threadKey)
            else
                match claudeConfig.TemplateDir with
                | Some tmpl ->
                    try
                        copyDirectory tmpl expandedPath
                        state.ThreadDirs.[threadKey] <- expandedPath
                        do! Api.postMessage http slackConfig.BotToken channel (sprintf "cwd: %s (created from template)" expandedPath) (Some threadKey)
                    with ex ->
                        do! Api.postMessage http slackConfig.BotToken channel (sprintf ":x: failed to create %s: %s" expandedPath ex.Message) (Some threadKey)
                | None ->
                    do! Api.postMessage http slackConfig.BotToken channel (sprintf ":x: not dir: %s" expandedPath) (Some threadKey)

        elif cleaned = "/pwd" then
            let cwd =
                match state.ThreadDirs.TryGetValue(threadKey) with
                | true, dir -> dir
                | false, _ -> claudeConfig.BaseDir
            do! Api.postMessage http slackConfig.BotToken channel cwd (Some threadKey)

        else
            // Claude invocation with session guard
            if not (tryAcquireSession state threadKey) then
                do! Api.postMessage http slackConfig.BotToken channel "Claude is already processing in this thread. Please wait." (Some threadKey)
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
                    do! Api.postMessage http slackConfig.BotToken channel reply (Some threadKey)
                finally
                    releaseSession state threadKey

        // Mark this thread as active so subsequent messages auto-reply without @mention
        state.ActiveThreads.TryAdd(threadKey, true) |> ignore
    }

/// Handle an events_api envelope: dispatch @mentions and thread auto-replies.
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
            printfn "[Bot.Claude] recv channel=%s user=%s text=%s" ev.channel ev.user (if cleaned.Length > 80 then cleaned.[..79] + "..." else cleaned)
            do! processMessage http slackConfig claudeConfig state ev.channel threadKey cleaned

        | Types.SlackEvent.Message msg ->
            // Thread auto-reply: respond to messages in threads where the bot has already replied
            match msg.thread_ts with
            | Some threadTs when msg.bot_id.IsNone && state.ActiveThreads.ContainsKey(threadTs) ->
                let cleaned = stripMention msg.text
                printfn "[Bot.Claude] recv(thread) channel=%s user=%s text=%s" msg.channel msg.user (if cleaned.Length > 80 then cleaned.[..79] + "..." else cleaned)
                do! processMessage http slackConfig claudeConfig state msg.channel threadTs cleaned
            | _ -> ()  // not in an active thread or is a bot message — ignore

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
