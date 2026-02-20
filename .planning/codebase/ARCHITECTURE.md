# Architecture

**Analysis Date:** 2026-02-20

## Pattern Overview

**Overall:** Multi-layer system architecture with orchestrated CLI command execution and Slack bot integration

**Key Characteristics:**
- Agent-oriented orchestration (11 specialized agents managing phases)
- Workflow-driven task execution (declarative YAML workflows with execution rules)
- Direct document generation (agents write output directly, minimal context transfer)
- Configuration-driven model allocation (model profiles in `.claude/get-shit-done/config/`)
- State-based project progression (STATE.md tracking current position in roadmap)

## Layers

**CLI Entry Points:**
- Purpose: Accept user commands via `/gsd:*` prefix, dispatch to appropriate workflows
- Location: `.claude/commands/gsd/` (28 GSD commands) and `.claude/commands/` (generic commands)
- Contains: Markdown files with command definitions, YAML frontmatter metadata
- Depends on: Hooks (gsd-check-update.js), settings.json for registration
- Used by: Claude Code slash command handler, user interaction

**Orchestrator Layer:**
- Purpose: Coordinate workflow execution, spawn agents, manage state transitions
- Location: `.claude/get-shit-done/workflows/` (workflow definitions)
- Contains: Workflow YAML/markdown with step-by-step orchestration logic
- Depends on: Agent definitions, skills, configuration
- Used by: Commands (each command references a workflow)
- Key workflows: `map-codebase.md`, `execute-plan.md`, `verify-phase.md`

**Agent Layer:**
- Purpose: Autonomous task execution (planner creates plans, executor runs them, verifier checks goals)
- Location: `.claude/agents/` (11 agent definitions with YAML frontmatter)
- Contains: Role descriptions, tool availability declarations, skill integrations
- Agent types:
  - Decision-makers: `gsd-planner`, `gsd-roadmapper` (high reasoning)
  - Implementers: `gsd-executor` (follows PLAN.md instructions)
  - Verifiers: `gsd-verifier`, `gsd-plan-checker` (goal-backward validation)
  - Researchers: `gsd-phase-researcher`, `gsd-project-researcher` (domain exploration)
- Depends on: Skills, codebase documents, project STATE.md
- Used by: Workflows (spawned via Task tool with subagent_type)

**Skill Layer:**
- Purpose: Reusable methodology and pattern libraries for agents
- Location: `.claude/skills/gsd/` (11 GSD skills) and `.claude/skills/` (project skills)
- Contains: Markdown with step-by-step procedures, decision frameworks
- Key skills:
  - `research-methodology.md` - How to validate research findings
  - `verify-goal-backward.md` - How to verify against phase goals
  - `checkpoint-and-state-save.md` - Session recovery protocol
  - `wave-executor.md` - Parallel task execution logic
- Used by: Agents via `skills_integration` field in agent YAML

**Configuration Layer:**
- Purpose: Define system-wide behavior, model allocation, schema validation
- Location: `.claude/get-shit-done/config/`
- Contains:
  - `model-profiles.json` - Single source of truth for model assignments (quality/balanced/budget)
  - `agent-schema.json` - JSON Schema for agent YAML frontmatter
  - `project-config-schema.json` - JSON Schema for `.planning/config.json`
- Depends on: Nothing (pure configuration)
- Used by: Workflows (resolve-model-profile skill), validation

**Project State Layer:**
- Purpose: Track execution state, decisions, pending work
- Location: `.planning/` (runtime-generated)
- Contains:
  - `STATE.md` - Current phase, accumulated decisions, blockers
  - `ROADMAP.md` - Phase breakdown with goals and plans
  - `PROJECT.md` - Vision and requirements
  - `REQUIREMENTS.md` - Detailed requirements (REQ-IDs)
  - `config.json` - Workflow configuration
- Depends on: Nothing (user writes or system generates)
- Used by: Every agent/workflow (provides context)

**Codebase Analysis Layer:**
- Purpose: Document existing codebase patterns for future planning/execution
- Location: `.planning/codebase/` (7 documents written by mapper agents)
- Contains:
  - `STACK.md` - Technologies, languages, frameworks
  - `ARCHITECTURE.md` - Existing system design (if project is brownfield)
  - `STRUCTURE.md` - Directory layout, file locations
  - `CONVENTIONS.md` - Code patterns, naming conventions
  - `TESTING.md` - Test framework and patterns
  - `INTEGRATIONS.md` - External APIs and services
  - `CONCERNS.md` - Technical debt and known issues
- Depends on: Nothing (read-only analysis)
- Used by: `gsd-planner` when creating plans (loads relevant docs based on phase keywords)

**Hook Layer:**
- Purpose: Runtime integration with Claude Code environment
- Location: `.claude/hooks/`
- Contains: Node.js scripts for session startup, status display
- Key hooks:
  - `gsd-check-update.js` - Runs on SessionStart to check for GSD updates
  - `gsd-statusline.js` - Provides status bar information
  - `gsd-config.js` - Utility for parsing configuration
- Used by: Claude Code settings.json (SessionStart and statusLine hooks)

**Slack Bot Layer:**
- Purpose: External integration for command execution via Slack
- Location: `/Users/ohama/bots/` root level
- Contains:
  - `claude/claude_persist.py` - Integrates Slack with `claude` CLI, manages session persistence
  - `hama/hama_echo.py` - Simple echo bot (demonstration)
  - `hama/hama_run.py` - Restricted command execution bot
  - Makefile - Build and deployment
- Depends on: `slack_bolt` Python SDK, env vars for authentication
- Used by: External users via @claudeBot and @hamaBot mentions

## Data Flow

**Phase Planning & Execution:**

