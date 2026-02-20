# Bots F# Rewrite

## What This Is

3개의 Slack 봇(echo, run, claude)을 Python에서 F#/.NET 10으로 1:1 포팅한 프로젝트. Slack Socket Mode를 SDK 없이 직접 구현하여, F#의 타입 시스템으로 컴파일 타임 안전성을 확보했다. 각 봇은 별도 프로세스로 Docker Compose를 통해 배포한다.

## Core Value

기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현하여, 런타임 오류를 컴파일 타임에 잡는다.

## Requirements

### Validated

- ✓ Echo 봇: @mention → 메시지 에코 (스레드 답장) — v1.0
- ✓ Run 봇: 화이트리스트 명령어 실행 (pwd, ls, uptime, whoami), 3000자 제한 — v1.0
- ✓ Claude 봇: Claude CLI 호출, 스레드별 UUID5 세션 유지, /cd /pwd 명령, 동시실행 방지 — v1.0
- ✓ Socket Mode: WebSocket 기반 실시간 이벤트 수신, 3초 내 ACK, 자동 재연결 — v1.0
- ✓ Slack API 직접 구현: apps.connections.open, chat.postMessage — v1.0
- ✓ Docker 배포: Alpine 기반 multi-stage 빌드, Docker Compose 통합 실행 — v1.0
- ✓ 프로덕션 안정성: SIGTERM 정상 종료, retry 중복 방지, 구조화 로깅 — v1.0

### Active

(None — v1.0 milestone complete)

### Out of Scope

- 새로운 기능 추가 — 1:1 포팅이 목표
- Slack SDK/라이브러리 사용 — Slack API 직접 구현으로 결정
- HTTP 웹훅 모드 — Socket Mode 유지
- 봇 통합 (3개 → 1개) — 분리 유지로 결정
- Python 봇 삭제 — 포팅 완료 후 별도 결정

## Context

v1.0 shipped (2026-02-20). 801 lines of F# across 8 source files in 4 projects.

Tech stack: F# / .NET 10, System.Net.WebSockets, System.Text.Json, Docker Compose.

Architecture: Slack.Common shared library (Types.fs, Config.fs, Api.fs, SocketEngine.fs) consumed by three independent bot processes (Bot.Hama, Bot.Third, Bot.Claude).

## Constraints

- **Tech stack**: F# / .NET 10 — 타입 안전성이 프로젝트의 핵심 동기
- **No SDK**: Slack API 직접 구현 — WebSocket + REST API 사용
- **1:1 기능 대등**: Python 봇과 동일한 동작 보장
- **배포**: Docker Compose — .NET runtime Alpine 이미지 사용

## Key Decisions

| Decision | Rationale | Outcome |
|----------|-----------|---------|
| F# 선택 | 타입 안전성 확보, 컴파일 타임 오류 검출 | ✓ Good — DU + Option 타입으로 런타임 오류 제거 |
| Slack API 직접 구현 | .NET 공식 Slack SDK 부재, 의존성 최소화 | ✓ Good — 434 LOC로 전체 Socket Mode 구현 |
| 봇 분리 유지 | 독립 배포/재시작 가능, 기존 구조 유지 | ✓ Good — Docker Compose로 독립 관리 |
| Socket Mode 유지 | 아웃바운드 연결만 필요, 공인 IP 불필요 | ✓ Good — NAT 뒤에서도 동작 |
| task {} (not async {}) | .NET BCL interop, AggregateException 회피 | ✓ Good — HttpClient/WebSocket 자연스럽게 호출 |
| SemaphoreSlim(1,1) | WebSocket SendAsync 직렬화 | ✓ Good — 동시 전송 InvalidOperationException 방지 |
| ConcurrentDictionary.TryAdd | 스레드별 세션 가드 | ✓ Good — lock-free 원자적 동시실행 방지 |
| PosixSignalRegistration | .NET 10 SIGTERM 핸들링 | ✓ Good — 깔끔한 종료 (close code 1000) |

---
*Last updated: 2026-02-20 after v1.0 milestone*
