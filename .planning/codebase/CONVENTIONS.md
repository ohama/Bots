# Coding Conventions

**Analysis Date:** 2026-02-20

## Naming Patterns

**Files:**
- Python files: `snake_case.py` - e.g., `claude_persist.py`, `hama_echo.py`, `hama_run.py`
- JavaScript files: `kebab-case.js` - e.g., `gsd-logger.js`, `gsd-check-update.js`, `gsd-statusline.js`
- Directories: `snake_case` - e.g., `claude/`, `hama/`

**Functions:**
- Python: `snake_case` - e.g., `clip()`, `tkey()`, `sid()`, `handle()`, `formatEntry()`
- JavaScript: `camelCase` - e.g., `ensureLogDir()`, `rotateLogIfNeeded()`, `formatEntry()`, `writeLog()`, `shortenModelName()`

**Variables:**
- Python: `snake_case` - e.g., `CLAUDE_BIN`, `TIMEOUT_SEC`, `MAX_REPLY_CHARS`, `BASE_DIR`, `THREAD_DIRS`, `SESSION_RUNNING`
- JavaScript: `camelCase` for local/parameters, `CONSTANT_CASE` for module-level constants - e.g., `LOG_DIR`, `LOG_FILE`, `MAX_LOG_SIZE`, `API_TIMEOUT_MS`

**Constants:**
- Both languages: `CONSTANT_CASE` for module-level configuration - e.g., `CLAUDE_BIN`, `TIMEOUT_SEC`, `MAX_REPLY_CHARS` (Python), `LOG_DIR`, `LOG_FILE` (JavaScript)

**Types/Classes:**
- Python: Not heavily used; functions are the primary abstraction
- JavaScript: Object literals preferred for configuration/settings

## Code Style

**Formatting:**
- Python: PEP 8 style observed - 2-4 space indentation (typically 4), 98 character line limit
- JavaScript: 2-space indentation, semicolon-terminated statements, camelCase conventions
- No automatic formatting tool detected (no .prettierrc, eslintrc)

**Linting:**
- No linting configuration detected
- Code quality relies on convention adherence rather than tooling

## Import Organization

**Python:**
1. Standard library imports (`os`, `re`, `uuid`, `subprocess`, `threading`)
2. Third-party framework imports (`from slack_bolt import App`, `from slack_bolt.adapter.socket_mode import SocketModeHandler`)

**JavaScript:**
1. Node.js built-in modules (`fs`, `path`, `os`, `https`, `child_process`)
2. No external dependencies used in hooks
3. Relative requires: `require('./gsd-logger')`

**Path Aliases:**
- Not used in codebase

## Error Handling

**Python Patterns:**

1. **Try-Except with specific exceptions:**
   ```python
   try:
       p = subprocess.run(
           [CLAUDE_BIN, "-p", cleaned, "--session-id", sid(key)],
           cwd=cwd,
           capture_output=True,
           text=True,
           timeout=TIMEOUT_SEC,
           check=False
       )
   except subprocess.TimeoutExpired:
       reply = f"⏱️ timeout after {TIMEOUT_SEC}s"
   except Exception as e:
       reply = f"❌ error: {e}"
   ```

2. **Finally blocks for cleanup:**
   ```python
   finally:
       with SESSION_LOCK:
           SESSION_RUNNING[key] = False
   ```

3. **Guard patterns with context management:**
   ```python
   with SESSION_LOCK:
       if SESSION_RUNNING.get(key):
           say("⏳ Claude is already processing in this thread. Please wait.", thread_ts=key)
           return
   ```

**JavaScript Patterns:**

1. **Silent failure pattern for non-critical operations:**
   ```javascript
   function ensureLogDir() {
     if (!fs.existsSync(LOG_DIR)) {
       try {
         fs.mkdirSync(LOG_DIR, { recursive: true });
       } catch (err) {
         // Silent fail - logging should never break the hook
       }
     }
   }
   ```

