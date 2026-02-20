# Usage Guide

## 봇 사용법

봇이 동작하려면 Slack 채널에 봇을 초대해야 한다:

```
/invite @봇이름
```

모든 봇은 `@봇이름 메시지` 형태로 호출한다. 답변은 항상 스레드로 온다.

## Echo Bot (Bot.Hama)

@mention한 텍스트를 그대로 에코한다.

### 사용 예

```
@echo-bot 안녕하세요
→ echo: 안녕하세요

@echo-bot hello world
→ echo: hello world
```

### 동작

- `<@UXXXXXXX>` 멘션 텍스트 자동 제거
- 원본 메시지의 스레드에 `echo: <텍스트>` 답장
- 스레드 안에서 멘션하면 같은 스레드에 답장

## Run Bot (Bot.Third)

화이트리스트에 등록된 시스템 명령어를 실행하고 결과를 반환한다.

### 허용된 명령어

| 명령어 | 설명 |
|--------|------|
| `pwd` | 현재 작업 디렉토리 |
| `ls` | 파일 목록 |
| `uptime` | 시스템 가동 시간 |
| `whoami` | 현재 사용자 |

### 사용 예

```
@run-bot run pwd
→ /app

@run-bot run uptime
→ 10:23  up 5 days, 3:42, 1 user, load averages: 1.23 0.98 0.87

@run-bot run ls
→ Bot.Third.dll
  Bot.Third.deps.json
  ...
```

### 문법

반드시 `run` 접두사를 붙여야 한다:

```
@run-bot run <명령어>
```

### 에러 케이스

```
# run 접두사 누락
@run-bot pwd
→ usage: @run-bot run <cmd>

# 허용되지 않은 명령어
@run-bot run rm -rf /
→ not allowed: rm

# 존재하지 않는 명령어
@run-bot run xyz
→ not allowed: xyz
```

### 출력 제한

명령어 출력이 3000자를 초과하면 잘린다.

## Claude Bot (Bot.Claude)

Claude CLI를 호출하여 AI 응답을 생성한다. 스레드별 세션을 유지하여 대화 맥락이 이어진다.

### 기본 사용

```
@claude-bot F#에서 discriminated union이 뭐야?
→ Discriminated union은 F#의 대수적 데이터 타입으로...
```

### 스레드 세션

같은 스레드에서 이어서 대화하면 이전 맥락을 기억한다:

```
# 첫 메시지
@claude-bot Docker란?
→ Docker는 컨테이너 기반 가상화 플랫폼으로...

# 같은 스레드에서 이어서
@claude-bot 그래서 Kubernetes와 어떻게 다른 거야?
→ (이전 Docker 설명 맥락을 기억하며 답변)
```

새 스레드를 시작하면 새 세션으로 시작된다.

### `/cd` — 작업 디렉토리 변경

Claude CLI가 실행될 작업 디렉토리를 스레드별로 변경:

```
@claude-bot /cd /tmp
→ cwd: /tmp

@claude-bot /cd ~/projects
→ cwd: /Users/ohama/projects

# 존재하지 않는 경로
@claude-bot /cd /nonexistent
→ :x: not dir: /nonexistent
```

### `/pwd` — 현재 작업 디렉토리 확인

```
@claude-bot /pwd
→ /Users/ohama/bots
```

`/cd`로 변경하지 않았으면 기본값(`HAMA_BASE_DIR`)을 반환한다.

### 동시 실행 방지

같은 스레드에서 Claude가 처리 중일 때 또 멘션하면:

```
@claude-bot 긴 질문...
→ (처리 중...)

@claude-bot 또 다른 질문    # 같은 스레드에서
→ Claude is already processing in this thread. Please wait.
```

다른 스레드에서는 동시에 사용 가능하다.

### 타임아웃

Claude CLI가 120초(기본값) 내에 응답하지 않으면:

```
@claude-bot 매우 복잡한 질문...
→ error: timeout after 120s
```

타임아웃은 `HAMA_CLAUDE_TIMEOUT_SEC` 환경 변수로 조정.

### 응답 길이 제한

응답이 3500자(기본값)를 초과하면 잘리고 `...(truncated)` 표시:

```
@claude-bot 긴 코드를 작성해줘
→ ```
  (코드 내용...)
  ...(truncated)
  ```
```

제한은 `HAMA_MAX_REPLY_CHARS` 환경 변수로 조정.

### 빈 입력

```
@claude-bot
→ 메시지를 입력해주세요.
```

## 공통 동작

### 스레드 답장

모든 봇은 원본 메시지의 스레드에 답장한다. 채널에 직접 쓰지 않는다.

### Retry 처리

Slack이 이벤트를 재전송하면(`retry_attempt > 0`) ACK만 보내고 핸들러를 실행하지 않는다. 따라서 중복 답장이 발생하지 않는다.

### 구조화 로그

모든 봇은 stdout에 `event=xxx key=value` 형식 로그를 출력한다:

```
[SocketEngine] event=connected num_connections=1
[SocketEngine] event=ack_sent envelope_id=abc123
[SocketEngine] event=retry_suppressed envelope_id=def456
```

`docker compose logs`로 확인 가능.

## 트러블슈팅

### 봇이 응답하지 않음

1. 봇이 실행 중인지 확인: `make ps`
2. 로그 확인: `make logs`
3. `event=connected` 로그가 있는지 확인
4. Slack에서 봇이 채널에 초대되었는지 확인

### `event=connect_failed`

- `SLACK_APP_TOKEN`이 올바른지 확인 (xapp-... 형식)
- App-Level Token에 `connections:write` scope가 있는지 확인
- Socket Mode가 활성화되었는지 확인

### Claude 봇 `error: timeout after 120s`

- Claude CLI가 설치/인증되었는지 확인
- 복잡한 프롬프트는 타임아웃 초과할 수 있음 → `HAMA_CLAUDE_TIMEOUT_SEC` 증가
- 컨테이너 내에서 Claude CLI 바이너리 접근 가능한지 확인

### `not allowed: <명령어>`

Run 봇의 화이트리스트: `pwd`, `ls`, `uptime`, `whoami` 만 허용. 다른 명령어는 의도적으로 차단됨.
