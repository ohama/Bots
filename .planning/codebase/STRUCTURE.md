# Codebase Structure

**Analysis Date:** 2026-02-20

## Directory Layout

```
/Users/ohama/bots/
├── .claude/                    # Claude Code configuration and GSD system
│   ├── agents/                 # 11 GSD agent definitions (*.md with YAML frontmatter)
│   ├── commands/               # User-facing slash commands
│   │   ├── gsd/                # 28 GSD-specific commands
│   │   └── *.md                # Generic commands (commit, push, release, etc.)
│   ├── skills/                 # Methodology and pattern libraries
│   │   ├── gsd/                # 11 GSD core skills
│   │   └── *.md                # Project-specific skills
│   ├── get-shit-done/          # GSD system core
│   │   ├── config/             # Schema and configuration
│   │   ├── templates/          # Document templates for planning
│   │   ├── references/         # Reference documentation
│   │   ├── workflows/          # Orchestration workflows
│   │   └── VERSION             # Current GSD version
│   ├── hooks/                  # Node.js integration hooks
│   ├── docs/                   # GSD documentation
│   ├── settings.json           # Claude Code settings (hook registration)
│   ├── settings.local.json     # Local overrides
│   └── README.md               # GSD overview
│
├── .planning/                  # Project state (runtime-generated, .gitignored or committed)
│   ├── codebase/               # Codebase analysis documents (7 markdown files)
│   ├── phases/                 # Phase planning and execution
│   │   └── {NN}-{name}/        # Per-phase directory
│   │       ├── {NN}-{MM}-PLAN.md
│   │       ├── {NN}-{MM}-SUMMARY.md
│   │       └── {NN}-VERIFICATION.md
│   ├── research/               # Research documents (from research-phase)
│   ├── todos/                  # Todo tracking
│   ├── debug/                  # Debug sessions
│   ├── quick/                  # Quick/ad-hoc work
│   ├── PROJECT.md              # Project vision and scope
│   ├── ROADMAP.md              # Phase breakdown
│   ├── REQUIREMENTS.md         # Detailed requirements with IDs
│   ├── STATE.md                # Current state, decisions, context
│   └── config.json             # Workflow configuration
│
├── claude/                     # Claude bot implementation (Python)
│   ├── claude_persist.py       # Main bot connecting Slack to `claude` CLI
│   ├── .env                    # Environment variables (SLACK_*_TOKEN, CLAUDE_BIN)
│   └── .env.example            # Example env file
│
├── hama/                       # Hama bot implementation (Python)
│   ├── hama_echo.py            # Simple echo bot (demo)
│   ├── hama_run.py             # Restricted command executor
│   ├── .env                    # Environment variables
│   └── .env.example            # Example env file
│
├── .git/                       # Git repository
├── .venv/                      # Python virtual environment
├── Makefile                    # Build and deployment targets
└── .gitignore                  # Git ignore rules
```

## Directory Purposes

**.claude/ - Claude Code and GSD System:**
- Purpose: All Claude Code integrations, commands, agents, and GSD orchestration system
- Contains: 11 agents, 28 GSD commands, workflows, skills, hooks, documentation
- Key files: `agents/*.md`, `commands/gsd/*.md`, `get-shit-done/workflows/*.md`

**agents/ - Agent Definitions:**
- Purpose: Define autonomous agents with specific roles and responsibilities
- Contains: YAML frontmatter + role + methodology (11 agents total)
- Key agents:
  - `gsd-planner.md` - Creates executable plans with task breakdown
  - `gsd-executor.md` - Executes plans and writes code
  - `gsd-verifier.md` - Validates phase goals achieved
  - `gsd-codebase-mapper.md` - Analyzes codebase structure
  - `gsd-phase-researcher.md` - Researches phase implementation
  - `gsd-debugger.md` - Systematic bug investigation

**commands/gsd/ - GSD Commands:**
- Purpose: User-facing slash commands for GSD workflow
- Contains: 28 markdown files with YAML frontmatter
- Major command families:
  - Project: `new-project.md`, `map-codebase.md`
  - Phase management: `plan-phase.md`, `execute-phase.md`, `research-phase.md`
  - Milestone: `new-milestone.md`, `complete-milestone.md`, `audit-milestone.md`
  - Work tracking: `progress.md`, `pause-work.md`, `resume-work.md`, `quick.md`

