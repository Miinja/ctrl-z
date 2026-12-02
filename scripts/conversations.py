#!/usr/bin/env python3
"""Claude conversations kept on the key, newest first: one `id<TAB>folder<TAB>label` line each.

Only those of a job folder (<date>_<name>): the launcher offers to resume them.
"""
import json
import os
import re
import sys
import time
from pathlib import Path

LIMIT = 15
IDENT = re.compile(r"[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}")


def clean(text):
    return " ".join("".join(c if c.isprintable() else " " for c in text).split())[:60]


def first_text(content):
    """What the person typed: a string, or a list of blocks."""
    if isinstance(content, list):
        content = " ".join(str(b.get("text", "")) for b in content if isinstance(b, dict) and b.get("type") == "text")
    return content if isinstance(content, str) else ""


def read(path):
    """(folder, title) of a transcript; the folder is None for one without a message."""
    cwd = prompt = title = None
    with open(path, encoding="utf-8", errors="replace") as lines:
        for line in lines:
            try:
                entry = json.loads(line)
            except ValueError:
                continue  # last line cut by a power-off
            if not isinstance(entry, dict):
                continue
            cwd = cwd or entry.get("cwd")
            title = entry.get("customTitle") or entry.get("aiTitle") or title
            message = entry.get("message")
            if not prompt and entry.get("type") == "user" and not entry.get("isMeta") and isinstance(message, dict):
                text = clean(first_text(message.get("content")))
                prompt = "" if text.startswith("<") else text  # commands and notes of Claude Code itself
    return cwd if prompt else None, clean(str(title)) if title else prompt


def conversations(root):
    files = [p for p in Path(root).glob("*/*.jsonl") if IDENT.fullmatch(p.stem)]
    found = 0
    for path in sorted(files, key=lambda p: p.stat().st_mtime, reverse=True):
        cwd, title = read(path)
        if not isinstance(cwd, str) or not re.fullmatch(r"/[^\t\n]*/\d{4}-\d\d-\d\d_[A-Za-z0-9._-]+", cwd):
            continue
        when = time.strftime("%Y-%m-%d %H:%M", time.localtime(path.stat().st_mtime))
        yield path.stem, cwd, "%s  %s  %s" % (when, os.path.basename(cwd)[11:], title)
        found += 1
        if found == LIMIT:
            return


if __name__ == "__main__":
    for row in conversations(sys.argv[1] if len(sys.argv) > 1 else Path.home() / ".claude" / "projects"):
        print("\t".join(row))
