"""scripts/windows-service.py with a fake hive library (python3-hivex is only on the key)."""
import importlib.util
import os
import struct
import tempfile
import unittest
from pathlib import Path
from unittest import mock

SCRIPT = Path(__file__).resolve().parent.parent / "scripts" / "windows-service.py"
spec = importlib.util.spec_from_file_location("windows_service", SCRIPT)
service = importlib.util.module_from_spec(spec)
spec.loader.exec_module(service)

CLEAN = b"regf" + struct.pack("<II", 7, 7)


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


if __name__ == "__main__":
    unittest.main()
