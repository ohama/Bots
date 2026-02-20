module Slack.Common.SocketEngine

open System
open System.Net.Http
open System.Net.WebSockets
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks

// ---------------------------------------------------------------------------
// Send serializer — SemaphoreSlim(1,1) fallback
// Ensures at most one concurrent SendAsync on the WebSocket at a time.
// (FSharp.Control.Websockets.TPL.ThreadSafeWebSocket.createFromWebSocket
//  requires DataflowBlockOptions in 0.3.0 — SemaphoreSlim is simpler and equivalent.)
// ---------------------------------------------------------------------------

let private sendSemaphore = new SemaphoreSlim(1, 1)

let private sendUtf8 (ws: ClientWebSocket) (json: string) (ct: CancellationToken) : Task<unit> =
    task {
        do! sendSemaphore.WaitAsync(ct)
        try
            let bytes = Encoding.UTF8.GetBytes(json)
            do! ws.SendAsync(
                    ArraySegment<byte>(bytes),
                    WebSocketMessageType.Text,
                    endOfMessage = true,
                    cancellationToken = ct)
        finally
            sendSemaphore.Release() |> ignore
    }

let private receiveUtf8 (ws: ClientWebSocket) (ct: CancellationToken) : Task<string option> =
    task {
        let buf = new System.IO.MemoryStream()
        let chunk = Array.zeroCreate<byte> 4096
        let mutable endOfMessage = false
        let mutable closed = false
        while not endOfMessage && not closed do
            let! result = ws.ReceiveAsync(ArraySegment<byte>(chunk), ct)
            match result.MessageType with
            | WebSocketMessageType.Close ->
                closed <- true
            | _ ->
                buf.Write(chunk, 0, result.Count)
                endOfMessage <- result.EndOfMessage
        if closed then return None
        else return Some (Encoding.UTF8.GetString(buf.ToArray()))
    }

// ---------------------------------------------------------------------------
// ACK helper — send envelope_id back within 3 seconds (Slack requirement)
// ---------------------------------------------------------------------------

/// Send an ACK for an events_api envelope.
/// Must be called BEFORE the handler to stay within Slack's 3-second window.
let private sendAck (ws: ClientWebSocket) (envelopeId: string) (ct: CancellationToken) : Task<unit> =
    task {
        let ackJson = JsonSerializer.Serialize({| envelope_id = envelopeId |})
        do! sendUtf8 ws ackJson ct
        printfn "[SocketEngine] event=ack_sent envelope_id=%s" envelopeId
    }

// ---------------------------------------------------------------------------
// Main engine — connect, receive loop, reconnect on disconnect
// ---------------------------------------------------------------------------

