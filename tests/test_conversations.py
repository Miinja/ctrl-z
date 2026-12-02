"""scripts/conversations.py on made-up transcripts."""
import json
import os
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "scripts"))
import conversations  # noqa: E402

JOB = "/mnt/jobs/ctrl-z/2026-12-01_dupont"


def ident(n):
    return "0000000%d-0000-4000-8000-000000000000" % n


class Conversations(unittest.TestCase):
    def test_list(self):
        with tempfile.TemporaryDirectory() as tmp:
            def write(name, age, *entries):
                path = Path(tmp) / "-mnt" / (name + ".jsonl")
                path.parent.mkdir(exist_ok=True)
                path.write_text("\n".join(json.dumps(e) for e in entries) + '\n{"cut', encoding="utf-8")
                os.utime(path, (1e9 - age, 1e9 - age))

            def user(cwd, content):
                return {"type": "user", "cwd": cwd, "message": {"content": content}}

            write(ident(1), 20, user(JOB, "<command-name>/x"), user(JOB, "les photos\tde\nMarie"))
            write(ident(2), 10, user(JOB, [{"type": "text", "text": "bonjour"}]), user("/tmp", "x"),
                  {"type": "custom-title", "customTitle": "Disque Dupont"})
            write(ident(3), 0, user("/home/recovery", "hors intervention"))
            write(ident(4), 0, {"type": "system", "cwd": JOB})
            write("agent-1", 0, user(JOB, "sous-agent"))
            rows = list(conversations.conversations(tmp))
        self.assertEqual([r[:2] for r in rows], [(ident(2), JOB), (ident(1), JOB)])
        self.assertTrue(rows[0][2].endswith("  dupont  Disque Dupont"))
        self.assertTrue(rows[1][2].endswith("  dupont  les photos de Marie"))

    def test_nothing(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(list(conversations.conversations(Path(tmp) / "none")), [])


if __name__ == "__main__":
    unittest.main()