1. User invokes `/gsd:plan-phase {phase-name}`
2. Orchestrator (`plan-phase.md` workflow) reads STATE.md, loads ROADMAP.md
3. Orchestrator spawns `gsd-planner` agent with phase context + codebase docs
4. Planner decomposes phase into tasks, builds dependency graph, derives must_haves
5. Planner writes PLAN.md files to `.planning/phases/{phase}/`
6. User reviews plans, invokes `/gsd:execute-phase {phase}`
7. Orchestrator reads PLAN.md files, groups by wave number
8. Orchestrator spawns `gsd-executor` agents (one per wave, parallel execution)
9. Executor reads PLAN.md, runs tasks in sequence, creates SUMMARY.md
10. User invokes `/gsd:verify-work` or orchestrator auto-spawns `gsd-verifier`
11. Verifier reads PLAN.md + SUMMARY.md, validates must_haves (goal-backward)
12. Verifier writes VERIFICATION.md with pass/fail status

**State Management:**

- STATE.md updated after each phase (current position, decisions made, pending todos)
- ROADMAP.md updated as phases are planned (placeholders → actual plan counts)
- SUMMARY.md files serve as immutable phase outputs (inputs to next phase planning)
- Dependency graph implicit in PLAN.md `depends_on` array (no central dependency tracker)

**Error Handling & Recovery:**

- `gsd-debugger` agent investigates failures (systematic approach)
- `gsd-plan-checker` validates plans before execution (prevents wasted effort)
- Checkpoint-recovery via `checkpoint-and-state-save` skill (resumes from failures)
- Phase-level verification (`VERIFICATION.md`) gates progress
- Gap-closure mode (`/gsd:plan-phase --gaps`) creates plans to fix verification failures

## Key Abstractions

**Agent:**
- Purpose: Autonomous Claude execution unit with specific role and tool access
- Examples: `gsd-planner.md`, `gsd-executor.md`, `gsd-verifier.md`
- Pattern: YAML frontmatter + role description + detailed methodology
- Spawned by: Workflows via Task tool with `subagent_type="gsd-{name}"`

**Workflow:**
- Purpose: Orchestration script defining step-by-step process for a major operation
- Examples: `map-codebase.md`, `execute-plan.md`, `verify-phase.md`
- Pattern: Step-by-step markdown with `<step>` tags, explicit agent spawning, decision logic
- Invoked by: Commands (each command references a workflow)

**Skill:**
- Purpose: Reusable methodology or pattern that agents can apply
- Examples: `research-methodology.md`, `verify-goal-backward.md`, `wave-executor.md`
- Pattern: Markdown with procedures, examples, decision trees
- Applied by: Agents via `<skills_reference>` sections in agent markdown

**Plan (PLAN.md):**
- Purpose: Executable task breakdown with dependency graph and success criteria
- Location: `.planning/phases/{phase}/{phase}-{N}-PLAN.md`
- Structure: YAML frontmatter (phase, plan, wave, depends_on, files_modified, autonomous) + XML tasks
- Used by: `gsd-executor` (executes tasks), `gsd-verifier` (validates against must_haves)

**Command:**
- Purpose: User-facing slash command that triggers workflows
- Examples: `/gsd:map-codebase`, `/gsd:plan-phase`, `/gsd:execute-phase`
- Pattern: Markdown with YAML frontmatter (name, description), references workflow
- Registered in: Claude Code settings.json

## Entry Points

**User Commands (/gsd:**):**
- Location: `.claude/commands/gsd/` (28 commands)
- Typical flow: User types `/gsd:new-project` → reads command definition → spawns workflow
- Examples: `new-project.md`, `plan-phase.md`, `execute-phase.md`, `map-codebase.md`

**Slack Bot Mentions:**
- Location: `claude/claude_persist.py`, `hama/` scripts
- Triggers: `@claudeBot <message>` or `@hamaBot <command>`
- Responsibilities:
  - Parse Slack message
  - Execute via local `claude` CLI (claudeBot) or restricted command set (hamaBot)
  - Return results to Slack channel

**Makefile Targets:**
- Location: `/Users/ohama/bots/Makefile`
- Targets: `make start-hama`, `make start-claude`, `make run-*`, `make attach-*`
- Responsibility: Manage tmux sessions for bot processes

## Error Handling

**Strategy:** Multi-layer verification with goal-backward validation

**Patterns:**
- Phase-level verification: `gsd-verifier` loads PLAN.md must_haves, checks if SUMMARY.md proves them
- Gap closure: If verification fails, `/gsd:plan-phase --gaps` creates plans to close specific gaps
- Plan validation: `gsd-plan-checker` reviews plans before execution (dimension checks)
- Checkpoint recovery: Tasks can pause with `type="checkpoint:human-verify"` for manual verification
- Debug mode: `/gsd:debug` spawns `gsd-debugger` for systematic troubleshooting

## Cross-Cutting Concerns

**Logging:** None explicit in codebase; reliance on Claude Code built-in logging + stdout capture

**Validation:** JSON Schema for agent/command definitions (`agent-schema.json`), configuration validation in workflows

**Authentication:**
- Slack bots: Environment variables `SLACK_BOT_TOKEN`, `SLACK_APP_TOKEN`
- Claude CLI: Uses Claude Code session authentication (no explicit token needed in Python bots)
- API keys: Managed via env vars (externalized, not in code)

**State Persistence:** File-based (STATE.md, PLAN.md files, SUMMARY.md outputs) persisted in `.planning/` directory, committed to git

**Model Allocation:** Centralized in `model-profiles.json` with three profiles (quality, balanced, budget), resolved at workflow runtime

---

*Architecture analysis: 2026-02-20*
