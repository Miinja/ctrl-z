import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts"))
from rescue import ddmap

MAP = """# Mapfile. Created by GNU ddrescue
# current_pos  current_status  current_pass
0x00000000     +               1
#      pos        size  status
0x00000000  0x00001000  +
0x00001000  0x00001000  ?
0x00002000  0x00000200  -
"""


class DdmapTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.path = os.path.join(self.tmp.name, "m.map")

    def blocks(self):
        with open(self.path, "w") as f:
            f.write(MAP)
        return ddmap.read_mapfile(self.path)

    def test_read_mapfile(self):
        b = self.blocks()
        self.assertEqual(b, [(0, 0x1000, "+"), (0x1000, 0x1000, "?"), (0x2000, 0x200, "-")])
        self.assertEqual(ddmap.disk_size(b), 0x2200)

    def test_has_status_and_finished(self):
        b = self.blocks()
        self.assertTrue(ddmap.is_finished(b, 0, 0x1000))
        self.assertFalse(ddmap.is_finished(b, 0, 0x1001))
        self.assertTrue(ddmap.has_status(b, 0x1800, 0x1000, "?"))
        self.assertFalse(ddmap.has_status(b, 0, 0x1000, "?-"))

    def test_merge_ranges(self):
        self.assertEqual(ddmap.merge_ranges([(10, 5), (0, 10), (30, 0), (14, 6)]), [(0, 20)])

    def test_write_domain_roundtrip(self):
        ddmap.write_domain(self.path, [(512, 512), (4096, 1024)], 8192)
        self.assertEqual(ddmap.read_mapfile(self.path), [
            (0, 512, "?"), (512, 512, "+"), (1024, 3072, "?"),
            (4096, 1024, "+"), (5120, 3072, "?")])


if __name__ == "__main__":
    unittest.main()