**commands/ - Generic Commands:**
- Purpose: General development commands
- Contains: `commit.md`, `push.md`, `release.md`, `howto.md`, `mdbook.md`

**skills/gsd/ - GSD Methodologies:**
- Purpose: Reusable procedures and decision frameworks
- Contains: 11 markdown files with step-by-step approaches
- Examples:
  - `research-methodology.md` - How researchers validate findings
  - `verify-goal-backward.md` - How to verify against phase goals
  - `wave-executor.md` - How to execute parallel task waves
  - `checkpoint-and-state-save.md` - Session recovery

**get-shit-done/ - GSD Core System:**
- `config/` - JSON schemas and model profiles (source of truth for models)
- `templates/` - Document templates for planning, phases, requirements
- `references/` - Reference documentation (formatting, verification patterns)
- `workflows/` - Orchestration workflows (executed by commands)
- `VERSION` - Current GSD version

**hooks/ - Integration Hooks:**
- Purpose: Node.js integration with Claude Code environment
- Contains:
  - `gsd-check-update.js` - SessionStart hook (check for updates)
  - `gsd-statusline.js` - Status bar display
  - `gsd-config.js` - Configuration parsing utility

**.planning/ - Project State:**
- Purpose: Runtime-generated project state, planning, and execution records
- Contains: 7 codebase documents, phase plans, summaries, verification reports
- Key files:
  - `STATE.md` - Current phase, decisions, pending todos
  - `ROADMAP.md` - Phase breakdown with goals
  - `PROJECT.md` - Project vision and scope
  - `REQUIREMENTS.md` - Detailed requirements (REQ-IDs)
  - `config.json` - Workflow settings (model profile, commit behavior)

**phases/ - Phase Execution:**
- Purpose: Per-phase planning and execution records
- Structure: `{NN}-{name}/` directory per phase
- Contains per phase:
  - `{NN}-{MM}-PLAN.md` - Executable task breakdown (N = phase, M = plan number)
  - `{NN}-{MM}-SUMMARY.md` - Execution results and artifacts
  - `{NN}-VERIFICATION.md` - Goal-backward verification report

**codebase/ - Codebase Analysis:**
- Purpose: Structured analysis of existing codebase
- Contains: 7 markdown documents
  - `STACK.md` - Technologies, frameworks, dependencies
  - `ARCHITECTURE.md` - System design and patterns (if brownfield)
  - `STRUCTURE.md` - Directory layout (if brownfield)
  - `CONVENTIONS.md` - Code style and naming patterns
  - `TESTING.md` - Test framework and patterns
  - `INTEGRATIONS.md` - External APIs and services
  - `CONCERNS.md` - Technical debt and known issues

**claude/ - Claude Bot:**
- Purpose: Slack bot that executes `claude` CLI commands
- Contains: `claude_persist.py` (main), `.env` (credentials)
- Functionality: Parses @claudeBot mentions, executes via local claude CLI, returns results

**hama/ - Hama Bot:**
- Purpose: Slack bots for demonstrations and restricted operations
- Contains: `hama_echo.py` (echo bot), `hama_run.py` (command executor)
- Functionality: Simple command execution with allowlist

**Makefile:**
- Purpose: Build, test, and deployment automation
- Contains: Targets for installing, starting, stopping, attaching to bot sessions

## Key File Locations

**Entry Points:**

- `.claude/commands/gsd/new-project.md` - Starts new project/initializes existing
- `.claude/commands/gsd/plan-phase.md` - Creates phase plans
- `.claude/commands/gsd/execute-phase.md` - Executes phase tasks
- `.claude/commands/gsd/map-codebase.md` - Analyzes existing codebase

**Configuration:**

- `.claude/settings.json` - Claude Code hooks and statusline registration
- `.claude/get-shit-done/config/model-profiles.json` - Model allocation (single source of truth)
- `.planning/config.json` - Per-project workflow settings

**Core Logic:**

- `.claude/agents/gsd-planner.md` - Phase planning methodology (500+ lines)
- `.claude/agents/gsd-executor.md` - Task execution methodology
- `.claude/get-shit-done/workflows/map-codebase.md` - Parallel agent orchestration
- `.claude/get-shit-done/workflows/execute-plan.md` - Phase execution workflow

**Testing:**

