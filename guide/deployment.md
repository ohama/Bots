# Deployment Guide

## 배포 방식 선택

| 방식 | 적합한 경우 |
|------|------------|
| Docker Compose | 프로덕션 배포 (권장) |
| 로컬 실행 | 개발/디버깅 |
| 개별 Docker | 봇별 독립 배포 |

## Docker Compose 배포 (권장)

### 1. 환경 변수 준비

```bash
cp .env.shell.example .env.shell
cp .env.echo.example .env.echo
cp .env.claude.example .env.claude
```

각 파일에 실제 Slack 토큰 입력. 이 파일들은 `.gitignore`로 보호되어 커밋되지 않는다.

### 2. 전체 시작

```bash
make up
# 또는:
docker compose up -d --build
```

`--build`는 소스 변경 시 이미지를 자동 재빌드한다. 변경 없으면 캐시 사용.

### 3. 상태 확인

```bash
make ps
# 또는:
docker compose ps
```

```
NAME         SERVICE      STATUS
bot-shell     bot-shell     running
bot-echo    bot-echo    running
bot-claude   bot-claude   running
```

### 4. 로그 확인

```bash
make logs
# 또는:
docker compose logs -f

# 특정 봇만:
docker compose logs -f bot-shell
```

정상 연결 시 로그:

```
[SocketEngine] event=connecting url=wss://wss-xxx.slack.com/...
[SocketEngine] event=connected num_connections=1
```

### 5. 정지

```bash
make down
# 또는:
docker compose down
```

SIGTERM → WebSocket close code 1000 → 정상 종료. `stop_grace_period: 15s` 내에 종료되지 않으면 SIGKILL.

### 6. 재시작 (소스 변경 후)

```bash
make down && make up
```

또는 특정 봇만:

```bash
docker compose up -d --build bot-shell
```

## compose.yaml 구성

```yaml
services:
  bot-shell:
    build: { context: ., dockerfile: src/Bot.Shell/Dockerfile }
    restart: unless-stopped      # 크래시 시 자동 재시작
    stop_grace_period: 15s       # WebSocket close 대기 시간
    env_file: .env.shell          # 봇별 환경 변수

  bot-echo:
    # ... (동일 패턴)

  bot-claude:
    # ... (동일 패턴)
    volumes:                     # Claude CLI 바인드 마운트
      - source: /Users/ohama/.local/bin/claude
        target: /usr/local/bin/claude
        read_only: true
      - source: /Users/ohama/.claude
        target: /root/.claude    # CLI 인증 정보
```

### Bot.Claude 바인드 마운트

Bot.Claude는 호스트의 Claude CLI 바이너리와 인증 정보를 컨테이너에 마운트한다:

- `/Users/ohama/.local/bin/claude` → `/usr/local/bin/claude` (실행 파일, 읽기 전용)
- `/Users/ohama/.claude` → `/root/.claude` (세션/인증 상태)

다른 호스트에서 배포할 때는 `compose.yaml`의 `source` 경로를 수정해야 한다:

```yaml
volumes:
  - source: /path/to/your/claude    # ← 호스트의 claude 경로
    target: /usr/local/bin/claude
    read_only: true
  - source: /home/user/.claude      # ← 호스트의 ~/.claude 경로
    target: /root/.claude
```

## Docker 이미지 빌드

개별 이미지만 빌드할 때:

```bash
make docker-shell     # bot-shell 이미지
make docker-echo     # bot-echo 이미지
make docker-claude   # bot-claude 이미지
make docker-all      # 전체
```

### 이미지 구성

모든 Dockerfile은 동일한 패턴의 multi-stage 빌드:

```
Stage 1 (build):   mcr.microsoft.com/dotnet/sdk:10.0
                   → dotnet restore → dotnet publish -c Release

Stage 2 (runtime): mcr.microsoft.com/dotnet/runtime:10.0-alpine
                   → COPY --from=build → ENTRYPOINT ["dotnet", "Bot.xxx.dll"]
```

- Alpine 베이스로 이미지 크기 최소화 (~150MB)
- ASP.NET 런타임 불필요 (콘솔 앱이므로 `runtime` 이미지 사용)

## 로컬 실행

Docker 없이 직접 실행할 때:

```bash
# 환경 변수 export 필요
export SLACK_BOT_TOKEN=xoxb-...
export SLACK_APP_TOKEN=xapp-...

# 봇 실행 (Ctrl+C로 종료)
make run-shell
make run-echo
make run-claude
```

로컬에서 Bot.Claude 실행 시 추가 환경 변수:

```bash
export CLAUDE_BIN=$(which claude)
export HAMA_BASE_DIR=~/bots
```

## 운영

### 자동 재시작

`restart: unless-stopped` 정책에 의해:

- 봇 크래시 → 자동 재시작
- `docker compose down` → 재시작 안 함
- 호스트 재부팅 → Docker 데몬 시작 시 자동 재시작

### 정상 종료 흐름

```
SIGTERM
  → PosixSignalRegistration 핸들러
  → ctx.Cancel <- true (OS 즉시 kill 방지)
  → CancellationTokenSource.Cancel()
  → SocketEngine: WebSocket CloseAsync(NormalClosure, CancellationToken.None)
  → 프로세스 종료 (exit code 0)
```

### 로그 형식

구조화된 key=value 형식:

```
[SocketEngine] event=connecting url=wss://...
[SocketEngine] event=connected num_connections=1
[SocketEngine] event=ack_sent envelope_id=abc123
[SocketEngine] event=retry_suppressed envelope_id=abc123
[SocketEngine] event=disconnect
[SocketEngine] event=closed code=1000
```

### 재연결

Slack이 `disconnect` 메시지를 보내면 (보통 연결 수명 만료):

1. SocketEngine이 감지
2. `apps.connections.open`으로 새 WebSocket URL 획득
3. 새 WebSocket 연결 수립
4. `hello` 메시지 수신 확인
5. 이벤트 수신 재개

이 과정은 자동이며 개입 불필요.

## Makefile 명령어 요약

```bash
# 빌드
make build           # dotnet build Bots.sln
make clean           # 빌드 산출물 삭제

# 로컬 실행
make run-shell        # Hama 봇 (foreground)
make run-echo        # Echo 봇 (foreground)
make run-claude      # Claude 봇 (foreground)

# Docker 이미지
make docker-shell     # Hama 봇 이미지 빌드
make docker-echo     # Echo 봇 이미지 빌드
make docker-claude   # Claude 봇 이미지 빌드
make docker-all      # 전체 이미지 빌드

# Docker Compose
make up              # 전체 시작 (빌드 포함)
make down            # 전체 정지
make logs            # 로그 follow
make ps              # 컨테이너 상태
```
