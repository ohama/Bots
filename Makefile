ROOT := $(HOME)/bots
SLN  := $(ROOT)/Bots.sln

.PHONY: help build clean run-shell run-echo run-claude \
        docker-shell docker-echo docker-all \
        start stop restart status

help:
	@echo ""
	@echo "  F# bots (.NET 10)"
	@echo "  ─────────────────"
	@echo "  make build          build all projects"
	@echo "  make run-shell       run shell bot (foreground)"
	@echo "  make run-echo       run echo bot (foreground)"
	@echo "  make run-claude     run claude bot (foreground)"
	@echo "  make docker-shell    build shell bot Docker image"
	@echo "  make docker-echo    build echo bot Docker image"
	@echo "  make docker-claude  build claude bot Docker image"
	@echo "  make docker-all     build all Docker images"
	@echo "  make clean          clean build outputs"
	@echo ""
	@echo "  tmux (local execution)"
	@echo "  ──────────────────────"
	@echo "  make start          start all bots in tmux"
	@echo "  make stop           stop all bots"
	@echo "  make restart        stop + start"
	@echo "  make status         show running sessions"
	@echo "  make start-shell     start hama only"
	@echo "  make stop-shell      stop hama only"
	@echo "  make logs-shell      attach to hama session"
	@echo ""
	@echo "  Docker"
	@echo "  ──────"
	@echo "  make docker-shell    build hama image"
	@echo "  make docker-echo    build echo image"
	@echo "  make docker-all     build all images"
	@echo ""

# ── F# targets ──────────────────────────────────────────────

build:
	dotnet build $(SLN)

run-shell:
	set -a && . $(ROOT)/.env.shell && set +a && dotnet run --project $(ROOT)/src/Bot.Shell/

run-echo:
	set -a && . $(ROOT)/.env.echo && set +a && dotnet run --project $(ROOT)/src/Bot.Echo/

run-claude:
	set -a && . $(ROOT)/.env.claude && set +a && dotnet run --project $(ROOT)/src/Bot.Claude/

docker-shell:
	docker build -f $(ROOT)/src/Bot.Shell/Dockerfile -t bot-shell $(ROOT)

docker-echo:
	docker build -f $(ROOT)/src/Bot.Echo/Dockerfile -t bot-echo $(ROOT)

docker-all: docker-shell docker-echo

clean:
	dotnet clean $(SLN) -v q
	@find $(ROOT)/src -type d \( -name bin -o -name obj \) -exec rm -rf {} + 2>/dev/null || true

# ── tmux (local execution) ────────────────────────────────

BOTS := shell echo claude

define tmux-start
	@if tmux has-session -t bot-$(1) 2>/dev/null; then \
		echo "bot-$(1) already running"; \
	else \
		tmux new-session -d -s bot-$(1) \
			"set -a && . $(ROOT)/.env.$(1) && set +a && dotnet run --project $(ROOT)/src/Bot.$(2)/"; \
		echo "bot-$(1) started"; \
	fi
endef

start-shell:
	$(call tmux-start,shell,Shell)

start-echo:
	$(call tmux-start,echo,Echo)

start-claude:
	$(call tmux-start,claude,Claude)

start: start-shell start-echo start-claude

stop-shell:
	@tmux kill-session -t bot-shell 2>/dev/null && echo "bot-shell stopped" || echo "bot-shell not running"

stop-echo:
	@tmux kill-session -t bot-echo 2>/dev/null && echo "bot-echo stopped" || echo "bot-echo not running"

stop-claude:
	@tmux kill-session -t bot-claude 2>/dev/null && echo "bot-claude stopped" || echo "bot-claude not running"

stop: stop-shell stop-echo stop-claude

restart: stop start

status:
	@for b in $(BOTS); do \
		if tmux has-session -t bot-$$b 2>/dev/null; then \
			echo "bot-$$b: running"; \
		else \
			echo "bot-$$b: stopped"; \
		fi; \
	done

logs-%:
	tmux attach-session -t bot-$*
