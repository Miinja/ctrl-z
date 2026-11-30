import os
import struct
import sys
import tempfile
import time
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "scripts"))
from rescue import disk, ntfs


def align8(n):
    return (n + 7) & ~7


def resident(typ, value, name=""):
    n = name.encode("utf-16-le")
    val_off = align8(24 + len(n))
    a = bytearray(align8(val_off + len(value)))
    struct.pack_into("<IIBBH", a, 0, typ, len(a), 0, len(name), 24)
    struct.pack_into("<IH", a, 16, len(value), val_off)
    a[24:24 + len(n)] = n
    a[val_off:val_off + len(value)] = value
    return bytes(a)


def nonresident(typ, runlist, vcn0, vcn1, size, name="", alloc=None):
    n = name.encode("utf-16-le")
    run_off = align8(64 + len(n))
    a = bytearray(align8(run_off + len(runlist)))
    struct.pack_into("<IIBBH", a, 0, typ, len(a), 1, len(name), 64)
    struct.pack_into("<QQH", a, 16, vcn0, vcn1, run_off)
    struct.pack_into("<QQQ", a, 40, size if alloc is None else alloc, size, size)
    a[64:64 + len(n)] = n
    a[run_off:run_off + len(runlist)] = runlist
    return bytes(a)


def file_name(parent, name, ns=1, pseq=1):
    v = bytearray(66)
    struct.pack_into("<Q", v, 0, (pseq << 48) | parent)  # sequence number in the top 16 bits
    v[64], v[65] = len(name), ns
    return resident(0x30, bytes(v) + name.encode("utf-16-le"))


def record(attrs, in_use=True, is_dir=False, base=None, size=1024, seq=1, bseq=1):
    r = bytearray(size)
    count = size // 512 + 1
    first = align8(48 + 2 * count)
    r[:4] = b"FILE"
    struct.pack_into("<HH", r, 4, 48, count)
    struct.pack_into("<H", r, 16, seq)
    struct.pack_into("<HH", r, 20, first, in_use | is_dir << 1)
    body = b"".join(attrs) + b"\xff\xff\xff\xff\0\0\0\0"
    struct.pack_into("<IIQ", r, 24, first + len(body), size, 0 if base is None else (bseq << 48) | base)
    r[first:first + len(body)] = body
    r[48:50] = b"\x07\x00"
    for i in range(count - 1):
        end = (i + 1) * 512
        r[50 + 2 * i:52 + 2 * i] = r[end - 2:end]
        r[end - 2:end] = b"\x07\x00"
    return bytes(r)


def parse(rec, index=0):
    return ntfs.parse_record(rec, index, 512)