/// Run the Slack Socket Mode receive loop.
///
/// http:       Shared HttpClient (caller owns lifetime)
/// config:     SlackConfig with AppToken (for apps.connections.open) — bot token not needed here
/// handler:    Async function invoked for each non-retry events_api envelope.
///             Called AFTER ACK is sent. May be long-running (e.g. Claude CLI subprocess).
/// ct:         CancellationToken — cancel to stop the engine cleanly
///
/// The engine loops indefinitely until ct is cancelled:
///   1. Call apps.connections.open to get a fresh WSS URL
///   2. Connect WebSocket — sends are serialized via SemaphoreSlim(1,1)
///   3. Receive messages in a while loop (not recursive — avoids stack overflow in task {})
///   4. On hello: log connection confirmation
///   5. On events_api: ACK immediately, skip handler if retry_attempt > 0, else call handler
///   6. On disconnect: exit inner loop, outer loop reconnects with fresh URL
///   7. On WebSocket error or close: exit inner loop, outer loop reconnects
let runAsync
    (http: HttpClient)
    (config: Config.SlackConfig)
    (handler: Types.EventsApiEnvelope -> Task<unit>)
    (ct: CancellationToken) : Task<unit> =
    task {
        while not ct.IsCancellationRequested do
            // Step 1: Get a fresh WSS URL — never reuse across reconnects (URLs are temporary credentials)
            let! wssUrl = Api.openConnection http config.AppToken
            printfn "[SocketEngine] event=connecting"

            // Step 2: Connect WebSocket
            use ws = new ClientWebSocket()
            // PING/PONG keep-alive — detects dead connections within the timeout window
            ws.Options.KeepAliveInterval <- TimeSpan.FromSeconds(20.0)

            try
                do! ws.ConnectAsync(Uri(wssUrl), ct)
            with ex ->
                eprintfn "[SocketEngine] event=connect_failed error=%s" ex.Message
                do! Task.Delay(5000, ct)

            // Step 3: Receive loop — while loop inside task {}, NOT recursive task {}
            // Recursive task {} does not tail-call-optimize and causes stack overflow at high volume.
            let mutable connected = ws.State = WebSocketState.Open

            while connected && ws.State = WebSocketState.Open && not ct.IsCancellationRequested do
                let! received =
                    task {
                        try
                            let! msg = receiveUtf8 ws ct
                            return Ok msg
                        with ex ->
                            return Error ex
                    }

                match received with
                | Error ex ->
                    // WebSocket error — log and exit inner loop to trigger reconnect
                    eprintfn "[SocketEngine] event=receive_error error=%s" ex.Message
                    connected <- false

                | Ok None ->
                    // Server closed the connection — reconnect
                    printfn "[SocketEngine] event=server_close"
                    connected <- false

                | Ok (Some json) ->
                    try
                        match Types.parseEnvelope json with

                        | Types.SlackEnvelope.Hello payload ->
                            // Step 4: Log hello — confirms Socket Mode handshake succeeded
                            printfn "[SocketEngine] event=connected num_connections=%d" payload.num_connections

                        | Types.SlackEnvelope.Disconnect payload ->
                            // Step 6: Slack requests reconnect — exit inner loop, outer loop reconnects
                            printfn "[SocketEngine] event=disconnect reason=%s" payload.reason
                            connected <- false

                        | Types.SlackEnvelope.EventsApi envelope ->
                            // Step 5a: ACK FIRST — must arrive at Slack within 3 seconds
                            // The handler may take many seconds (e.g. Claude CLI subprocess call)
                            // If ACK is delayed past 3 seconds, Slack retries the event.
                            do! sendAck ws envelope.envelope_id ct

                            // Step 5b: Suppress retries — retry_attempt > 0 means duplicate delivery
                            // We already ACKed (above) so Slack knows we received it.
                            // We do NOT call the handler again for duplicate events.
                            let isRetry =
                                envelope.retry_attempt
                                |> Option.exists (fun n -> n > 0)

                            if isRetry then
                                printfn "[SocketEngine] event=retry_suppressed envelope_id=%s" envelope.envelope_id
                            else
                                // Step 5c: Dispatch to bot handler — runs after ACK
                                try
                                    do! handler envelope
                                with handlerEx ->
                                    eprintfn "[SocketEngine] event=handler_error envelope_id=%s error=%s"
                                        envelope.envelope_id handlerEx.Message

                    with parseEx ->
                        eprintfn "[SocketEngine] event=parse_error error=%s json_prefix=%s"
                            parseEx.Message
                            (if json.Length > 200 then json.[..199] + "..." else json)

            // Inner loop exited — brief pause before reconnect, or close WebSocket on shutdown
            if not ct.IsCancellationRequested then
                do! Task.Delay(1000, ct)
            else
                // Cancellation requested — close WebSocket with code 1000 before exiting
                if ws.State = WebSocketState.Open || ws.State = WebSocketState.CloseReceived then
                    try
                        do! ws.CloseAsync(
                                WebSocketCloseStatus.NormalClosure,
                                "shutdown",
                                CancellationToken.None)
                        printfn "[SocketEngine] event=closed code=1000"
                    with ex ->
                        eprintfn "[SocketEngine] event=close_failed error=%s" ex.Message
    }
