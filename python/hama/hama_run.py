import os
import re
import subprocess
from slack_bolt import App
from slack_bolt.adapter.socket_mode import SocketModeHandler

app = App(token=os.environ["SLACK_BOT_TOKEN"])

ALLOWED = {
    "pwd": ["pwd"],
    "ls": ["ls"],
    "uptime": ["uptime"],
    "whoami": ["whoami"]
}

@app.event("app_mention")
def handle(body, say):
    text = body["event"]["text"]
    cleaned = re.sub(r"<@[^>]+>\s*", "", text).strip()

    if not cleaned.startswith("run "):
        say("usage: @hamaBot run <cmd>")
        return

    cmd = cleaned[4:].strip()

    if cmd not in ALLOWED:
        say(f"❌ not allowed: {cmd}")
        return

    try:
        result = subprocess.check_output(ALLOWED[cmd])
        output = result.decode()

        if len(output) > 3000:
            output = output[:3000]

        say(f"```\n{output}\n```")

    except Exception as e:
        say(str(e))

if __name__ == "__main__":
    SocketModeHandler(app, os.environ["SLACK_APP_TOKEN"]).start()

