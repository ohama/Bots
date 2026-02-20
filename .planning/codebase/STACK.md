# Technology Stack

**Analysis Date:** 2026-02-20

## Languages

**Primary:**
- Python 3.9.6 - Slack bot applications and CLI integration

## Runtime

**Environment:**
- Python 3.9.6 - Primary runtime
- Virtual Environment: `.venv` (isolated Python environment)

**Package Manager:**
- pip 26.0.1
- Lockfile: Present in `.venv/` directory structure

## Frameworks

**Core:**
- slack_bolt 1.27.0 - Slack bot framework for handling events and interactions
- slack_sdk 3.40.1 - Slack SDK for lower-level API access

**Build/Dev:**
- Python subprocess module - For spawning CLI processes
- threading module - For concurrent session management

## Key Dependencies

**Critical:**
- slack_bolt 1.27.0 - Why it matters: Core bot functionality, event handling, Socket Mode adapter
- slack_sdk 3.40.1 - Why it matters: Underlying Slack API client, required by slack_bolt

**Infrastructure:**
- setuptools 58.0.4 - Package building and installation

## Configuration

**Environment:**
- `.env` files in each application directory (`/hama/.env`, `/claude/.env`)
- Environment variables configured per bot instance

**Build:**
- `Makefile` at root (`/Makefile`) - Orchestrates venv setup, dependency installation, and tmux session management
- Python venv configuration at `.venv/pyvenv.cfg`

## Platform Requirements

**Development:**
- macOS (Darwin) with zsh shell
- Python 3.9+ (pre-installed or available via brew)
- tmux (for session management, installable via `brew install tmux`)

**Production:**
- Python 3.9+ runtime
- Slack workspace with bot token
- SSH or direct access to bot host
- Network connectivity for Slack Socket Mode connections

## Runtime Environment Variables

**Required:**
- `SLACK_BOT_TOKEN` - Authentication token for Slack bot (required in all bot apps)
- `SLACK_APP_TOKEN` - Socket Mode application token for real-time events (required in all bot apps)

**Optional:**
- `CLAUDE_BIN` - Path to Claude CLI executable (default: `/Users/ohama/.local/bin/claude`)
- `HAMA_BASE_DIR` - Base working directory for bot operations (default: `~/bots`)
- `HAMA_CLAUDE_TIMEOUT_SEC` - Timeout for Claude CLI subprocess calls (default: `120` seconds)
- `HAMA_MAX_REPLY_CHARS` - Maximum characters in bot replies before truncation (default: `3500`)

## Deployment Architecture

**Socket Mode:**
- All bots use Slack Socket Mode for real-time event delivery
- No webhook URLs or publicly exposed endpoints required
- Bidirectional WebSocket connections initiated from bot to Slack

**Process Management:**
- tmux sessions (`hamaBot` and `claudeBot`) for process supervision
- Make targets for session lifecycle management
- Manual session restart via tmux commands

---

*Stack analysis: 2026-02-20*
