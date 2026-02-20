module Slack.Common.Types

open System.Text.Json

// ---------------------------------------------------------------------------
// Inner payload record types (deserialized from JSON by System.Text.Json)
// ---------------------------------------------------------------------------

/// Payload of the "hello" envelope — confirms connection is established.
type HelloPayload = {
    num_connections: int
}

/// The inner Slack event inside an events_api envelope.
/// app_mention is the only event type we handle; all others are ignored.
type AppMentionEvent = {
    /// Raw text of the message including the bot mention (e.g. "<@U123> hello")
    text: string
    /// Timestamp of this message — used as thread_ts if not already in a thread
    ts: string
    /// Present when the message is inside an existing thread
    thread_ts: string option
    /// Channel ID where the event occurred
    channel: string
    /// User ID of the sender
    user: string
}

/// A plain message event (no @mention required).
/// Used for thread auto-reply: once a bot replies in a thread, subsequent messages
/// in that thread are captured as Message events.
type MessageEvent = {
    text: string
    ts: string
    thread_ts: string option
    channel: string
    user: string
    /// Bot messages have bot_id set — used to filter out the bot's own messages.
    bot_id: string option
}

/// Discriminated union for the Slack event inside the payload.
/// Unknown event types are captured by OtherEvent to avoid parse errors.
[<RequireQualifiedAccess>]
type SlackEvent =
    | AppMention of AppMentionEvent
    | Message of MessageEvent
    | OtherEvent

/// Inner payload carried by an events_api envelope.
type EventsApiPayload = {
    event: System.Text.Json.JsonElement  // parsed manually — see parseEvent below
}

/// The outer events_api envelope (the full envelope received over WebSocket).
type EventsApiEnvelope = {
    /// Unique ID — must be echoed back as ACK within 3 seconds
    envelope_id: string
    /// Whether this delivery accepts an inline response payload (almost always false)
    accepts_response_payload: bool
    /// Present and > 0 on Slack retries — indicates duplicate delivery; ignore handler
    retry_attempt: int option
    /// Reason for retry (e.g. "timeout") — informational only
    retry_reason: string option
    /// Raw JSON element for the payload — parsed separately after ACK
    payload: System.Text.Json.JsonElement
}

/// Payload of the "disconnect" envelope — signals Slack wants us to reconnect.
type DisconnectPayload = {
    /// Reason code: "link_disabled" | "warning" | "refresh_requested"
    reason: string
}

/// Top-level discriminated union for all Slack Socket Mode envelope variants.
[<RequireQualifiedAccess>]
type SlackEnvelope =
    | Hello of HelloPayload
    | EventsApi of EventsApiEnvelope
    | Disconnect of DisconnectPayload

// ---------------------------------------------------------------------------
// Envelope parser — dispatches on the JSON "type" field
// ---------------------------------------------------------------------------

/// Parse a raw JSON string from the WebSocket into a SlackEnvelope DU.
/// Uses manual JsonDocument dispatch on the top-level "type" field.
/// Raises an exception on truly unknown type values (should not occur in practice).
let parseEnvelope (json: string) : SlackEnvelope =
    use doc = JsonDocument.Parse(json)
    let root = doc.RootElement
    let envelopeType = root.GetProperty("type").GetString()
    match envelopeType with
    | "hello" ->
        let numConn =
            match root.TryGetProperty("num_connections") with
            | true, el -> el.GetInt32()
            | false, _ -> 0
        SlackEnvelope.Hello { num_connections = numConn }
    | "events_api" ->
        let envelopeId = root.GetProperty("envelope_id").GetString()
        let acceptsResp =
            match root.TryGetProperty("accepts_response_payload") with
            | true, el -> el.GetBoolean()
            | false, _ -> false
        let retryAttempt =
            match root.TryGetProperty("retry_attempt") with
            | true, el -> Some (el.GetInt32())
            | false, _ -> None
        let retryReason =
            match root.TryGetProperty("retry_reason") with
            | true, el when el.ValueKind <> JsonValueKind.Null -> Some (el.GetString())
            | _ -> None
        // Clone the payload element so it survives JsonDocument disposal
        let payloadEl =
            match root.TryGetProperty("payload") with
            | true, el -> el.Clone()
            | false, _ -> JsonDocument.Parse("{}").RootElement.Clone()
        SlackEnvelope.EventsApi {
            envelope_id = envelopeId
            accepts_response_payload = acceptsResp
            retry_attempt = retryAttempt
            retry_reason = retryReason
            payload = payloadEl
        }
    | "disconnect" ->
        let reason =
            match root.TryGetProperty("reason") with
            | true, el -> el.GetString()
            | false, _ -> "unknown"
        SlackEnvelope.Disconnect { reason = reason }
    | other ->
        failwithf "Unknown Slack envelope type: '%s'" other

/// Extract the SlackEvent from an EventsApiEnvelope payload element.
/// Returns OtherEvent for any event type that is not "app_mention".
let parseEvent (envelope: EventsApiEnvelope) : SlackEvent =
    let eventEl =
        match envelope.payload.TryGetProperty("event") with
        | true, el -> el
        | false, _ -> failwith "events_api envelope missing 'event' field in payload"
    let eventType =
        match eventEl.TryGetProperty("type") with
        | true, el -> el.GetString()
        | false, _ -> ""
    match eventType with
    | "app_mention" ->
        let text = eventEl.GetProperty("text").GetString()
        let ts = eventEl.GetProperty("ts").GetString()
        let threadTs =
            match eventEl.TryGetProperty("thread_ts") with
            | true, el when el.ValueKind <> JsonValueKind.Null -> Some (el.GetString())
            | _ -> None
        let channel = eventEl.GetProperty("channel").GetString()
        let user = eventEl.GetProperty("user").GetString()
        SlackEvent.AppMention {
            text = text
            ts = ts
            thread_ts = threadTs
            channel = channel
            user = user
        }
    | "message" ->
        // Skip message subtypes (bot_message, message_changed, etc.)
        match eventEl.TryGetProperty("subtype") with
        | true, _ -> SlackEvent.OtherEvent
        | false, _ ->
            let text = eventEl.GetProperty("text").GetString()
            let ts = eventEl.GetProperty("ts").GetString()
            let threadTs =
                match eventEl.TryGetProperty("thread_ts") with
                | true, el when el.ValueKind <> JsonValueKind.Null -> Some (el.GetString())
                | _ -> None
            let channel = eventEl.GetProperty("channel").GetString()
            let user =
                match eventEl.TryGetProperty("user") with
                | true, el when el.ValueKind <> JsonValueKind.Null -> el.GetString()
                | _ -> ""
            let botId =
                match eventEl.TryGetProperty("bot_id") with
                | true, el when el.ValueKind <> JsonValueKind.Null -> Some (el.GetString())
                | _ -> None
            SlackEvent.Message {
                text = text
                ts = ts
                thread_ts = threadTs
                channel = channel
                user = user
                bot_id = botId
            }
    | _ -> SlackEvent.OtherEvent
