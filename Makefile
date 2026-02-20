ROOT := $(HOME)/bots
SLN  := $(ROOT)/Bots.sln

# ── Python (legacy) ──────────────────────────────────────────

PYTHON := python3
VENV   := $(ROOT)/.venv
PIP    := $(VENV)/bin/pip
PY     := $(VENV)/bin/python

TMUX    ?= tmux
HAMA_SESSION   ?= hamaBot
CLAUDE_SESSION ?= claudeBot

CLAUDE_BIN ?= /Users/ohama/.local/bin/claude

HAMA_DIR   := $(ROOT)/hama
CLAUDE_DIR := $(ROOT)/claude

HAMA_ENV   := $(HAMA_DIR)/.env
CLAUDE_ENV := $(CLAUDE_DIR)/.env

HAMA_APP   := $(HAMA_DIR)/hama_echo.py
CLAUDE_APP := $(CLAUDE_DIR)/claude_persist.py

# ── F# (.NET 10) ────────────────────────────────────────────

.PHONY: help build clean run-echo run-run run-claude \
        docker-echo docker-run docker-claude docker-all \
        up down logs ps \
        venv install check \
        py-run-hama py-run-claude \
        start-hama start-claude start-all \
        attach-hama attach-claude status stop-hama stop-claude stop-all \
        logs-hama logs-claude

help:
	@echo ""
	@echo "  F# bots (.NET 10)"
	@echo "  ─────────────────"
	@echo "  make build          build all projects"
	@echo "  make run-echo       run echo bot (foreground)"
	@echo "  make run-run        run run bot (foreground)"
	@echo "  make run-claude     run claude bot (foreground)"
	@echo "  make docker-echo    build echo bot Docker image"
	@echo "  make docker-run     build run bot Docker image"
	@echo "  make docker-claude  build claude bot Docker image"
	@echo "  make docker-all     build all Docker images"
	@echo "  make clean          clean build outputs"
	@echo ""
	@echo "  Docker Compose"
	@echo "  ──────────────"
	@echo "  make up             start all bots (docker compose up -d)"
	@echo "  make down           stop all bots (docker compose down)"
	@echo "  make logs           follow all bot logs"
	@echo "  make ps             show running containers"
	@echo ""
	@echo "  Python bots (legacy)"
	@echo "  ────────────────────"
	@echo "  make install        create venv + install deps"
	@echo "  make py-run-hama    run @hamaBot in foreground"
	@echo "  make py-run-claude  run @claudeBot in foreground"
	@echo "  make start-all      start both in tmux"
	@echo "  make stop-all       stop both tmux sessions"
	@echo "  make status         show tmux session status"
	@echo ""

# ── F# targets ──────────────────────────────────────────────

build:
	dotnet build $(SLN)

run-echo:
	dotnet run --project $(ROOT)/src/Bot.Hama/

run-run:
	dotnet run --project $(ROOT)/src/Bot.Third/

run-claude:
	dotnet run --project $(ROOT)/src/Bot.Claude/

docker-echo:
	docker build -f $(ROOT)/src/Bot.Hama/Dockerfile -t bot-hama $(ROOT)

docker-run:
	docker build -f $(ROOT)/src/Bot.Third/Dockerfile -t bot-third $(ROOT)

docker-claude:
	docker build -f $(ROOT)/src/Bot.Claude/Dockerfile -t bot-claude $(ROOT)

docker-all: docker-echo docker-run docker-claude

clean:
	dotnet clean $(SLN) -v q
	@find $(ROOT)/src -type d \( -name bin -o -name obj \) -exec rm -rf {} + 2>/dev/null || true

# ── Docker Compose ─────────────────────────────────────────

up:
	docker compose -f $(ROOT)/compose.yaml up -d --build

down:
	docker compose -f $(ROOT)/compose.yaml down

logs:
	docker compose -f $(ROOT)/compose.yaml logs -f

ps:
	docker compose -f $(ROOT)/compose.yaml ps

# ── Python targets (legacy) ─────────────────────────────────

venv:
	$(PYTHON) -m venv $(VENV)

install: venv
	$(PIP) install -U pip
	$(PIP) install slack_bolt slack_sdk

check:
	@test -f $(HAMA_ENV) || (echo "Missing: $(HAMA_ENV)" && exit 1)
	@test -f $(CLAUDE_ENV) || (echo "Missing: $(CLAUDE_ENV)" && exit 1)
	@test -f $(HAMA_APP) || (echo "Missing: $(HAMA_APP)" && exit 1)
	@test -f $(CLAUDE_APP) || (echo "Missing: $(CLAUDE_APP)" && exit 1)
	@test -x "$(CLAUDE_BIN)" || (echo "claude not executable at: $(CLAUDE_BIN)" && exit 1)
	@echo "OK"

py-run-hama: check
	@cd $(HAMA_DIR) && set -a && . ./.env && set +a && $(PY) ./hama_echo.py

py-run-claude: check
	@cd $(CLAUDE_DIR) && set -a && . ./.env && set +a && \
	CLAUDE_BIN="$(CLAUDE_BIN)" $(PY) ./claude_persist.py

# ── tmux (Python) ───────────────────────────────────────────

start-hama: check
	@command -v $(TMUX) >/dev/null 2>&1 || (echo "tmux not found. Install: brew install tmux" && exit 1)
	@$(TMUX) has-session -t $(HAMA_SESSION) 2>/dev/null || \
	  $(TMUX) new-session -d -s $(HAMA_SESSION) 'cd "$(HAMA_DIR)" && set -a && . ./.env && set +a && exec "$(PY)" ./hama_echo.py'
	@echo "Started tmux: $(HAMA_SESSION)"

start-claude: check
	@command -v $(TMUX) >/dev/null 2>&1 || (echo "tmux not found. Install: brew install tmux" && exit 1)
	@$(TMUX) has-session -t $(CLAUDE_SESSION) 2>/dev/null || \
	  $(TMUX) new-session -d -s $(CLAUDE_SESSION) 'cd "$(CLAUDE_DIR)" && set -a && . ./.env && set +a && export CLAUDE_BIN="$(CLAUDE_BIN)" && exec "$(PY)" ./claude_persist.py'
	@echo "Started tmux: $(CLAUDE_SESSION)"

start-all: start-hama start-claude

attach-hama:
	@$(TMUX) attach -t $(HAMA_SESSION)

attach-claude:
	@$(TMUX) attach -t $(CLAUDE_SESSION)

status:
	@$(TMUX) has-session -t $(HAMA_SESSION) 2>/dev/null && echo "tmux session exists: $(HAMA_SESSION)" || echo "tmux session missing: $(HAMA_SESSION)"
	@$(TMUX) has-session -t $(CLAUDE_SESSION) 2>/dev/null && echo "tmux session exists: $(CLAUDE_SESSION)" || echo "tmux session missing: $(CLAUDE_SESSION)"

stop-hama:
	@$(TMUX) kill-session -t $(HAMA_SESSION) 2>/dev/null || true
	@echo "Stopped tmux: $(HAMA_SESSION)"

stop-claude:
	@$(TMUX) kill-session -t $(CLAUDE_SESSION) 2>/dev/null || true
	@echo "Stopped tmux: $(CLAUDE_SESSION)"

stop-all: stop-hama stop-claude

logs-hama:
	@$(TMUX) capture-pane -pt $(HAMA_SESSION) -S -200 || true

logs-claude:
	@$(TMUX) capture-pane -pt $(CLAUDE_SESSION) -S -200 || true
