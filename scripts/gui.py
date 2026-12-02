#!/usr/bin/env python3
"""Graphical questions of the launcher: ui.sh asks, a page shown by browser.sh answers.

  gui.py serve <dir>                      opens the page; ends when it is closed or <dir>/done exists
  gui.py ask <dir> menu <text> [tag label]...
  gui.py ask <dir> input|password|yesno|msg <text> [default]
  gui.py ask <dir> status <text>          what the page says until the next question

`ask` prints the answer. Exit status: 0 answered, 1 cancelled or "no", 2 no page any more
(ui.sh then asks on the console). Only the display is here: what the answers do, the
read-only lock and the confirmations stay in session.sh.
"""
import http.client
import json
import os
import subprocess
import sys
import threading
import urllib.request
from pathlib import Path

import wifi

HERE = Path(__file__).resolve().parent


class State:
    """The question on screen, and its answer."""

    def __init__(self):
        self.changed = threading.Condition()
        self.asking = threading.Lock()
        self.number, self.question, self.answer, self.closed = 0, None, None, False
        self.status = ""

    def show(self, question):
        with self.changed:
            self.number += 1
            self.question, self.answer = question, None
            self.changed.notify_all()
            return self.number

    def ask(self, question):
        with self.asking, self.changed:
            self.status = ""
            self.show(question)
            self.changed.wait_for(lambda: self.answer is not None or self.closed)
            answer = self.answer or {"closed": True}
            self.show(None)
            return answer

    def reply(self, number, value):
        with self.changed:
            if number != self.number or self.question is None or self.answer is not None:
                return False  # late answer to another question
            if value is not None and self.question["kind"] == "menu" and value not in [t for t, _ in self.question["items"]]:
                return False
            self.answer = {"value": value}
            self.changed.notify_all()
            return True

    def after(self, number, wait):
        with self.changed:
            self.changed.wait_for(lambda: self.number != number or self.closed, wait)
            return {"number": self.number, "question": self.question, "status": self.status}

    def close(self):
        with self.changed:
            self.closed = True
            self.changed.notify_all()


class Handler(wifi.Handler):
    files = {"": ("gui.html", "text/html"), "setup.css": ("setup.css", "text/css")}

    def do_GET(self):
        action = self.action() or ""
        name, _, number = action.partition("/")
        if name == "question" and number.isdigit():
            return self.reply(200, self.server.state.after(int(number), 25))
        self.send_file()

    def do_POST(self):
        state, action = self.server.state, self.action()
        try:
            body = json.loads(self.rfile.read(min(int(self.headers.get("Content-Length", 0)), 65536)).decode())
            if action == "ask":
                if body["kind"] == "status":
                    state.status = body["text"]
                    state.show(None)
                    return self.reply(200, {})
                return self.reply(200, state.ask(body))
            if action == "answer":
                value = body["value"]
                ok = (value is None or isinstance(value, str)) and state.reply(body["number"], value)
                return self.reply(200 if ok else 409, {})
        except (ValueError, KeyError, TypeError):
            return self.reply(400, {})
        except OSError:
            return  # the one waiting for the answer is gone
        self.reply(404, {})


def serve(directory):
    server = wifi.serve(directory / "done", Handler)
    server.state = State()
    server.url = "http://127.0.0.1:%d/%s/" % (server.server_port, server.token)
    (directory / "url").write_text(server.url)
    return server


def run(directory):
    server = serve(directory)
    lang = "en" if os.environ.get("CR_LANG") == "en" else "fr"
    subprocess.run(["bash", str(HERE / "browser.sh"), "--show", server.url + "#" + lang, str(directory / "done")],
                   env=dict(os.environ, CR_BROWSER_DELAY="0"))
    (directory / "url").unlink()
    server.state.close()
    server.shutdown()
    server.server_close()
    return 0


def ask(directory, kind, text, rest):
    question = {"kind": kind, "text": text}
    if kind == "menu":
        question["items"] = list(zip(rest[::2], rest[1::2]))
    else:
        question["default"] = rest[0] if rest else ""
    try:
        url = (directory / "url").read_text()
        with urllib.request.urlopen(url + "ask", json.dumps(question).encode()) as reply:
            answer = json.load(reply)
    except (OSError, ValueError, http.client.HTTPException):
        return 2
    if answer.get("closed"):
        return 2
    if answer.get("value") is None:
        return 0 if kind == "status" else 1
    if kind in ("menu", "input", "password"):
        print(answer["value"])
    return 0


if __name__ == "__main__":
    folder = Path(sys.argv[2])
    sys.exit(run(folder) if sys.argv[1] == "serve" else ask(folder, sys.argv[3], sys.argv[4], sys.argv[5:]))
