# Requirements: Bots F# Rewrite

**Defined:** 2026-02-20
**Core Value:** 기존 Python 봇과 동일한 기능을 F#으로 타입 안전하게 구현

## v1 Requirements

### Socket Mode Protocol

- [x] **SOCK-01**: apps.connections.open 호출로 WebSocket URL 획득
- [x] **SOCK-02**: WebSocket 연결 수립 및 hello 메시지 파싱/검증
- [x] **SOCK-03**: Envelope 수신 루프 — 이벤트 수신 후 3초 내 ACK 전송 (핸들러 실행 전)
- [x] **SOCK-04**: app_mention 이벤트 추출 및 봇 멘션 텍스트 제거
- [x] **SOCK-05**: chat.postMessage로 스레드 답장 (thread_ts 파라미터)
- [x] **SOCK-06**: Disconnect 메시지 감지 시 새 URL 획득 후 재연결
- [x] **SOCK-07**: retry_attempt > 0 이벤트 무시 (중복 실행 방지)
- [x] **SOCK-08**: WebSocket SendAsync 직렬화 (동시 전송 방지)

### Shared Library

- [x] **SLIB-01**: Slack 메시지 타입을 F# discriminated union으로 모델링
- [x] **SLIB-02**: 환경 변수 기반 설정 로딩 (SLACK_BOT_TOKEN, SLACK_APP_TOKEN 등)
- [x] **SLIB-03**: task {} 기반 비동기 패턴 (async {} 아닌 .NET interop용)
- [x] **SLIB-04**: Bots.sln 솔루션 — Slack.Common 라이브러리 + 3개 콘솔 앱 프로젝트 구조

### Echo Bot

- [x] **ECHO-01**: @mention 수신 시 메시지 에코 (스레드 답장)
- [x] **ECHO-02**: 독립 실행 파일로 빌드 및 실행

### Run Bot

- [x] **RUN-01**: 화이트리스트 명령어 실행 (pwd, ls, uptime, whoami)
- [x] **RUN-02**: 허용되지 않은 명령어 거부 메시지 응답
- [x] **RUN-03**: 명령어 출력 3000자 제한 (truncation)
- [x] **RUN-04**: 독립 실행 파일로 빌드 및 실행

### Claude Bot

- [x] **CLDE-01**: Claude CLI subprocess 호출 (-p 플래그, --session-id)
- [x] **CLDE-02**: 스레드별 세션 ID 생성 (UUID5 기반)
- [x] **CLDE-03**: /cd 명령으로 스레드별 작업 디렉토리 변경
- [x] **CLDE-04**: /pwd 명령으로 현재 작업 디렉토리 표시
- [x] **CLDE-05**: 스레드별 동시 실행 방지 (ConcurrentDictionary 세션 가드)
- [x] **CLDE-06**: Claude CLI 타임아웃 처리 (기본 120초)
- [x] **CLDE-07**: 응답 길이 제한 (기본 3500자, truncation)
- [x] **CLDE-08**: stdout/stderr 동시 읽기 (파이프 버퍼 교착 방지)
- [x] **CLDE-09**: 독립 실행 파일로 빌드 및 실행

### Infrastructure

- [ ] **INFR-01**: Alpine 기반 .NET 런타임 Docker 이미지 (multi-stage 빌드)
- [ ] **INFR-02**: Docker Compose로 3개 봇 통합 실행
- [ ] **INFR-03**: SIGTERM 시 WebSocket 정상 종료 (close code 1000)
- [ ] **INFR-04**: 연결/ACK/에러 이벤트 구조화 stdout 로깅

## v2 Requirements

### Operational

- **OPS-01**: Envelope ID 기반 중복 제거 캐시
- **OPS-02**: 연결 수명 80% 도달 시 사전 재연결
- **OPS-03**: Rate limit (429) 응답 처리 및 재시도

## Out of Scope

| Feature | Reason |
|---------|--------|
| Slack SDK/라이브러리 사용 | 직접 구현으로 결정 — 의존성 최소화 |
| HTTP 웹훅 모드 | Socket Mode 유지 — 공인 IP 불필요 |
| Slash command / Interactive components | 현재 봇 미사용 |
| 봇 통합 (3개 → 1개) | 분리 유지로 결정 — 독립 배포 |
| 새 기능 추가 | 1:1 포팅이 목표 |
| 멀티 워크스페이스 지원 | 단일 워크스페이스 운영 |
| Python 봇 삭제 | 포팅 완료 후 별도 결정 |

## Traceability

| Requirement | Phase | Status |
|-------------|-------|--------|
| SOCK-01 | Phase 1 | Complete |
| SOCK-02 | Phase 1 | Complete |
| SOCK-03 | Phase 1 | Complete |
| SOCK-04 | Phase 1 | Complete |
| SOCK-05 | Phase 1 | Complete |
| SOCK-06 | Phase 1 | Complete |
| SOCK-07 | Phase 1 | Complete |
| SOCK-08 | Phase 1 | Complete |
| SLIB-01 | Phase 1 | Complete |
| SLIB-02 | Phase 1 | Complete |
| SLIB-03 | Phase 1 | Complete |
| SLIB-04 | Phase 1 | Complete |
| ECHO-01 | Phase 2 | Complete |
| ECHO-02 | Phase 2 | Complete |
| RUN-01 | Phase 3 | Complete |
| RUN-02 | Phase 3 | Complete |
| RUN-03 | Phase 3 | Complete |
| RUN-04 | Phase 3 | Complete |
| CLDE-01 | Phase 4 | Complete |
| CLDE-02 | Phase 4 | Complete |
| CLDE-03 | Phase 4 | Complete |
| CLDE-04 | Phase 4 | Complete |
| CLDE-05 | Phase 4 | Complete |
| CLDE-06 | Phase 4 | Complete |
| CLDE-07 | Phase 4 | Complete |
| CLDE-08 | Phase 4 | Complete |
| CLDE-09 | Phase 4 | Complete |
| INFR-01 | Phase 5 | Pending |
| INFR-02 | Phase 5 | Pending |
| INFR-03 | Phase 5 | Pending |
| INFR-04 | Phase 5 | Pending |

**Coverage:**
- v1 requirements: 31 total
- Mapped to phases: 31
- Unmapped: 0

---
*Requirements defined: 2026-02-20*
*Last updated: 2026-02-20 — Phase 4 requirements (27/31) marked Complete*