- No built-in test framework in GSD codebase itself
- Tests are created in user projects during phases (not in /Users/ohama/bots/)

## Naming Conventions

**Files:**

- Command files: `{command-name}.md` (kebab-case, all lowercase)
  - Example: `new-project.md`, `plan-phase.md`, `execute-phase.md`
- Agent files: `gsd-{agent-name}.md` (kebab-case, gsd- prefix)
  - Example: `gsd-planner.md`, `gsd-executor.md`, `gsd-codebase-mapper.md`
- Skill files: `{skill-name}.md` with optional `.skill.md` extension
  - Example: `research-methodology.md`, `verify-goal-backward.md`
- Workflow files: `{workflow-name}.md` (matches orchestrated operation)
  - Example: `map-codebase.md`, `execute-plan.md`, `verify-phase.md`

**Directories:**

- Functional grouping: `.claude/{function}/` (agents, commands, skills, hooks)
- Phase directories: `.planning/phases/{NN}-{name}/` (zero-padded phase number + kebab-case name)
- Phase plans: `{NN}-{MM}-PLAN.md` (NN = phase, MM = plan within phase)
- Phase summaries: `{NN}-{MM}-SUMMARY.md` (matches corresponding PLAN.md)

## Where to Add New Code

**New GSD Command:**
- Primary: Create `.claude/commands/gsd/{command-name}.md`
- Pattern: YAML frontmatter with metadata + `<objective>`, `<process>`, `<success_criteria>` sections
- Reference: `.claude/commands/gsd/new-project.md` (example)

**New Agent:**
- Primary: Create `.claude/agents/gsd-{agent-name}.md`
- Pattern: YAML frontmatter + `<role>`, `<philosophy>`, `<execution_flow>` sections
- Must include: `name` (gsd-*), `description`, `tools`, `spawned_by`, `skills_integration`
- Reference: `.claude/agents/gsd-executor.md` (example)

**New Skill:**
- Primary: Create `.claude/skills/gsd/{skill-name}.md`
- Pattern: Markdown with step-by-step procedures, examples, decision trees
- Reference: `.claude/skills/gsd/research-methodology.md` (example)

**New Workflow:**
- Primary: Create `.claude/get-shit-done/workflows/{workflow-name}.md`
- Pattern: `<purpose>`, `<process>` with `<step>` tags, `<success_criteria>`
- Used by: One or more commands via `<execution_context>` reference
- Reference: `.claude/get-shit-done/workflows/execute-plan.md` (example)

**New Bot (Slack Integration):**
- Primary: Create `{bot-name}/{bot-name}.py` in root
- Pattern: Import slack_bolt App, define event handlers, start SocketModeHandler
- Environment: Add `.env` file with SLACK_BOT_TOKEN, SLACK_APP_TOKEN
- Deployment: Add make targets to Makefile for start/stop/attach
- Reference: `claude/claude_persist.py` or `hama/hama_echo.py` (examples)

**New Utility Commands (non-GSD):**
- Primary: Create `.claude/commands/{command-name}.md`
- Pattern: Same YAML frontmatter + `<process>` as GSD commands
- Examples: `commit.md`, `push.md`, `release.md`, `howto.md`

## Special Directories

**`.claude/get-shit-done/templates/`:**
- Purpose: Document templates for planning and execution
- Generated: No (hand-authored)
- Committed: Yes
- Contents: Templates for PLAN.md, SUMMARY.md, REQUIREMENTS.md, etc.

**`.planning/`:**
- Purpose: Project runtime state and planning artifacts
- Generated: Yes (created by workflows during `/gsd:new-project` and planning)
- Committed: Yes (by default, can be .gitignored via config)
- Note: Can be deleted and regenerated; not precious code (but valuable state)

**`.claude/.gitignore`:**
- Purpose: Prevent committing auto-generated files in .claude
- Committed: Yes
- Contents: Lock files, temporary test directories

**`.venv/`:**
- Purpose: Python virtual environment for bot dependencies
- Generated: Yes (created by `make venv`)
- Committed: No (.gitignored)
- Restored: Run `make install`

**`.claude/get-shit-done/config/`:**
- Purpose: JSON schemas and configuration source of truth
- Generated: No (hand-authored)
- Committed: Yes
- Note: `model-profiles.json` is single source of truth for model allocation

---

*Structure analysis: 2026-02-20*
