"""scripts/wifi.py with a fake NetworkManager."""
import json
import sys
import tempfile
import unittest
import urllib.error
import urllib.request
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "scripts"))
import wifi  # noqa: E402

SCAN = "\n".join([
    "6174656c69657220c3a9:40:WPA2", "6174656c69657220c3a9:82:WPA2", ":90:WPA2", "43616665:55:",
    "4f7065:20:--", "636f7270:70:WPA2 802.1X", "6e6577:60:WPA3", "6d6978:30:WPA2 WPA3", "junk"])


class Wifi(unittest.TestCase):
    def test_networks(self):
        found = wifi.parse_networks(SCAN)
        self.assertEqual([(n["name"], n["signal"], n["kind"]) for n in found], [
            ("atelier é", 82, "wpa-psk"), ("corp", 70, "unsupported"), ("new", 60, "sae"),
            ("Cafe", 55, "open"), ("mix", 30, "wpa-psk"), ("Ope", 20, "open")])

    def test_profile(self):
        text = wifi.profile("4361", "wpa-psk", r" pa\ss word", "U")
        self.assertIn("ssid=67;97;\n", text)
        self.assertIn(r"psk=\spa\\ss\sword", text)
        self.assertNotIn("wifi-security", wifi.profile("4361", "open", "", "U"))
        for ssid, kind, password in (("4361", "wpa-psk", "short"), ("4361", "wpa-psk", "line\nbreak=1"),
                                     ("zz", "open", ""), ("4361", "wep", "12345678")):
            with self.assertRaises(ValueError):
                wifi.profile(ssid, kind, password, "U")

    def test_password_stays_out_of_command_lines_and_failure_leaves_no_profile(self):
        calls = []

        def run(args, **kw):
            calls.append((args, kw.get("input") or ""))
            return mock.Mock(returncode=4 if "up" in args else 0, stdout="")

        with mock.patch.object(wifi.subprocess, "run", run):
            self.assertFalse(wifi.connect("4361", "wpa-psk", "secret-pass"))
        self.assertFalse(any("secret-pass" in " ".join(args) for args, _ in calls))
        self.assertIn("psk=secret-pass", calls[0][1])
        self.assertIn("delete", calls[-2][0])
        self.assertIn("rm", calls[-1][0])

    def test_keeps_the_connected_network_only(self):
        calls = []

        def nmcli(*args):
            calls.append(args)
            return mock.Mock(stdout="U-1\n")

        with tempfile.TemporaryDirectory() as tmp, mock.patch.object(wifi, "nmcli", nmcli):
            run, cache, target = (Path(tmp) / n for n in ("run", "cache", "target"))
            run.mkdir()
            good = wifi.profile("4361", "wpa-psk", "secret-pass", "U-1")
            (run / "a.nmconnection").write_text(good)
            (run / "b.nmconnection").write_text(wifi.profile("4362", "wpa-psk", "mistyped", "U-2"))
            (run / "c.nmconnection").write_text("[connection]\nuuid=U-1\ntype=ethernet\n")
            wifi.save(cache, (Path(tmp) / "none", run))
            kept = list(cache.iterdir())
            self.assertEqual([p.read_text() for p in kept], [good])
            (run / "a.nmconnection").write_text(good.replace("secret-pass", "other-pass"))
            wifi.save(cache, (run,))
            self.assertEqual(list(cache.iterdir()), kept)
            self.assertIn("other-pass", kept[0].read_text())
            if wifi.os.name == "posix":
                self.assertEqual((kept[0].stat().st_mode & 0o777, cache.stat().st_mode & 0o777), (0o600, 0o700))
            wifi.load(cache, target)
            copy, = target.iterdir()
            self.assertIn("other-pass", copy.read_text())
            self.assertEqual(calls[-1], ("connection", "load", str(copy)))

    def test_server(self):
        with tempfile.TemporaryDirectory() as tmp:
            done = Path(tmp) / "done"
            server = wifi.serve(done)
            self.addCleanup(server.server_close)
            self.addCleanup(server.shutdown)
            root = "http://127.0.0.1:%d/" % server.server_port
            page = root + server.token + "/"
            self.assertIn(b"wifi", urllib.request.urlopen(page).read().lower())
            self.assertIn(b"--accent", urllib.request.urlopen(page + "setup.css").read())
            for url in (root, root + "guess/networks", page + "../session.sh"):
                with self.assertRaises(urllib.error.HTTPError):
                    urllib.request.urlopen(url)
            body = json.dumps({"ssid": "4361", "kind": "open"}).encode()
            with mock.patch.object(wifi, "connect", return_value=False):
                self.assertFalse(json.load(urllib.request.urlopen(page + "connect", body))["ok"])
            self.assertFalse(done.exists())
            with mock.patch.object(wifi, "connect", return_value=True):
                self.assertTrue(json.load(urllib.request.urlopen(page + "connect", body))["ok"])
            for _ in range(50):
                if done.exists():
                    break
                wifi.threading.Event().wait(0.1)
            self.assertTrue(done.exists())


if __name__ == "__main__":
    unittest.main()
