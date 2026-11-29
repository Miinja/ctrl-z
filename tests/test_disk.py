import os
import struct
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts"))
from rescue import disk


def ntfs_boot(bps=512, spc=8, mft=786432, mirr=2, rec=0xF6, total=1000):
    b = bytearray(512)
    b[3:11] = b"NTFS    "
    struct.pack_into("<H", b, 0x0B, bps)
    b[0x0D] = spc
    struct.pack_into("<Q", b, 0x28, total)
    struct.pack_into("<Q", b, 0x30, mft)
    struct.pack_into("<Q", b, 0x38, mirr)
    b[0x40] = rec
    b[510:512] = b"\x55\xaa"
    return bytes(b)


def mbr(parts):
    m = bytearray(512)
    for i, (typ, lba, n) in enumerate(parts):
        struct.pack_into("<B3xB3xII", m, 446 + 16 * i, 0, typ, lba, n)
    m[510:512] = b"\x55\xaa"
    return m


class DiskTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)

    def image(self, chunks):
        p = os.path.join(self.tmp.name, "img")
        with open(p, "wb") as f:
            for off, data in chunks:
                f.seek(off)
                f.write(data)
        img = disk.Image(p)
        self.addCleanup(img.close)
        return img

    def test_read_past_end(self):
        img = self.image([(0, b"\x01" * 1000)])
        self.assertEqual(img.read(900, 300), b"\x01" * 100 + b"\0" * 200)

    def test_mbr_ntfs(self):
        img = self.image([(0, mbr([(7, 2048, 4096)])), (2048 * 512, ntfs_boot())])
        self.assertEqual(disk.find_volumes(img, 10**8), [disk.Volume(1048576, 4096 * 512, True)])

    def test_gpt(self):
        hdr = bytearray(512)
        hdr[0:8] = b"EFI PART"
        struct.pack_into("<QII", hdr, 72, 2, 2, 128)  # entries LBA, count, entry size
        e1 = struct.pack("<16s16sQQ", b"T" * 16, b"U" * 16, 100, 199)
        e2 = struct.pack("<16s16sQQ", b"T" * 16, b"U" * 16, 200, 299)
        entries = e1.ljust(128, b"\0") + e2.ljust(128, b"\0")
        img = self.image([(0, mbr([(0xEE, 1, 0xFFFFFFFF)])), (512, hdr),
                          (1024, entries), (200 * 512, ntfs_boot())])
        self.assertEqual(disk.find_volumes(img, 10**8), [
            disk.Volume(100 * 512, 100 * 512, False), disk.Volume(200 * 512, 100 * 512, True)])

    def test_gpt_corrupt_header(self):
        for lba, count, esize in ((2, 128, 0xFFFFFFF0), (2, 0xFFFFFFFF, 128), (10**12, 128, 128)):
            hdr = bytearray(512)
            hdr[0:8] = b"EFI PART"
            struct.pack_into("<QII", hdr, 72, lba, count, esize)
            img = self.image([(0, mbr([(0xEE, 1, 0xFFFFFFFF)])), (512, hdr)])
            self.assertEqual(disk.find_volumes(img, 10**8), [])

    def test_superfloppy(self):
        img = self.image([(0, ntfs_boot())])
        self.assertEqual(disk.find_volumes(img, 123456), [disk.Volume(0, 123456, True)])

    def test_geometry(self):
        g = disk.ntfs_geometry(ntfs_boot())
        self.assertEqual((g.cluster_size, g.record_size, g.mft_lcn, g.mftmirr_lcn),
                         (4096, 1024, 786432, 2))
        self.assertIsNone(disk.ntfs_geometry(b"\0" * 512))


if __name__ == "__main__":
    unittest.main()
