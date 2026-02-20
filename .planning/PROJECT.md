# Bots F# Rewrite

## What This Is

3개의 Slack 봇(echo, run, claude)을 Python에서 F#으로 1:1 포팅하는 프로젝트. 기능은 그대로 유지하면서 F#의 타입 시스템으로 컴파일 타임 안전성을 확보한다. 각 봇은 별도 실행 파일로 유지하고 Docker로 배포한다.

## Core Value

기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현하여, 런타임 오류를 컴파일 타임에 잡는다.

## Requirements

### Validated

- ✓ Echo 봇: @mention → 메시지 에코 — existing (hama_echo.py)
- ✓ Run 봇: 화이트리스트 명령어 실행 (pwd, ls, uptime, whoami) — existing (hama_run.py)
- ✓ Claude 봇: Claude CLI 호출, 스레드별 세션 유지, /cd /pwd 명령 — existing (claude_persist.py)
- ✓ Socket Mode: WebSocket 기반 실시간 이벤트 수신 — existing (all bots)
- ✓ Docker 배포 — existing

### Active

- [ ] F# echo 봇: app_mention 이벤트 수신 → 에코 응답
- [ ] F# run 봇: 화이트리스트 명령어 실행, 출력 3000자 제한
- [ ] F# claude 봇: Claude CLI subprocess 호출, 스레드별 세션 ID, /cd /pwd 지원
- [ ] Slack Socket Mode 직접 구현 (WebSocket + REST API, SDK 없이)
- [ ] 스레드별 동시 실행 방지 (세션 가드)
- [ ] Slack retry 이벤트 무시 (중복 방지)
- [ ] 응답 길이 제한 (truncation)
- [ ] 타임아웃 처리 (Claude CLI 호출)
- [ ] 환경 변수 기반 설정 (SLACK_BOT_TOKEN, SLACK_APP_TOKEN, CLAUDE_BIN 등)
- [ ] Docker 빌드 및 실행 (.NET 런타임 기반)

### Out of Scope

- 새로운 기능 추가 — 1:1 포팅이 목표
- Slack SDK/라이브러리 사용 — Slack API 직접 구현으로 결정
- HTTP 웹훅 모드 — Socket Mode 유지
- 봇 통합 (3개 → 1개) — 분리 유지로 결정
- Python 봇 삭제 — 포팅 완료 후 별도 결정

## Context

- 현재 Python 3.9 + slack_bolt + Socket Mode로 동작 중
- Docker 컨테이너로 배포
- Makefile로 tmux 세션 관리 (로컬 개발용)
- 환경 변수는 각 봇 디렉토리의 .env 파일로 관리
- Claude CLI 바이너리는 호스트에 설치 필요 (/Users/ohama/.local/bin/claude)
- Slack Socket Mode는 WebSocket으로 Slack에서 이벤트를 수신하는 방식 (아웃바운드 연결만 필요)

## Constraints

- **Tech stack**: F# / .NET — 타입 안전성이 프로젝트의 핵심 동기
- **No SDK**: Slack API 직접 구현 — WebSocket + REST API 사용
- **1:1 기능 대등**: Python 봇과 동일한 동작 보장
- **배포**: Docker 컨테이너 — .NET 런타임 이미지 사용

## Key Decisions

| Decision | Rationale | Outcome |
|----------|-----------|---------|
| F# 선택 | 타입 안전성 확보, 컴파일 타임 오류 검출 | — Pending |
| Slack API 직접 구현 | .NET 공식 Slack SDK 부재, 의존성 최소화 | — Pending |
| 봇 분리 유지 | 독립 배포/재시작 가능, 기존 구조 유지 | — Pending |
| Socket Mode 유지 | 아웃바운드 연결만 필요, 공인 IP 불필요 | — Pending |

---
*Last updated: 2026-02-20 after initialization*
