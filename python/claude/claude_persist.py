import os
import re
import uuid
import subprocess
import threading
from slack_bolt import App
from slack_bolt.adapter.socket_mode import SocketModeHandler

CLAUDE_BIN = os.environ.get("CLAUDE_BIN", "/Users/ohama/.local/bin/claude")
TIMEOUT_SEC = int(os.environ.get("HAMA_CLAUDE_TIMEOUT_SEC", "120"))
MAX_REPLY_CHARS = int(os.environ.get("HAMA_MAX_REPLY_CHARS", "3500"))

BASE_DIR = os.path.expanduser(os.environ.get("HAMA_BASE_DIR", "~/bots"))
if not os.path.isdir(BASE_DIR):
    BASE_DIR = os.path.expanduser("~")

THREAD_DIRS = {}
SESSION_RUNNING = {}
SESSION_LOCK = threading.Lock()

def clip(s):
    s = (s or "").strip()
    if len(s) <= MAX_REPLY_CHARS:
        return s
    return s[:MAX_REPLY_CHARS] + "\n...(truncated)"

def tkey(e):
    return e.get("thread_ts") or e.get("ts")

def sid(k):
    return str(uuid.uuid5(uuid.NAMESPACE_URL, f"hama:{k}"))

app = App(token=os.environ["SLACK_BOT_TOKEN"])

@app.event("app_mention")
def handle(body, say, context):

    # Slack retry 무시 (중복 이벤트 방지)
    if context.get("retry_num"):
        return

    e = body.get("event", {})
    key = tkey(e)
    text = e.get("text", "")
    cleaned = re.sub(r"<@[^>]+>\s*", "", text).strip()

    if not cleaned:
        say("메시지를 입력해주세요.", thread_ts=key)
        return

    if cleaned.startswith("/cd "):
        path = os.path.expanduser(cleaned[4:].strip())
        if not os.path.isdir(path):
            say(f":x: not dir: {path}", thread_ts=key)
            return
        THREAD_DIRS[key] = path
        say(f":file_folder: cwd set to: {path}", thread_ts=key)
        return

    if cleaned == "/pwd":
        cwd = THREAD_DIRS.get(key, BASE_DIR)
        say(f":file_folder: cwd is: {cwd}", thread_ts=key)
        return

    cwd = THREAD_DIRS.get(key, BASE_DIR)

    # ---- 실행 중 세션 가드 ----
    with SESSION_LOCK:
        if SESSION_RUNNING.get(key):
            say("⏳ Claude is already processing in this thread. Please wait.", thread_ts=key)
            return
        SESSION_RUNNING[key] = True

    try:
        p = subprocess.run(
            [CLAUDE_BIN, "-p", cleaned, "--session-id", sid(key)],
            cwd=cwd,
            capture_output=True,
            text=True,
            timeout=TIMEOUT_SEC,
            check=False
        )
        out = (p.stdout or "") + (p.stderr or "")
        reply = clip(out) or "(no output)"
    except subprocess.TimeoutExpired:
        reply = f"⏱️ timeout after {TIMEOUT_SEC}s"
    except Exception as e:
        reply = f"❌ error: {e}"
    finally:
        with SESSION_LOCK:
            SESSION_RUNNING[key] = False

    say(f"```{reply}```", thread_ts=key)

if __name__ == "__main__":
    SocketModeHandler(app, os.environ["SLACK_APP_TOKEN"]).start()

