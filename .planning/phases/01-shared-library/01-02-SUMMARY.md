---
phase: 01-shared-library
plan: "02"
subsystem: infra
tags: [fsharp, dotnet, slack, socket-mode, discriminated-union, json, system-text-json]

requires:
  - phase: 01-01
    provides: "Slack.Common fsproj with Library.fs compile entry — scaffold for inserting Config.fs and Types.fs"

provides:
  - "Config.fs — SlackConfig record and Config.load() env-var loader with fail-fast semantics"
  - "Types.fs — SlackEnvelope DU (Hello | EventsApi | Disconnect), EventsApiEnvelope with retry_attempt as int option, AppMentionEvent record, parseEnvelope and parseEvent functions"
  - "Slack.Common.fsproj with compile order: Config.fs -> Types.fs -> Library.fs"

affects:
  - 01-03-PLAN
  - 01-04-PLAN
  - all bot projects (Bot.Hama, Bot.Claude, Bot.Third reference Slack.Common)

tech-stack:
  added: []
  patterns:
    - "Fail-fast env-var loading: Config.load() raises InvalidOperationException immediately at startup if any required var is missing or empty"
    - "Manual JsonDocument dispatch on top-level 'type' field — no reflection-based deserializer for the outer envelope"
    - "JsonElement.Clone() pattern: clone payload element before JsonDocument disposal to avoid ObjectDisposedException"
    - "int option for retry_attempt: absent on first delivery (None), present on Slack retries (Some n)"
    - "[<RequireQualifiedAccess>] on DUs to prevent unqualified case name collision"

key-files:
  created:
    - "src/Slack.Common/Config.fs"
    - "src/Slack.Common/Types.fs"
  modified:
    - "src/Slack.Common/Slack.Common.fsproj"

key-decisions:
  - "Used System.Text.Json.JsonDocument directly for envelope parsing — no FSharp.SystemTextJson yet (reserved for Api.fs where F# record serialization needs option field handling)"
  - "EventsApiPayload.event stored as JsonElement in EventsApiEnvelope.payload — deferred parsing after ACK avoids blocking Slack's 3-second deadline"
  - "parseEvent is a separate function from parseEnvelope — ACK can be sent before parsing the inner event"

patterns-established:
  - "Deferred JSON parsing: outer envelope parsed first for ACK envelope_id, inner event parsed separately via parseEvent after ACK"
  - "OtherEvent case: unknown Slack event types fall through gracefully without exceptions"

duration: 1min
completed: 2026-02-20
---

# Phase 1 Plan 02: Config and Types Summary

**SlackConfig env-var loader and SlackEnvelope DU with manual JsonDocument dispatch — foundational types and config contract for all Slack.Common modules and bot projects**

## Performance

- **Duration:** ~1 min
- **Started:** 2026-02-20T01:34:58Z
- **Completed:** 2026-02-20T01:36:18Z
- **Tasks:** 2
- **Files modified:** 3 (2 created, 1 modified)

## Accomplishments
- Created Config.fs with SlackConfig record (BotToken, AppToken) and Config.load() that fails fast on missing/empty env vars
- Created Types.fs with full Socket Mode envelope model: SlackEnvelope DU, EventsApiEnvelope (retry_attempt as int option), AppMentionEvent, parseEnvelope (JsonDocument dispatch), parseEvent
- Updated Slack.Common.fsproj compile order: Config.fs -> Types.fs -> Library.fs
- `dotnet build Bots.sln` passes: 4 projects, 0 warnings, 0 errors

## Task Commits

Each task was committed atomically:

1. **Task 1: Create Config.fs — env-var loader with fail-fast on missing vars** - `0fa794a` (feat)
2. **Task 2: Create Types.fs — Slack message DUs and parseEnvelope dispatcher** - `3c0fac8` (feat)

**Plan metadata:** (docs commit follows)

## Files Created/Modified
- `src/Slack.Common/Config.fs` — SlackConfig record; Config.load() raises InvalidOperationException on missing/empty SLACK_BOT_TOKEN or SLACK_APP_TOKEN
- `src/Slack.Common/Types.fs` — HelloPayload, AppMentionEvent, SlackEvent DU, EventsApiPayload, EventsApiEnvelope, DisconnectPayload, SlackEnvelope DU, parseEnvelope, parseEvent
- `src/Slack.Common/Slack.Common.fsproj` — compile order updated: Config.fs -> Types.fs -> Library.fs

## Decisions Made
- Used `System.Text.Json.JsonDocument` directly for envelope parsing rather than adding `FSharp.SystemTextJson` here. FSharp.SystemTextJson will only be needed in Api.fs (for serializing F# records with option fields in chat.postMessage payloads).
- Stored `payload` as `JsonElement` (cloned) inside `EventsApiEnvelope` so the outer envelope ACK can be sent before the inner event is processed — avoids blocking the 3-second Slack ACK deadline.
- `parseEvent` is a separate function from `parseEnvelope` so callers can ACK first, then parse the event.

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered
None.

## User Setup Required
None - no external service configuration required.

## Next Phase Readiness
- Config.fs and Types.fs are the foundational contracts required by 01-03-PLAN (Api.fs) and 01-04-PLAN (SocketEngine.fs)
- Api.fs will need `FSharp.SystemTextJson` for serializing F# records with option fields — add it via `dotnet add package FSharp.SystemTextJson` in that plan
- No blockers for next plan

---
*Phase: 01-shared-library*
*Completed: 2026-02-20*
