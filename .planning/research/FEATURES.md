# Feature Landscape: Slack Socket Mode Protocol

**Domain:** Slack Socket Mode — direct WebSocket implementation without SDK
**Researched:** 2026-02-20
**Scope:** Protocol-level features required to port 3 Python Slack bots (echo, run, claude) to F#

---

## Context

The Python bots use `slack_bolt` + `SocketModeHandler`, which wraps the entire protocol.
The F# port must implement that protocol from scratch using:
- `System.Net.WebSockets.ClientWebSocket` for the persistent connection
- `System.Net.Http.HttpClient` for REST API calls (apps.connections.open, chat.postMessage)

All features below are described at the protocol level — what the SDK was doing invisibly.

---

## Table Stakes

Features without which Socket Mode does not function at all.

| Feature | Why Required | Complexity | Protocol Detail |
|---------|-------------|------------|-----------------|
| App-level token authentication | Required to get the WSS URL | Low | `SLACK_APP_TOKEN` (xapp-...) sent as Bearer token to `apps.connections.open` |
| `apps.connections.open` call | Entry point — gets the one-time WebSocket URL | Low | POST `https://slack.com/api/apps.connections.open` with `Authorization: Bearer <xapp-token>`; response: `{ "ok": true, "url": "wss://..." }` |
| WSS connection | All event delivery happens over this | Medium | Connect to the returned WSS URL using a WebSocket client; URL is single-use and time-limited (~1 hour) |
| Hello message handling | Slack sends this immediately after WSS connect; must be parsed | Low | Slack sends: `{ "type": "hello", "connection_info": { "app_id": "A..." }, "num_connections": 1, "debug_info": { "host": "applink-...", "approximate_connection_time": 3600 } }` |
| Envelope parsing | Every inbound message is wrapped in an envelope | Low | All events arrive as: `{ "envelope_id": "<uuid>", "type": "events_api" \| "slash_commands" \| "interactive", "payload": { ... }, "accepts_response_payload": false, "retry_attempt": 0, "retry_reason": "" }` |
| Envelope acknowledgment | Slack retries if no ack within ~3 seconds | Low | Send back: `{ "envelope_id": "<same uuid>" }` as a WebSocket text frame; for `events_api` type, payload is optional since `accepts_response_payload` is false |
| `app_mention` event extraction | The actual event content lives inside the envelope payload | Low | `envelope.payload.event` contains: `{ "type": "app_mention", "user": "U...", "text": "<@BOTID> message", "ts": "1234567890.123456", "channel": "C...", "thread_ts": "1234567890.000000" (if in thread) }` |
| Bot mention stripping | The `text` field always includes the bot mention token | Low | Strip regex `<@BOTID>` from text; in Python: `re.sub(r"<@[^>]+>\s*", "", text).strip()` |
| `chat.postMessage` call | Required to send any reply | Low | POST `https://slack.com/api/chat.postMessage` with `Authorization: Bearer <xbot-token>`, Content-Type `application/json`; body: `{ "channel": "C...", "text": "reply text" }` |
| Thread reply support | All 3 bots reply in-thread | Low | Add `"thread_ts": "<parent_ts>"` to `chat.postMessage` body; use `event.thread_ts` if set, else `event.ts` |
| Bot OAuth token (xoxb) | Required for all REST API calls | Low | `SLACK_BOT_TOKEN` (xoxb-...) used for `chat.postMessage` and any other Web API calls; separate from the app-level socket token |
| Disconnect message handling | Slack sends this before closing the connection | Medium | Disconnect envelope: `{ "type": "disconnect", "reason": "refresh_requested" \| "link_disabled", "debug_info": { "host": "..." } }`; must reconnect immediately on `refresh_requested` |
| WebSocket ping/pong | Slack sends WebSocket-layer pings; missing one = dead connection | Low | Standard WebSocket protocol ping frames; respond with pong frames; `System.Net.WebSockets` handles this automatically at the library level |

---

## Differentiators

Features that make the implementation robust and production-worthy, but are not strictly required for a minimal working bot.

