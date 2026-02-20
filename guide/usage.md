# Usage Guide

## 봇 사용법

봇이 동작하려면 Slack 채널에 봇을 초대해야 한다:

```
/invite @봇이름
```

모든 봇은 `@봇이름 메시지` 형태로 호출한다.

## Echo Bot (Bot.Echo)

@mention한 텍스트를 그대로 에코한다. 채널에 직접 답장.

### 사용 예

```
@echo 안녕하세요
→ echo: 안녕하세요

@echo /help
→ (도움말 표시)
```

### 동작

- `<@UXXXXXXX>` 멘션 텍스트 자동 제거
- 채널에 직접 답장 (스레드가 아닌 채널)

## Shell Bot (Bot.Shell)

셸 명령을 실행하고 결과를 반환한다. 채널에 직접 답장.

### 사용 예

```
@shell pwd
→ /Users/ohama/bots

@shell ls -la
→ (파일 목록)

@shell uptime
→ 10:23  up 5 days, 3:42, ...

@shell /help
→ (도움말 표시)
```

### 동작

- 임의의 셸 명령 실행 (`/bin/sh -c`)
- 채널에 직접 답장 (스레드가 아닌 채널)
- 출력이 3000자를 초과하면 잘린다

## Claude Bot (Bot.Claude)

Claude CLI를 호출하여 AI 응답을 생성한다. 스레드별 세션을 유지하여 대화 맥락이 이어진다.

### 기본 사용

```
@claude F#에서 discriminated union이 뭐야?
→ Discriminated union은 F#의 대수적 데이터 타입으로...
```

### 스레드 세션

같은 스레드에서 이어서 대화하면 이전 맥락을 기억한다:

```
# 첫 메시지
@claude Docker란?
→ Docker는 컨테이너 기반 가상화 플랫폼으로...

# 같은 스레드에서 이어서
@claude 그래서 Kubernetes와 어떻게 다른 거야?
→ (이전 Docker 설명 맥락을 기억하며 답변)
```

새 스레드를 시작하면 새 세션으로 시작된다.

### 스레드 자동 응답

봇이 한 번 응답한 스레드에서는 `@claude`를 붙이지 않아도 자동으로 응답한다:

```
# 첫 메시지 — @mention 필요
@claude /cd rollbook
→ cwd: /Users/ohama/bots/rollbook

# 같은 스레드에서 — @mention 불필요
이 프로젝트 구조 설명해줘
→ (자동으로 응답)

README 내용 요약해줘
→ (계속 자동 응답)
```

봇 자신의 메시지에는 반응하지 않는다. 스레드 바깥 채널 메시지에는 반응하지 않는다.

**Slack 앱 설정 필요:**

이 기능을 사용하려면 Slack 앱에 추가 설정이 필요하다:

1. Event Subscriptions → Subscribe to bot events → `message.channels` 추가
2. OAuth & Permissions → Bot Token Scopes → `channels:history` 추가
3. 앱 재설치 (Install to Workspace)

### `/cd` — 작업 디렉토리 변경

Claude CLI가 실행될 작업 디렉토리를 스레드별로 변경:

```
@claude /cd /tmp
→ cwd: /tmp

@claude /cd ~/projects
→ cwd: /Users/ohama/projects

# 상대 경로 지원
@claude /cd rollbook
→ cwd: /Users/ohama/bots/rollbook

# 존재하지 않는 경로
@claude /cd /nonexistent
→ :x: not dir: /nonexistent
```

### `/pwd` — 현재 작업 디렉토리 확인

```
@claude /pwd
→ /Users/ohama/bots
```

`/cd`로 변경하지 않았으면 기본값(`HAMA_BASE_DIR`)을 반환한다.

### 동시 실행 방지

같은 스레드에서 Claude가 처리 중일 때 또 메시지를 보내면:

```
@claude 긴 질문...
→ (처리 중...)

또 다른 질문    # 같은 스레드에서
→ Claude is already processing in this thread. Please wait.
```

다른 스레드에서는 동시에 사용 가능하다.

### 타임아웃

Claude CLI가 120초(기본값) 내에 응답하지 않으면:

```
@claude 매우 복잡한 질문...
→ error: timeout after 120s
```

타임아웃은 `HAMA_CLAUDE_TIMEOUT_SEC` 환경 변수로 조정.

### 응답 길이 제한

응답이 3500자(기본값)를 초과하면 잘리고 `...(truncated)` 표시.

제한은 `HAMA_MAX_REPLY_CHARS` 환경 변수로 조정.

### 빈 입력

```
@claude
→ 메시지를 입력해주세요.
```

## 공통 동작

### Retry 처리

Slack이 이벤트를 재전송하면(`retry_attempt > 0`) ACK만 보내고 핸들러를 실행하지 않는다. 중복 답장 없음.

### 로그

모든 봇은 stdout에 로그를 출력한다:

```
[SocketEngine] event=connected num_connections=1
[SocketEngine] event=ack_sent envelope_id=abc123
[Bot.Claude] recv channel=C123 user=U456 text=hello
[Bot.Shell] recv channel=C123 user=U456 cmd=pwd
```

`make logs-claude`, `make logs-shell`, `make logs-echo`로 확인.

## 트러블슈팅

### 봇이 응답하지 않음

1. 봇이 실행 중인지 확인: `make status`
2. 로그 확인: `make logs-claude` (또는 `logs-shell`, `logs-echo`)
3. `event=connected` 로그가 있는지 확인
4. Slack에서 봇이 채널에 초대되었는지 확인

### `event=connect_failed`

- `SLACK_APP_TOKEN`이 올바른지 확인 (xapp-... 형식)
- App-Level Token에 `connections:write` scope가 있는지 확인
- Socket Mode가 활성화되었는지 확인

### Claude 봇 `error: timeout after 120s`

- Claude CLI가 설치/인증되었는지 확인
- 복잡한 프롬프트는 타임아웃 초과할 수 있음 → `HAMA_CLAUDE_TIMEOUT_SEC` 증가

### 스레드 자동 응답이 동작하지 않음

- Slack 앱에 `message.channels` 이벤트가 등록되어 있는지 확인
- Bot Token에 `channels:history` scope가 있는지 확인
- 앱 재설치 했는지 확인
- 봇이 해당 스레드에서 한 번이라도 응답한 적이 있는지 확인 (첫 메시지는 `@mention` 필요)
