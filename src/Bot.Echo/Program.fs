module Bot.Echo.Program

open System
open System.Net.Http
open System.Runtime.InteropServices
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Slack.Common

/// Strip <@UXXXXXXX> mention prefixes from text and trim whitespace.
let private stripMention (text: string) : string =
    Regex.Replace(text, @"<@[^>]+>\s*", "").Trim()

/// Handle an events_api envelope: strip mention, reply in-thread with "echo: <text>".
let private echoHandler (http: HttpClient) (config: Config.SlackConfig) (envelope: Types.EventsApiEnvelope) : Task<unit> =
    task {
        match Types.parseEvent envelope with
        | Types.SlackEvent.AppMention ev ->
            let replyText = "echo: " + stripMention ev.text
            let threadKey = ev.thread_ts |> Option.defaultWith (fun () -> ev.ts)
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
    printfn "[Bot.Echo] Starting echo bot..."
    SocketEngine.runAsync http config (echoHandler http config) cts.Token |> _.Wait()
    0
