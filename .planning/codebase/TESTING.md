# Testing Patterns

**Analysis Date:** 2026-02-20

## Test Framework

**Runner:**
- Not detected - No test framework configured or used

**Assertion Library:**
- Not detected

**Run Commands:**
```
No test commands configured
```

## Test File Organization

**Location:**
- Not applicable - no test files present

**Naming:**
- No test files in codebase

**Structure:**
- Not applicable

## Test Coverage

**Current State:**
- Zero test files found
- No test configuration files (pytest.ini, jest.config, vitest.config, etc.)
- No CI/CD test pipeline detected

## Testing Considerations for This Codebase

Given the nature of the codebase (Slack bot integration scripts), here are testing challenges and patterns that would be needed:

**Unit Testing Constraints:**
- Core functionality depends heavily on Slack Bot Framework API (`slack_bolt`)
- External dependencies: Slack workspace communication, subprocess execution, file I/O
- Event handlers require mocking of Slack SDK objects (`body`, `say`, `context`)

**Integration Testing Constraints:**
- `claude_persist.py`: Requires mocking subprocess calls and Slack API
- `gsd-statusline.js`: Requires mocking HTTP requests to anthropic.com API
- `gsd-check-update.js`: Requires mocking npm registry API calls
- File I/O operations need careful mocking (log rotation, cache reading/writing)

**Manual Testing Patterns (Current Approach):**
- Slack workspace integration testing via `make run-hama` and `make run-claude`
- Log inspection via `make logs-hama` and `make logs-claude`
- Manual validation of bot responses in Slack threads

## Testing Patterns for Similar Code

If tests were to be added, these patterns could work:

**Python Testing Pattern (Hypothetical):**
```python
# Would test Slack event handlers with mocks
import unittest
from unittest.mock import Mock, patch, call

class TestClaudeHandle(unittest.TestCase):
    def setUp(self):
        self.mock_say = Mock()
        self.mock_context = {}

    @patch('subprocess.run')
    def test_handle_valid_command(self, mock_run):
        # Mock subprocess output
        mock_run.return_value = Mock(
            stdout="command output",
            stderr="",
            returncode=0
        )

        # Call handler
        body = {
            "event": {
                "text": "<@bot> /pwd",
                "thread_ts": "1234567890.000100"
            }
        }

        # Assert Slack message was sent
        # Assert subprocess was called correctly
```

**JavaScript Testing Pattern (Hypothetical):**
```javascript
// Would test logger with file I/O mocks
const test = require('node:test');
const assert = require('node:assert');
const { mock } = require('node:test');

test('logger writes to file', async () => {
  const mockFs = mock.createMockFn();
  // Mock fs.appendFileSync

  logger.info('test', 'message');

  assert.strictEqual(mockFs.mock.callCount(), 1);
});

test('logger rotates when oversized', async () => {
  // Mock fs.statSync to return large size
  // Mock fs.renameSync

  // Call rotateLogIfNeeded()

  // Assert rotation occurred
});
```

## Code Sections That Would Benefit From Tests

**Python (`/Users/ohama/bots/claude/claude_persist.py`):**
1. **`clip()` function** - String truncation logic
   - Test: Strings under threshold pass through unchanged
   - Test: Strings over threshold are truncated with ellipsis

2. **`handle()` function** - Core event handler
   - Test: Retry events are ignored (`context.get("retry_num")`)
   - Test: Empty messages are rejected
   - Test: `/cd` command changes working directory
   - Test: `/pwd` command returns current working directory
   - Test: Normal messages execute via subprocess with timeout
   - Test: Timeout errors are handled gracefully
   - Test: Session lock prevents concurrent execution
   - Test: Output is properly clipped before sending

3. **Session lock mechanism:**
   - Test: Multiple threads cannot execute simultaneously
   - Test: Lock is released even on exception

**JavaScript (`/Users/ohama/bots/.claude/hooks/gsd-logger.js`):**
1. **`rotateLogIfNeeded()` function:**
   - Test: Log is rotated when size exceeds threshold
   - Test: Old backup is deleted before rotation
   - Test: No rotation occurs when size is acceptable

2. **`cleanOldLogs()` function:**
   - Test: Logs older than MAX_LOG_AGE_DAYS are deleted
   - Test: Recent logs are preserved
   - Test: Non-gsd logs are not cleaned

3. **`writeLog()` function:**
   - Test: Entry is formatted with timestamp and level
   - Test: Extra data is properly serialized
   - Test: Failures don't throw exceptions

**JavaScript (`/Users/ohama/bots/.claude/hooks/gsd-statusline.js`):**
1. **`readUsageCache()` function:**
   - Test: Valid cache is parsed and dates are restored
   - Test: Missing cache returns null gracefully
   - Test: Invalid JSON doesn't throw

2. **`fetchUsageFromApi()` function:**
   - Test: Successful response is parsed
   - Test: HTTP errors resolve to null (not reject)
   - Test: Timeouts are handled
   - Test: Bearer token is correctly set in headers

3. **`renderUsage()` function:**
   - Test: Null input returns null
   - Test: Usage percentages are color-coded correctly
   - Test: Reset times are formatted as relative durations

## Recommended Testing Approach

Given zero existing tests, a phased approach would be:

**Phase 1: Unit Tests**
- Start with pure functions (`clip()`, `tkey()`, `formatEntry()`)
- Use Python `unittest` or JavaScript `node:test` (no external dependencies)
- Mock subprocess and Slack API calls

**Phase 2: Integration Tests**
- Test Slack event flow with mocked SDK
- Test file I/O with temp directories
- Test subprocess execution with safe commands

**Phase 3: End-to-End Tests**
- Manual testing via `make run-hama` and `make run-claude` (current approach)
- Consider adding smoke tests that verify bot can start and connect

## Dependencies for Testing

No testing dependencies currently installed. If adding tests:
- Python: `unittest` (built-in), or add `pytest` and `pytest-mock`
- JavaScript: `node:test` (built-in v18+), or add `jest` or `vitest`

---

*Testing analysis: 2026-02-20*
