# Bots

Three Slack bots on F# / .NET 10, implementing Socket Mode from scratch.

## Bots

| Bot | Project | What it does |
|-----|---------|-------------|
| Echo | `Bot.Hama` | Echoes @mention text back in-thread |
| Run | `Bot.Third` | Executes whitelisted shell commands (pwd, ls, uptime, whoami) |
| Claude | `Bot.Claude` | Invokes Claude CLI with per-thread session continuity |

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Docker](https://www.docker.com/) (for container builds)
- [Claude CLI](https://docs.anthropic.com/en/docs/claude-code) (for Bot.Claude only)

## Quick Start

### Docker Compose (recommended)

```bash
# 1. Create env files from templates
cp .env.hama.example .env.hama
cp .env.third.example .env.third
cp .env.claude.example .env.claude

# 2. Fill in your Slack tokens in each .env file

# 3. Start all bots
docker compose up -d

# 4. View logs
docker compose logs -f

# 5. Stop all bots (graceful shutdown)
docker compose down
```

### Local development

```bash
# Build all
make build

# Run a bot (foreground, requires env vars exported)
make run-echo
make run-run
make run-claude

# Build Docker images individually
make docker-echo
make docker-run
make docker-claude
make docker-all
```

## Environment Variables

All bots require:

```
SLACK_BOT_TOKEN=xoxb-...    # Bot OAuth Token
SLACK_APP_TOKEN=xapp-...    # App-Level Token (connections:write scope)
```

Bot.Claude additionally uses:

```
CLAUDE_BIN=/usr/local/bin/claude    # path to claude binary
HAMA_BASE_DIR=/root                 # default working directory
HAMA_CLAUDE_TIMEOUT_SEC=120         # subprocess timeout (seconds)
HAMA_MAX_REPLY_CHARS=3500           # max response length
```

See `.env.*.example` files for full templates.

## Project Structure

```
src/
  Slack.Common/     Shared library: Socket Mode, types, API
  Bot.Hama/         Echo bot
  Bot.Third/        Run bot (whitelisted commands)
  Bot.Claude/       Claude bot (CLI subprocess + session state)
```

## Architecture

All bots share `Slack.Common` which handles:
- WebSocket connection via Socket Mode (`apps.connections.open`)
- Envelope parsing (discriminated unions: Hello / EventsApi / Disconnect)
- ACK within 3 seconds (before handler runs)
- Automatic reconnect on disconnect
- Retry suppression (`retry_attempt > 0`)
- Serialized WebSocket sends (SemaphoreSlim)
- Graceful shutdown on SIGTERM (WebSocket close code 1000)
- Structured logging (`event=xxx key=value` format)

Each bot implements a handler function with partial application:

```fsharp
let handler (http: HttpClient) (config: SlackConfig) (envelope: EventsApiEnvelope) : Task<unit>
SocketEngine.runAsync http config (handler http config) cts.Token
```

## Docker Compose

`compose.yaml` runs all three bots as independent services:

- `restart: unless-stopped` — auto-restart on crash
- `stop_grace_period: 15s` — time for WebSocket close handshake
- Per-bot `env_file` — credentials never in committed files
- Bot.Claude bind-mounts the host's `claude` binary and auth state

## Claude Bot Commands

| Command | Description |
|---------|-------------|
| `@bot <message>` | Send prompt to Claude CLI |
| `@bot /cd <path>` | Change working directory (per-thread) |
| `@bot /pwd` | Show current working directory |

Features: per-thread session continuity (UUID5), concurrent execution guard, 120s timeout, 3500-char response limit.

## Guides

| Guide | Description |
|-------|-------------|
| [Compile](guide/compile.md) | Build the solution, publish binaries |
| [Install](guide/install.md) | Prerequisites, Slack app setup, environment variables |
| [Deployment](guide/deployment.md) | Docker Compose, local execution, operations |
| [Usage](guide/usage.md) | Bot commands, examples, troubleshooting |
