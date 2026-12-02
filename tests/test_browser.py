"""scripts/browser.sh with fake cage and firefox-esr: no display needed."""
import os
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent.parent / "scripts" / "browser.sh"
URL = "https://claude.com/cai/oauth/authorize?code=true&state=x"


@unittest.skipUnless(os.name == "posix", "needs a Linux shell")
class Browser(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        for d in ("bin", "run", "home/.claude"):
            (self.root / d).mkdir(parents=True)
        self.stub("firefox-esr", "")
        self.stub("pkill", "exit 1")
        self.stub("cage", 'echo "$HOME $XKB_DEFAULT_LAYOUT $XKB_DEFAULT_VARIANT $*" > "%s/started"\nexec sleep 30' % self.root)

    def stub(self, name, body):
        path = self.root / "bin" / name
        path.write_text("#!/bin/sh\n%s\n" % body)
        path.chmod(0o755)

    def run_script(self, url):
        env = {"PATH": "%s:/usr/bin:/bin" % (self.root / "bin"), "HOME": str(self.root / "home"),
               "XDG_RUNTIME_DIR": str(self.root / "run"), "RECOVERY_KEYMAP": "ch-fr", "CR_BROWSER_DELAY": "0"}
        return subprocess.run(["bash", str(SCRIPT), url], env=env, timeout=10).returncode

    def wait(self, condition):
        end = time.time() + 10
        while time.time() < end and not condition():
            time.sleep(0.1)
        self.assertTrue(condition())

    def test_closes_once_signed_in_and_leaves_nothing(self):
        self.assertEqual(self.run_script(URL), 0)
        started = self.root / "started"
        self.wait(lambda: started.exists() and started.read_text())
        home, layout, variant = started.read_text().split()[:3]
        self.assertTrue(home.startswith(str(self.root / "run")))
        self.assertEqual((layout, variant), ("ch", "fr"))
        self.assertIn("/scripts/signin.html#fr&&" + URL, started.read_text())
        self.assertTrue(any((self.root / "run").iterdir()))
        time.sleep(1.1)
        (self.root / "home/.claude/.credentials.json").write_text("{}")
        self.wait(lambda: not any((self.root / "run").iterdir()))

    def test_refuses_other_links(self):
        self.assertEqual(self.run_script("https://example.com/"), 1)
        self.assertFalse(any((self.root / "run").iterdir()))

    def test_without_the_browser(self):
        (self.root / "bin" / "firefox-esr").unlink()
        if not Path("/usr/bin/firefox-esr").exists():
            self.assertEqual(self.run_script(URL), 1)


if __name__ == "__main__":
    unittest.main()
