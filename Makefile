ROOT := $(HOME)/bots
SLN  := $(ROOT)/Bots.sln

.PHONY: help build clean run-echo run-run run-claude \
        docker-echo docker-run docker-claude docker-all \
        up down logs ps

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
	@echo "  Python bots (legacy) → cd python && make help"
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
