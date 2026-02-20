module Slack.Common.Config

open System

/// Configuration loaded from environment variables at startup.
/// Fails fast if any required variable is missing or empty.
type SlackConfig = {
    /// Bot-level OAuth token (xoxb-...) — used for chat.postMessage
    BotToken: string
    /// App-level token (xapp-...) — used for apps.connections.open (Socket Mode)
    AppToken: string
}

/// Load SlackConfig from environment variables.
/// Raises InvalidOperationException if SLACK_BOT_TOKEN or SLACK_APP_TOKEN is missing or empty.
let load () : SlackConfig =
    let require (name: string) =
        match Environment.GetEnvironmentVariable(name) with
        | null | "" -> invalidOp (sprintf "Required environment variable not set: %s" name)
        | v -> v
    {
        BotToken = require "SLACK_BOT_TOKEN"
        AppToken = require "SLACK_APP_TOKEN"
    }