| Feature | Value Proposition | Complexity | Notes |
|---------|-------------------|------------|-------|
| Retry deduplication | Prevents double-execution of commands (critical for run/claude bots) | Medium | Check `envelope.retry_attempt > 0` or `envelope.retry_reason != ""` — if either is set, the event is a Slack retry. The Python claude bot already does this via `context.get("retry_num")`. In direct protocol, use the `retry_attempt` field on the envelope. |
| Reconnect loop with backoff | Sustained uptime across Slack-initiated disconnects | Medium | On `disconnect` message with `reason: "refresh_requested"`, call `apps.connections.open` again to get a new WSS URL, then reconnect. Use exponential backoff (1s, 2s, 4s) for error-triggered reconnects to avoid hammering the API. |
| Connection timeout awareness | Proactive reconnect before Slack closes the connection | Medium | `debug_info.approximate_connection_time` in the hello message indicates connection lifetime (typically 3600s). Reconnect proactively at ~80% of that time rather than waiting for a disconnect event. |
| Rate limit handling (429) | Prevents dropped messages under load | Medium | `chat.postMessage` is Tier 3 (~1 message/second/channel). On 429 response, Slack returns `Retry-After` header (seconds). Honor it: wait that many seconds, then retry the same call. |
| In-process session guard (claude bot) | Prevents overlapping Claude CLI executions in the same thread | Low | Port the `SESSION_RUNNING` dict pattern; use `System.Collections.Concurrent.ConcurrentDictionary<string, bool>` keyed on `thread_ts`. Check-and-set must be atomic — use a lock or the dict's `TryAdd`/`TryUpdate` atomics. |
| Envelope ID deduplication cache | Catches rare duplicate deliveries not flagged as retries | Medium | Maintain a bounded LRU cache (e.g. last 100 envelope_ids) to drop true duplicates. Community reports show Slack occasionally delivers events twice with unique event_ids but same content. Keep the cache small to avoid memory growth. |
| Configurable output truncation | Prevents chat.postMessage 4000-char limit errors | Low | Slack message text limit is ~4000 characters. Port the `MAX_REPLY_CHARS` env var (default 3500) and truncate with `"...(truncated)"` suffix. |
| Structured logging to stdout | Operational visibility in Docker/tmux | Low | Log: connection events (connected, disconnected, reconnecting), envelope receipt, ack sent, REST call results. No file logging needed — Docker captures stdout. |
| Graceful shutdown | Clean WebSocket close on SIGTERM | Low | Catch SIGTERM/SIGINT (for Docker stop), close WebSocket with code 1000, cancel any in-flight requests. Prevents Slack from seeing an abrupt close. |

---

## Anti-Features

Features to deliberately NOT build. These are tempting but wrong for this project.

| Anti-Feature | Why Avoid | What to Do Instead |
|--------------|-----------|-------------------|
| Slack SDK dependency (.NET) | No official .NET Slack SDK exists. Community ports are unmaintained and incomplete | Implement the protocol directly with `ClientWebSocket` + `HttpClient` — this is the project constraint and actually produces simpler, more auditable code |
| HTTP Events API (webhook mode) | Requires a public URL, certificate management, and request signature verification | Stay with Socket Mode — outbound-only connections, no public endpoint needed, no URL validation |
| Shared WebSocket connection across bots | Tempting to reduce connections, but bots have different tokens and behaviors | Keep 3 separate processes with separate connections; Socket Mode allows up to 10 connections per app, but separate processes are independently restartable and isolatable |
| Slash command handling | The 3 Python bots do not use slash commands — they use `app_mention` | `accepts_response_payload` is true for slash_commands; implementing this adds protocol complexity for zero benefit in this port |
| Interactive component handling | Not used by any of the 3 bots | Same as slash commands — only `events_api` type envelopes with `app_mention` events are relevant |
| Per-message connection open | `apps.connections.open` has its own rate limit; calling it per event will hit it | Call once at startup, reuse the connection for the lifetime of the app, reconnect only when Slack requests it |
| Webhook signature verification | Required for HTTP Events API to prevent spoofing | Not needed for Socket Mode — connections are pre-authenticated at the WSS URL level; no need to verify `X-Slack-Signature` headers |
| Message queuing / broker | Adds operational complexity (Redis, RabbitMQ, etc.) | These bots handle one command at a time per thread; the in-process session guard (`SESSION_RUNNING`) is sufficient |
| Multi-workspace support | None of the bots serve multiple workspaces | Single-workspace deployment; single token pair per bot |

---

## Feature Dependencies

The following ordering constraints apply when building the F# implementation:

```
apps.connections.open call
    → WSS connection
        → Hello message parsing
            → Envelope receive loop
                → Envelope acknowledgment (must happen within ~3s)
                → app_mention event extraction
                    → Bot mention stripping
                    → Thread key derivation (thread_ts ?? ts)
                        → chat.postMessage call
                            → Thread reply (thread_ts param)

Disconnect message handling
    → Reconnect loop
        → apps.connections.open call (cycle back to top)

Retry deduplication
    → Must happen BEFORE any business logic (echo/run/claude execution)

Session guard (claude bot only)
    → Must happen BEFORE subprocess launch
    → Must release in finally block regardless of outcome
```

