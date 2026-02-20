# Install Guide

## 1. .NET 10 SDK 설치

### macOS (Homebrew)

```bash
brew install dotnet@10
```

또는 [공식 다운로드 페이지](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)에서 설치.

### Linux (Ubuntu/Debian)

```bash
# Microsoft 패키지 저장소 등록 후:
sudo apt-get install -y dotnet-sdk-10.0
```

설치 확인:

```bash
dotnet --version
```

## 2. Docker 설치

Docker Compose로 배포할 경우 필요.

### macOS

```bash
brew install --cask docker
```

또는 [Docker Desktop](https://www.docker.com/products/docker-desktop/) 설치.

### Linux

```bash
# Docker Engine 설치 (https://docs.docker.com/engine/install/)
curl -fsSL https://get.docker.com | sh
```

설치 확인:

```bash
docker --version
docker compose version
```

## 3. Claude CLI 설치 (Bot.Claude 전용)

Bot.Claude를 사용하려면 Claude CLI가 필요하다.

```bash
# npm 으로 설치
npm install -g @anthropic-ai/claude-code

# 또는 직접 다운로드
# https://docs.anthropic.com/en/docs/claude-code
```

설치 확인:

```bash
claude --version
which claude
```

Claude CLI 인증:

```bash
claude
# 처음 실행 시 브라우저에서 로그인 → ~/.claude/ 에 인증 정보 저장됨
```

## 4. Slack 앱 설정

### 앱 생성

1. [Slack API](https://api.slack.com/apps) → **Create New App** → **From scratch**
2. 봇마다 별도 앱 생성 (echo, run, claude 각각)

### Socket Mode 활성화

1. 앱 설정 → **Socket Mode** → Enable
2. **App-Level Token** 생성 (scope: `connections:write`) → `xapp-...` 토큰 복사

### Bot Token Scopes 설정

앱 설정 → **OAuth & Permissions** → **Bot Token Scopes**:

- `app_mentions:read` — @mention 이벤트 수신
- `chat:write` — 메시지 전송

### Event Subscriptions 설정

앱 설정 → **Event Subscriptions** → Enable → **Subscribe to bot events**:

- `app_mention` 추가

### 앱 설치

앱 설정 → **Install to Workspace** → 권한 승인 → `xoxb-...` 토큰 복사

## 5. 환경 변수 설정

### Docker Compose 사용 시

```bash
# 템플릿에서 복사
cp .env.shell.example .env.shell
cp .env.echo.example .env.echo
cp .env.claude.example .env.claude
```

각 `.env` 파일에 실제 토큰 입력:

```
SLACK_BOT_TOKEN=xoxb-실제-토큰
SLACK_APP_TOKEN=xapp-실제-토큰
```

`.env.claude`에는 추가 설정:

```
SLACK_BOT_TOKEN=xoxb-실제-토큰
SLACK_APP_TOKEN=xapp-실제-토큰
CLAUDE_BIN=/usr/local/bin/claude
HAMA_BASE_DIR=/root
```

### 로컬 실행 시

```bash
export SLACK_BOT_TOKEN=xoxb-실제-토큰
export SLACK_APP_TOKEN=xapp-실제-토큰

# Bot.Claude 추가:
export CLAUDE_BIN=$(which claude)
export HAMA_BASE_DIR=~/bots
```

## 6. 소스 빌드

```bash
make build
```

정상이면 `Build succeeded. 0 Warning(s) 0 Error(s)` 출력.

## 7. 동작 확인

```bash
# Echo 봇 실행 (Ctrl+C로 종료)
make run-shell
```

Slack에서 해당 봇을 채널에 초대하고 `@봇이름 hello`를 보내면 `echo: hello`로 답장이 온다.

## 환경 변수 요약

| 변수 | 필수 | 기본값 | 설명 |
|------|------|--------|------|
| `SLACK_BOT_TOKEN` | 모든 봇 | (없음) | Bot OAuth Token (`xoxb-...`) |
| `SLACK_APP_TOKEN` | 모든 봇 | (없음) | App-Level Token (`xapp-...`) |
| `CLAUDE_BIN` | Bot.Claude | `/Users/ohama/.local/bin/claude` | Claude CLI 바이너리 경로 |
| `HAMA_BASE_DIR` | Bot.Claude | `~/bots` | Claude CLI 기본 작업 디렉토리 |
| `HAMA_CLAUDE_TIMEOUT_SEC` | Bot.Claude | `120` | Claude CLI 타임아웃 (초) |
| `HAMA_MAX_REPLY_CHARS` | Bot.Claude | `3500` | 응답 최대 길이 (자) |
