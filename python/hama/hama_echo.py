import os
import re
from slack_bolt import App
from slack_bolt.adapter.socket_mode import SocketModeHandler

app = App(token=os.environ["SLACK_BOT_TOKEN"])

@app.event("app_mention")
def handle(body, say):
    text = body["event"]["text"]
    cleaned = re.sub(r"<@[^>]+>\s*", "", text).strip()
    say(f"echo: {cleaned}")

if __name__ == "__main__":
    SocketModeHandler(app, os.environ["SLACK_APP_TOKEN"]).start()