Key ordering rule: **Acknowledgment must be sent before processing, not after.** If processing takes 30 seconds (e.g., Claude CLI call), Slack will have already retried the event because ack was not received within ~3 seconds. Send the ack immediately upon envelope receipt, then process asynchronously.

---

## Protocol Details Reference

### Inbound Envelope (all types)

```json
{
  "envelope_id": "cbea3d33-3080-53b1-9da6-fccc2e6e3b4e",
  "type": "events_api",
  "payload": {
    "token": "...",
    "team_id": "T...",
    "api_app_id": "A...",
    "event": {
      "type": "app_mention",
      "user": "U...",
      "text": "<@BOTID> hello world",
      "ts": "1234567890.123456",
      "channel": "C...",
      "event_ts": "1234567890.123456",
      "thread_ts": "1234567890.000000"
    },
    "event_id": "Ev...",
    "event_time": 1234567890
  },
  "accepts_response_payload": false,
  "retry_attempt": 0,
  "retry_reason": ""
}
```

### Outbound Acknowledgment

```json
{ "envelope_id": "cbea3d33-3080-53b1-9da6-fccc2e6e3b4e" }
```

### Hello Message (first message after WSS connect)

```json
{
  "type": "hello",
  "connection_info": { "app_id": "A..." },
  "num_connections": 1,
  "debug_info": {
    "host": "applink-xyz.slack.com",
    "started": "2026-02-20T00:00:00Z",
    "build_number": 1,
    "approximate_connection_time": 3600
  }
}
```

### Disconnect Message (Slack-initiated close)

```json
{
  "type": "disconnect",
  "reason": "refresh_requested",
  "debug_info": { "host": "applink-xyz.slack.com" }
}
```

### chat.postMessage Request

```
POST https://slack.com/api/chat.postMessage
Authorization: Bearer xoxb-...
Content-Type: application/json

{
  "channel": "C...",
  "text": "echo: hello world",
  "thread_ts": "1234567890.000000"
}
```

### apps.connections.open Request

```
POST https://slack.com/api/apps.connections.open
Authorization: Bearer xapp-1-...
Content-Type: application/x-www-form-urlencoded
(no body required)
```

---

## MVP Recommendation

For the F# port (which is a 1:1 feature port, not a new product), all "Table Stakes" features are required Day 1. The prioritization is:

**Phase 1 — Core protocol (blocks everything):**
1. `apps.connections.open` + WSS connection
2. Hello message parsing
3. Envelope receive loop + acknowledgment
4. `app_mention` event extraction
5. `chat.postMessage` with thread reply

**Phase 2 — Correctness (required before any bot is production-ready):**
6. Retry deduplication (prevents double-execution in run/claude bots)
7. Disconnect handling + reconnect loop
8. In-process session guard (claude bot)
9. Output truncation

**Defer (nice-to-have):**
- Envelope ID deduplication cache — retry_attempt check handles 99% of cases; true duplicate delivery is rare
- Connection timeout awareness — Slack's disconnect message handles the reconnect trigger; proactive reconnect is belt-and-suspenders
- Rate limit handling — these bots send at most 1 reply per user command; Tier 3 limits are irrelevant at this volume

---

## Sources

- [Using Socket Mode — Slack Developer Docs](https://docs.slack.dev/apis/events-api/using-socket-mode/)
- [Socket Mode implementation guide — Slack](https://api.slack.com/apis/connections/socket-implement)
- [Socket Mode overview — Slack](https://api.slack.com/apis/socket-mode)
- [Rate Limits — Slack Developer Docs](https://docs.slack.dev/apis/web-api/rate-limits/)
- [chat.postMessage reference — Slack Developer Docs](https://docs.slack.dev/reference/methods/chat.postMessage/)
- [Slack Socket Mode Support for .NET — stevenpears.dev](https://stevenpears.dev/2021/01/16/slack-socket-support/)
- [bolt-python issue: x-slack-retry-num access](https://github.com/slackapi/bolt-python/issues/731)
- [java-slack-sdk issue: disable retry in Socket Mode](https://github.com/slackapi/java-slack-sdk/issues/1245)
- [2025 rate limit changes for non-Marketplace apps](https://docs.slack.dev/changelog/2025/05/29/rate-limit-changes-for-non-marketplace-apps/)
- Existing Python source files: `/Users/ohama/bots/hama/hama_echo.py`, `/Users/ohama/bots/hama/hama_run.py`, `/Users/ohama/bots/claude/claude_persist.py`