class NtfsTest(unittest.TestCase):
    def test_parse_runlist(self):
        data = bytes([0x21, 0x10, 0x00, 0x01, 0x11, 0x08, 0xF0, 0x01, 0x04, 0x00])
        self.assertEqual(ntfs.parse_runlist(data), [(256, 16), (240, 8), (None, 4)])

    def test_fixups_detect_torn_record(self):
        good = record([file_name(5, "a.txt")])
        self.assertTrue(ntfs.apply_fixups(bytearray(good), 512))
        self.assertIsNotNone(parse(good))
        torn = bytearray(good)
        torn[510:512] = b"\xAB\xCD"
        self.assertFalse(ntfs.apply_fixups(bytearray(torn), 512))
        self.assertIsNone(parse(bytes(torn)))
        self.assertIsNone(parse(bytes(1024)))

    def test_resident_file_has_no_runs(self):
        r = parse(record([file_name(5, "a.txt"), resident(0x80, b"x" * 100)]))
        self.assertEqual(r.data_runs, [])
        self.assertEqual(r.data_size, 100)

    def test_named_stream_ignored(self):
        r = parse(record([file_name(5, "a.txt"), resident(0x80, b"x" * 10),
                          nonresident(0x80, bytes([0x11, 4, 9, 0]), 0, 3, 9999, "Zone")]))
        self.assertEqual((r.data_size, r.data_runs), (10, []))

    def test_other_nonresident_attributes_recorded(self):
        # attribute list, named stream, $I30 $BITMAP, a non-$I30 index: all needed to open the file
        r = parse(record([nonresident(0x20, bytes([0x11, 1, 70, 0]), 0, 0, 100),
                          file_name(5, "a.txt"),
                          nonresident(0x80, bytes([0x11, 1, 30, 0]), 0, 0, 10),
                          nonresident(0x80, bytes([0x11, 4, 9, 0]), 0, 3, 9999, "Zone"),
                          nonresident(0xA0, bytes([0x11, 2, 50, 0]), 0, 1, 8192, "$I30"),
                          nonresident(0xA0, bytes([0x11, 1, 60, 0]), 0, 0, 4096, "$O"),
                          nonresident(0xB0, bytes([0x11, 1, 40, 0]), 0, 0, 8, "$I30")]))
        self.assertTrue(r.has_attr_list)
        self.assertEqual(r.other_runs, [(0x20, "", [(70, 1)]), (0x80, "Zone", [(9, 4)]),
                                        (0xA0, "$O", [(60, 1)]), (0xB0, "$I30", [(40, 1)])])
        self.assertEqual((r.data_runs, r.index_runs), ([(30, 1)], [(50, 2)]))

    def test_other_runs_merged_from_extension(self):
        recs = self.big_file(ext_bseq=2)
        recs[42] = parse(record([nonresident(0x80, bytes([0x11, 2, 90, 0]), 0, 1, 8000, "$SDS")],
                                base=40, bseq=2), 42)
        self.assertEqual(ntfs.build_tree(recs, 4096)[40].other_runs, [(0x80, "$SDS", [(90, 2)])])

    def test_extension_record_runs_merged(self):
        recs = {
            5: parse(record([file_name(5, ".")], is_dir=True), 5),
            41: parse(record([nonresident(0x80, bytes([0x21, 0x10, 0x00, 0x02, 0]), 16, 31, 0)],
                             base=40), 41),
            40: parse(record([file_name(5, "big.bin"),
                              nonresident(0x80, bytes([0x21, 0x10, 0x00, 0x01, 0]), 0, 15, 131072)]), 40),
        }
        self.assertEqual(recs[41].base, 40)
        tree = ntfs.build_tree(recs, 4096)
        self.assertNotIn(41, tree)
        self.assertEqual(tree[40].runs, [(256, 16), (512, 16)])
        self.assertEqual(tree[40].size, 131072)
        self.assertTrue(tree[40].complete)

    def test_mft_extension_record_merged(self):
        # a fragmented $MFT: its extension's base reference is record 0, sequence 1
        recs = {
            0: parse(record([resident(0x20, b""),
                             nonresident(0x80, bytes([0x11, 8, 8, 0]), 0, 7, 65536, alloc=65536)]), 0),
            20: parse(record([nonresident(0x80, bytes([0x11, 8, 48, 0]), 8, 15, 0)], base=0), 20),
        }
        tree = ntfs.build_tree(recs, 4096)
        self.assertNotIn(20, tree)
        self.assertEqual((tree[0].runs, tree[0].complete), ([(8, 8), (48, 8)], True))
        del recs[20]
        self.assertFalse(ntfs.build_tree(recs, 4096)[0].complete)

    def big_file(self, ext_bseq=1):
        return {
            5: parse(record([file_name(5, ".", pseq=5)], is_dir=True, seq=5), 5),
            40: parse(record([file_name(5, "big.bin", pseq=5),
                              nonresident(0x80, bytes([0x21, 0x10, 0x00, 0x01, 0]), 0, 15, 131072)],
                             seq=2), 40),
            41: parse(record([nonresident(0x80, bytes([0x21, 0x10, 0x00, 0x02, 0]), 16, 31, 0)],
                             base=40, bseq=ext_bseq), 41),
        }

    def test_missing_extension_marks_incomplete(self):
        recs = self.big_file(ext_bseq=2)
        self.assertTrue(ntfs.build_tree(recs, 4096)[40].complete)
        del recs[41]
        e = ntfs.build_tree(recs, 4096)[40]
        self.assertEqual((e.runs, e.complete), ([(256, 16)], False))

    def test_stale_extension_ignored(self):
        e = ntfs.build_tree(self.big_file(ext_bseq=1), 4096)[40]  # base record now has sequence 2
        self.assertEqual((e.runs, e.complete), ([(256, 16)], False))

    def test_resident_and_empty_files_complete(self):
        recs = {5: parse(record([file_name(5, ".")], is_dir=True), 5),
                20: parse(record([file_name(5, "r.txt"), resident(0x80, b"x" * 10)]), 20),
                21: parse(record([file_name(5, "e.txt"), nonresident(0x80, bytes(1), 0, 2**64 - 1, 0)]), 21)}
        tree = ntfs.build_tree(recs, 4096)
        self.assertTrue(tree[20].complete and tree[21].complete)

    def test_reused_parent_gives_no_path(self):
        recs = {5: parse(record([file_name(5, ".")], is_dir=True), 5),
                64: parse(record([file_name(5, "Users")], is_dir=True, seq=2), 64),
                65: parse(record([file_name(64, "a.txt", pseq=1)]), 65),
                66: parse(record([file_name(64, "b.txt", pseq=2)]), 66)}
        tree = ntfs.build_tree(recs, 4096)
        self.assertIsNone(tree[65].path)
        self.assertEqual(tree[66].path, "Users/b.txt")

    def test_prefers_win32_name(self):
        recs = {5: parse(record([file_name(5, ".")], is_dir=True), 5),
                30: parse(record([file_name(5, "PROGRA~1", 2), file_name(5, "Program Files", 1)],
                                 is_dir=True), 30)}
        self.assertEqual(ntfs.build_tree(recs, 4096)[30].path, "Program Files")

    def test_paths_and_missing_parent(self):
        recs = {5: parse(record([file_name(5, ".")], is_dir=True), 5),
                64: parse(record([file_name(5, "Users")], is_dir=True), 64),
                65: parse(record([file_name(64, "a.txt")]), 65),
                66: parse(record([file_name(70, "lost.txt")]), 66)}
        tree = ntfs.build_tree(recs, 4096)
        self.assertEqual(tree[65].path, "Users/a.txt")
        self.assertTrue(tree[64].is_dir)
        self.assertIsNone(tree[66].path)

    def test_deleted_excluded(self):
        recs = {5: parse(record([file_name(5, ".")], is_dir=True), 5),
                80: parse(record([file_name(5, "gone.txt")], in_use=False), 80)}
        self.assertNotIn(80, ntfs.build_tree(recs, 4096))

    def test_index_allocation_runs(self):
        r = parse(record([file_name(5, "Users"),
                          nonresident(0xA0, bytes([0x11, 2, 50, 0]), 0, 1, 8192, "$I30")], is_dir=True))
        self.assertEqual(r.index_runs, [(50, 2)])

    def test_runs_to_ranges(self):
        runs = [(10, 2), (None, 1), (20, 2)]
        self.assertEqual(ntfs.runs_to_ranges(runs, 1000, 4096),
                         [(1000 + 10 * 4096, 8192), (1000 + 20 * 4096, 8192)])
        self.assertEqual(ntfs.runs_to_ranges(runs, 0, 4096, limit=4096 * 3 + 100),
                         [(10 * 4096, 8192), (20 * 4096, 100)])

    def write_mft(self, path, rec, count):
        with open(path, "wb") as f:
            for _ in range(count // 1000):
                f.write(rec * 1000)
            f.write(rec * (count % 1000))

    def test_read_mft_counts_unreadable(self):
        geo = disk.NtfsGeometry(512, 4096, 0, 0, 1024, 1 << 20)
        with tempfile.TemporaryDirectory() as tmp:
            p = os.path.join(tmp, "img")
            self.write_mft(p, record([file_name(5, "a.txt")]), 16)
            img = disk.Image(p)
            try:
                recs, bad = ntfs.read_mft(img, 0, geo, [(0, 2), (None, 1), (3, 1)],
                                          lambda off, size: not (off < 2048 and off + size > 1024))
            finally:
                img.close()
        self.assertEqual(bad, 1 + 4)  # record 1 unreadable, sparse run = 4 records
        self.assertEqual(sorted(recs), [0, 2, 3, 4, 5, 6, 7, 12, 13, 14, 15])

    def test_read_mft_stops_at_data_size(self):
        # ntfs-3g grows $MFT one record at a time: the last cluster's tail holds no record
        geo = disk.NtfsGeometry(512, 4096, 0, 0, 1024, 1 << 20)
        with tempfile.TemporaryDirectory() as tmp:
            p = os.path.join(tmp, "img")
            self.write_mft(p, record([file_name(5, "a.txt")]), 3)
            with open(p, "ab") as f:
                f.write(bytes(1024))
            img = disk.Image(p)
            try:
                recs, bad = ntfs.read_mft(img, 0, geo, [(0, 1)], lambda off, size: True, size=3 * 1024)
            finally:
                img.close()
        self.assertEqual((sorted(recs), bad), ([0, 1, 2], 0))

    def test_read_mft_speed(self):
        n = 300_000
        geo = disk.NtfsGeometry(512, 4096, 0, 0, 1024, 1 << 30)
        with tempfile.TemporaryDirectory() as tmp:
            p = os.path.join(tmp, "img")
            self.write_mft(p, record([file_name(5, "a.txt"), resident(0x80, b"x" * 100)]), n)
            img = disk.Image(p)
            try:
                t = time.monotonic()
                recs, bad = ntfs.read_mft(img, 0, geo, [(0, n // 4)], lambda off, size: True)
                elapsed = time.monotonic() - t
            finally:
                img.close()
        self.assertEqual((len(recs), bad), (n, 0))
        self.assertLess(elapsed, 60)


if __name__ == "__main__":
    unittest.main()
