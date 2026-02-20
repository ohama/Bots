module Slack.Common.Api

open System.Net.Http
open System.Text
open System.Text.Json
open System.Threading.Tasks

// ---------------------------------------------------------------------------
// apps.connections.open — obtain a WebSocket URL for Socket Mode
// ---------------------------------------------------------------------------

/// Call Slack's apps.connections.open endpoint using the app-level token (xapp-...).
/// Returns the wss:// URL to connect to for Socket Mode.
///
/// IMPORTANT: This endpoint requires the APP-level token (SLACK_APP_TOKEN / xapp-...),
/// NOT the bot token (xoxb-...). Using the bot token will return ok:false / invalid_auth.
///
/// The returned URL is a temporary credential — do NOT cache it across reconnects.
/// Always call openConnection fresh to get a new URL before reconnecting.
let openConnection (http: HttpClient) (appToken: string) : Task<string> =
    task {
        use req = new HttpRequestMessage(HttpMethod.Post, "https://slack.com/api/apps.connections.open")
        req.Headers.Authorization <- Headers.AuthenticationHeaderValue("Bearer", appToken)
        // Body must be empty but content-type must be application/x-www-form-urlencoded per Slack docs
        req.Content <- new StringContent("", Encoding.UTF8, "application/x-www-form-urlencoded")
        let! resp = http.SendAsync(req)
        resp.EnsureSuccessStatusCode() |> ignore
        let! body = resp.Content.ReadAsStringAsync()
        use doc = JsonDocument.Parse(body)
        let root = doc.RootElement
        let ok = root.GetProperty("ok").GetBoolean()
        if not ok then
            let errMsg =
                match root.TryGetProperty("error") with
                | true, el -> el.GetString()
                | false, _ -> "unknown error"
            failwithf "apps.connections.open failed: %s" errMsg
        return root.GetProperty("url").GetString()
    }

// ---------------------------------------------------------------------------
// chat.postMessage — send a message to a Slack channel/thread
// ---------------------------------------------------------------------------

/// Private helper: serialize a payload record to JSON and POST to a Slack API endpoint.
let private postJson (http: HttpClient) (botToken: string) (url: string) (payload: string) : Task<unit> =
    task {
        use req = new HttpRequestMessage(HttpMethod.Post, url)
        req.Headers.Authorization <- Headers.AuthenticationHeaderValue("Bearer", botToken)
        req.Content <- new StringContent(payload, Encoding.UTF8, "application/json")
        let! resp = http.SendAsync(req)
        resp.EnsureSuccessStatusCode() |> ignore
    }

/// Post a message to a Slack channel, optionally as a thread reply.
///
/// channel:  Slack channel ID (e.g. "C0123456789")
/// text:     Message text to post
/// threadTs: When Some(ts), posts as a reply in that thread. When None, posts as a new message.
///
/// Uses the bot token (xoxb-...) for authentication.
let postMessage (http: HttpClient) (botToken: string) (channel: string) (text: string) (threadTs: string option) : Task<unit> =
    task {
        // Build the JSON payload manually to handle the optional thread_ts field cleanly.
        // We use an anonymous record so System.Text.Json serializes it correctly.
        // thread_ts is included only when Some — avoids sending null/empty string to Slack.
        let json =
            match threadTs with
            | Some ts ->
                JsonSerializer.Serialize({| channel = channel; text = text; thread_ts = ts |})
            | None ->
                JsonSerializer.Serialize({| channel = channel; text = text |})
        do! postJson http botToken "https://slack.com/api/chat.postMessage" json
    }
