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

## Environment Variables

All bots require:

```
SLACK_BOT_TOKEN=xoxb-...
SLACK_APP_TOKEN=xapp-...
```

Bot.Claude additionally uses:

```
CLAUDE_BIN=/Users/ohama/.local/bin/claude   # path to claude binary
HAMA_CLAUDE_TIMEOUT_SEC=120                 # subprocess timeout (seconds)
HAMA_MAX_REPLY_CHARS=3500                   # max response length
HAMA_BASE_DIR=~/bots                        # default working directory
```

## Quick Start

```bash
# Build all
make build

# Run a bot (foreground)
make run-echo
make run-run
make run-claude

# Docker
make docker-echo
make docker-run
make docker-claude
```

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

Each bot implements a handler function with partial application:

```fsharp
let handler (http: HttpClient) (config: SlackConfig) (envelope: EventsApiEnvelope) : Task<unit>
SocketEngine.runAsync http config (handler http config) cts.Token
```
