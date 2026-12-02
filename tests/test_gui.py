"""scripts/gui.py: the launcher's questions, answered as the page would."""
import contextlib
import io
import json
import sys
import tempfile
import threading
import unittest
import urllib.error
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "scripts"))
import gui  # noqa: E402


class Gui(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.dir = Path(tmp.name)
        self.server = gui.serve(self.dir)
        self.addCleanup(self.server.server_close)
        self.addCleanup(self.server.shutdown)
        self.addCleanup(self.server.state.close)

    def get(self, path):
        with urllib.request.urlopen(self.server.url + path) as reply:
            return json.load(reply)

    def answer(self, number, value):
        body = json.dumps({"number": number, "value": value}).encode()
        try:
            with urllib.request.urlopen(self.server.url + "answer", body) as reply:
                return reply.status
        except urllib.error.HTTPError as e:
            with e:
                return e.code

    def ask(self, page, *args):
        """Runs `gui.py ask` while page(question) plays the person."""
        result = {}

        def client():
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                result["status"] = gui.ask(self.dir, args[0], args[1], list(args[2:]))
            result["out"] = out.getvalue()

        before = self.server.state.number
        thread = threading.Thread(target=client)
        thread.start()
        page(self.get("question/%d" % before))
        thread.join(10)
        self.assertFalse(thread.is_alive())
        return result["status"], result["out"]

    def test_menu(self):
        def page(q):
            self.assertEqual(q["question"]["items"], [["sda", "500G <b>Disk</b>"], ["none", "None"]])
            self.assertEqual(self.answer(q["number"], "sdz"), 409)      # not one of the choices
            self.assertEqual(self.answer(q["number"] - 1, "sda"), 409)  # another question's answer
            self.assertEqual(self.answer(q["number"], "sda"), 200)
        self.assertEqual(self.ask(page, "menu", "Which?", "sda", "500G <b>Disk</b>", "none", "None"), (0, "sda\n"))

    def test_a_click_never_answers_the_next_question(self):
        first = {}
        self.ask(lambda q: (first.update(q), self.answer(q["number"], "yes")), "yesno", "One?")

        def page(q):
            self.assertEqual(self.answer(first["number"], "yes"), 409)
            self.answer(q["number"], None)
        self.assertEqual(self.ask(page, "yesno", "Two?"), (1, ""))

    def test_input_and_cancel(self):
        self.assertEqual(self.ask(lambda q: self.answer(q["number"], "é 'x'"), "input", "Name", "job"), (0, "é 'x'\n"))
        self.assertEqual(self.ask(lambda q: self.answer(q["number"], None), "input", "Name"), (1, ""))
        self.assertEqual(self.ask(lambda q: self.answer(q["number"], "yes"), "yesno", "Sure?", "no"), (0, ""))

    def test_page_closed_falls_back(self):
        self.assertEqual(self.ask(lambda q: self.server.state.close(), "yesno", "Sure?"), (2, ""))
        (self.dir / "url").unlink()
        self.assertEqual(gui.ask(self.dir, "yesno", "Sure?", []), 2)

    def test_status(self):
        self.assertEqual(gui.ask(self.dir, "status", "Reading…", []), 0)
        self.assertEqual(self.get("question/0")["status"], "Reading…")


if __name__ == "__main__":
    unittest.main()