2. **Promise-based with graceful null returns:**
   ```javascript
   async function getUsage() {
     const cache = readUsageCache();
     if (cache && isUsageCacheValid(cache)) {
       return cache.data;
     }
     // ... API call
     const response = await fetchUsageFromApi(creds.accessToken);
     if (!response) {
       writeUsageCache(null, true);
       return null;
     }
   }
   ```

3. **Error callback handling:**
   ```javascript
   req.on('error', () => resolve(null));
   req.on('timeout', () => { req.destroy(); resolve(null); });
   ```

## Logging

**Framework:** `console` methods or custom logging (no structured logging library)

**Patterns:**

- Python: Slack message replies (`say()`) as primary logging, messages include emojis for status
  ```python
  say("メッセージを入力してください。", thread_ts=key)
  say(f":file_folder: cwd set to: {path}", thread_ts=key)
  say(f"❌ error: {e}", thread_ts=key)
  ```

- JavaScript: Custom file-based logger (`gsd-logger.js`) with levels (info, warn, error, debug)
  ```javascript
  logger.info('hook-name', 'message');
  logger.error('hook-name', 'error message', error);
  logger.debug('hook-name', 'debug info');
  ```

## Comments

**When to Comment:**
- Top-of-file docstrings for module purpose (observed in JavaScript hooks)
- Comments before major code blocks explaining logic flow
- Comments for non-obvious intent (e.g., "Slack retry 무시 (중복 이벤트 방지)" in Python)

**JSDoc/TSDoc:**
- JavaScript: JSDoc blocks used in hooks (`gsd-logger.js` has comprehensive JSDoc)
  ```javascript
  /**
   * Ensure log directory exists
   */
  function ensureLogDir() { ... }

  /**
   * Format log entry
   */
  function formatEntry(level, source, message, extra = null) { ... }
  ```
- Python: Minimal docstrings, relies on function names for clarity

## Function Design

**Size:** Keep functions focused on single responsibility
- Small utility functions: `clip()`, `tkey()`, `sid()`, `ensureLogDir()` (5-30 lines)
- Handler functions: `handle()`, `getUsage()` (30-100+ lines with clear sections)

**Parameters:**
- Python: Pass event/context objects and Slack handlers as parameters to event decorators
  ```python
  @app.event("app_mention")
  def handle(body, say, context):
      e = body.get("event", {})
  ```

- JavaScript: Pass options as objects where many parameters needed
  ```javascript
  function fetchUsageFromApi(accessToken) { ... }
  function parseUsageResponse(response) { ... }
  ```

**Return Values:**
- Early returns for guard conditions (common in both languages)
- Explicit `None`/`null` returns for optional data
- In JavaScript async functions, always resolve (never reject in error cases that expect graceful handling)

## Module Design

**Exports:**

- Python: Minimal exports, primarily event handlers registered via decorators
  ```python
  @app.event("app_mention")
  def handle(body, say, context):
      # handler body
  ```

- JavaScript: Common export pattern for shared utilities
  ```javascript
  module.exports = logger;
  ```

  CLI interface pattern for dual use (as module or CLI):
  ```javascript
  if (require.main === module) {
    // CLI handling
  }
  ```

**Barrel Files:** Not used in codebase

## Language-Specific Patterns

**Python:**
- Heavy use of environment variables for configuration (`os.environ.get()`)
- Dictionary access with `.get()` for safe property access
- String formatting with f-strings: `f"{value}"`
- Threading locks for concurrency: `threading.Lock()`
- Subprocess communication with `check=False` to handle errors gracefully

**JavaScript:**
- Async/await pattern for API calls and file operations
- Defensive null checks before property access: `data?.model?.display_name || fallback`
- Optional chaining and nullish coalescing: `data?.context_window?.used_percentage ?? 0`
- ANSI color helpers as arrow functions: `const dim = s => ...`
- Process lifecycle management (spawn, unref) for background tasks

---

*Convention analysis: 2026-02-20*
