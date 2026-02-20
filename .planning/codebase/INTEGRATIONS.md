# External Integrations

**Analysis Date:** 2026-02-20

## APIs & External Services

**Slack Workspace:**
- Slack Events API - Real-time event delivery via Socket Mode
  - SDK/Client: `slack_bolt` 1.27.0, `slack_sdk` 3.40.1
  - Auth: `SLACK_BOT_TOKEN` (Bot User OAuth token), `SLACK_APP_TOKEN` (Socket Mode token)
  - Connection: WebSocket via Socket Mode Handler (`slack_bolt.adapter.socket_mode.SocketModeHandler`)
  - Events subscribed: `app_mention` (message with bot mention in channel/thread)

**Claude CLI:**
- Anthropic Claude Command-Line Interface
  - Integration: Subprocess execution from `claude_persist.py`
  - Binary path: `CLAUDE_BIN` environment variable (default: `/Users/ohama/.local/bin/claude`)
  - Usage: Running Claude with `-p` flag (prompt) and `--session-id` for conversation persistence
  - Timeout: Configurable via `HAMA_CLAUDE_TIMEOUT_SEC` (default: 120 seconds)

## Data Storage

**Databases:**
- Not applicable - This is a stateless bot application

**File Storage:**
- Local filesystem only
- Working directory management via `/cd` command in `claude_persist.py`
- Thread-specific directory tracking in `THREAD_DIRS` dictionary (in-memory, ephemeral)

**Caching:**
- In-memory session state via `SESSION_RUNNING` dictionary in `claude_persist.py`
- Used for concurrency control (preventing overlapping Claude CLI executions in same thread)

## Authentication & Identity

**Auth Provider:**
- Slack OAuth 2.0 (Slack workspace native)
- Socket Mode tokens issued by Slack workspace admin

**Implementation:**
- Bot receives `SLACK_BOT_TOKEN` for API operations (posting messages, reading events)
- App receives `SLACK_APP_TOKEN` for Socket Mode WebSocket connection
- All authentication delegated to Slack; no custom identity management

## Monitoring & Observability

**Error Tracking:**
- None - Errors logged to stdout/stderr in subprocess calls

**Logs:**
- stdout/stderr capture from subprocess execution
- Console output visible in tmux session buffers
- tmux command `logs-hama` and `logs-claude` targets capture last 200 lines of session output

## CI/CD & Deployment

**Hosting:**
- Manual deployment on macOS host (`/Users/ohama/bots/`)
- Process managed via tmux sessions (no container orchestration)

**CI Pipeline:**
- None detected - Manual start/stop via Make targets

**Session Supervision:**
- tmux-based process management (see Makefile)
- No health checks or automatic restart on failure

## Webhooks & Callbacks

**Incoming:**
- Socket Mode WebSocket connection (bidirectional)
- Slack pushes `app_mention` events to bot via Socket Mode
- Bot acknowledges receipt via Socket Mode protocol

**Outgoing:**
- Bot posts replies back to Slack channel/thread via `say()` function
- Uses Slack Events API for message posting (built into `slack_bolt`)

## Environment Configuration

**Required env vars:**
- `SLACK_BOT_TOKEN` - Bot User OAuth token (must be in `.env` files)
- `SLACK_APP_TOKEN` - Socket Mode app token (must be in `.env` files)

**Optional env vars:**
- `CLAUDE_BIN` - Path to Claude CLI binary (default: `/Users/ohama/.local/bin/claude`)
- `HAMA_BASE_DIR` - Base directory for operations (default: `~/bots`)
- `HAMA_CLAUDE_TIMEOUT_SEC` - Subprocess timeout in seconds (default: `120`)
- `HAMA_MAX_REPLY_CHARS` - Max reply character limit (default: `3500`)

**Secrets location:**
- `.env` files in `/hama/.env` and `/claude/.env` (not committed to git)
- Loaded via `set -a && source ./.env && set +a` in Makefile shell environment

## Data Flow

**Slack to Bot Message Flow:**

1. User mentions bot in Slack channel: `@hamaBot hello`
2. Slack sends `app_mention` event via Socket Mode WebSocket
3. `SocketModeHandler` in bot receives event
4. Registered event handler (`@app.event("app_mention")`) processes message
5. Handler extracts cleaned message text (removes bot mention)
6. Bot processes request (echo, command execution, Claude prompt)
7. Bot calls `say()` function (built-in to slack_bolt)
8. `say()` posts reply back to same channel/thread via Slack API
9. User sees bot response in Slack

**Claude Integration (claude_persist.py only):**

1. Event handler receives Slack message
2. Handler runs Claude CLI: `[CLAUDE_BIN, "-p", prompt, "--session-id", session_id]`
3. Subprocess captures stdout and stderr
4. Output truncated to `MAX_REPLY_CHARS` if needed
5. Result posted back to Slack via `say()`

## Integration Points Summary

| Component | Protocol | Direction | Auth | Reliability |
|-----------|----------|-----------|------|-------------|
| Slack Events | Socket Mode WSS | Bidirectional | OAuth Token | Persistent connection |
| Claude CLI | Subprocess | Unidirectional (in) | File path | Process timeout |
| Local FS | File path | Read/Write | Filesystem perms | Implicit |

---

*Integration audit: 2026-02-20*
