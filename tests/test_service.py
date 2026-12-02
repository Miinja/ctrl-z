"""scripts/windows-service.py: refusals with a fake hive library, then a real hive with python3-hivex."""
import base64
import importlib.util
import struct
import tempfile
import unittest
import zlib
from pathlib import Path
from unittest import mock

SCRIPT = Path(__file__).resolve().parent.parent / "scripts" / "windows-service.py"
spec = importlib.util.spec_from_file_location("windows_service", SCRIPT)
service = importlib.util.module_from_spec(spec)
spec.loader.exec_module(service)

CLEAN = b"regf" + struct.pack("<II", 7, 7)
# Made with Microsoft's offreg.dll: Select\\Current = 1, two services (Start 0 and 2).
REAL = zlib.decompress(base64.b64decode(
    "eNrtmDFvEzEUx985d9CKAhUUKTCdEEMnFEBUFQwgZYEpVVMhhkro0ri5KGlSOcepZYr4AjB2jGAghS/BxGdgQWJkZIPteM/2wV3r"
    "DKgDqHo/6cX2e8+x319OJFvJzrYHAGQ51A8K/ZA6i+Wcf0Vje73zP+zjNFC9fNebRB/eHb78wpIyDMMwDMMwDMOccuJWdwD2fu9i"
    "mmXZoBfCk3t/7onoyoSNh54Z5/49215zfJePtt5obFD/KeaMegCUT3YG7bV+b/DHu9iO7ZwlNAGbei6IJXgAF8Ezt9XgkvZVjc9s"
    "KAhpT8LkXsWZNtd8ln3BAgWOzDs6/ob77McCVnHOm8P7r6bYTm7As4lDl7DwjnIwQxeXzOfR6sNBoob9pkxqtVs4/q7X9WAZ91D7"
    "8eL6dMZ6OZlFB4TRNF+fuGD1B6t1U/blVgLwE3PmMP8rtmnvLOWMPZtLbf25UnKQ/D4HxfcC0iQ/B2PhrnfBUe+cXl+l3S05yvU9"
    "wPlvP9Wr0wrAyvsr8656l8XxeiuklaNeOhurhXpbUbutUqMr4KQQ7WElrzvQdUOh7mYSKZTHxv1jumzs70rK/6zj83qtuGJiZI93"
    "oo5ci5LY7uEjnXfYhxEkIGEH7sBtPNVtUNCFFD0KI5vQggh95E3hJpj88u+wqP8sPWiTLj1WbJ/e9oZJLJU9Z4uYX0Nb88t6iBPo"
    "QWvt+SfVY4jRWI/KagA8Osf/3QzDMAzDMAzzt/wCQDkjBw=="))


class FakeHive:
    """A hive file here is the 12-byte header, then the Start value of `baddrv`."""

    def __init__(self, path, write):
        self.path, self.data = Path(path), bytearray(Path(path).read_bytes())

    def root(self):
        return "root"

    def node_get_child(self, node, name):
        tree = {"root": ("Select", "ControlSet001"), "ControlSet001": ("Services",), "Services": ("baddrv",)}
        return name if name in tree.get(node, ()) else None

    def node_get_value(self, node, name):
        return node

    def value_dword(self, node):
        return 1 if node == "Select" else self.data[12]

    def node_set_value(self, node, new):
        assert (node, new["key"], new["t"]) == ("baddrv", "Start", 4)
        self.data[12:] = new["value"][:1]

    def commit(self, _):
        self.path.write_bytes(self.data)


class Service(unittest.TestCase):
    def run_it(self, content, name="baddrv", start=4):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "SYSTEM"
            path.write_bytes(content)
            inode = path.stat().st_ino
            with mock.patch.object(service, "open_hive", FakeHive):
                try:
                    result = service.set_start(path, name, start)
                except ValueError as err:
                    result = err
            self.assertEqual(path.stat().st_ino, inode)  # rewritten in place, not replaced
            return result, path.read_bytes()

    def test_changes_the_value_and_gives_the_old_one(self):
        self.assertEqual(self.run_it(CLEAN + b"\x00"), (0, CLEAN + b"\x04"))

    def test_refusals_leave_the_hive_alone(self):
        dirty = b"regf" + struct.pack("<II", 8, 7) + b"\x00"
        for content, name, start in ((dirty, "baddrv", 4), (b"none" + CLEAN[4:] + b"\x00", "baddrv", 4),
                                     (CLEAN + b"\x00", "a\\b", 4), (CLEAN + b"\x00", "missing", 4),
                                     (CLEAN + b"\x00", "baddrv", 5)):
            result, after = self.run_it(content, name, start)
            self.assertIsInstance(result, ValueError)
            self.assertEqual(after, content)

    @unittest.skipUnless(importlib.util.find_spec("hivex"), "needs python3-hivex")
    def test_real_hive(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "SYSTEM"
            path.write_bytes(REAL)
            self.assertEqual(service.set_start(path, "baddrv", 4), 0)
            self.assertEqual(service.start_of(path, "baddrv"), 4)
            self.assertEqual(service.start_of(path, "other"), 2)
            hive = service.open_hive(path, False)
            node = service.service_node(hive, "baddrv")
            self.assertEqual(hive.value_string(hive.node_get_value(node, "ImagePath")), r"system32\drivers\baddrv.sys")
            self.assertEqual(service.set_start(path, "baddrv", 0), 4)  # the undo
            with self.assertRaises((ValueError, RuntimeError)):
                service.set_start(path, "missing", 4)


if __name__ == "__main__":
    unittest.main()
