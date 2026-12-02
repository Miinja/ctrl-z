import contextlib
import importlib.util
import io
import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPTS = os.path.join(HERE, "..", "scripts")
sys.path[:0] = [SCRIPTS, HERE]  # HERE: the NTFS builders of test_disk and test_ntfs
from rescue import ddmap, disk
from test_disk import mbr, ntfs_boot
from test_ntfs import file_name, nonresident, record, resident

_spec = importlib.util.spec_from_file_location("ctrlz_plan", os.path.join(SCRIPTS, "ctrlz-plan.py"))
plan = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(plan)

LISTS = os.path.join(SCRIPTS, "rescue")


class PlanTest(unittest.TestCase):
    def test_profile_filter(self):
        pats = plan.load_list(os.path.join(LISTS, "profile-exclude.txt"))
        cases = {
            "Users/Ana/Documents/a.docx": True,
            "Users/Ana/AppData/Local/Temp/x.tmp": False,
            "Users/Ana/AppData/Local/Google/Chrome/User Data/Default/Cache/Cache_Data/f_01": False,
            "Users/Ana/AppData/Roaming/Mozilla/Firefox/Profiles/p/places.sqlite": True,
            "Users/Ana/AppData/Local/Google/Chrome/User Data/Default/Login Data": True,
            "Users/Ana/AppData/Local/Microsoft/Outlook/ana.ost": True,
            "Users/Ana/AppData/Local/Google/Chrome/User Data/ShaderCache/data_1": False,
            "Users/Ana/AppData/Local/NVIDIA/DXCache/a.nvph": False,
            "Users/Ana/AppData/Local/NVIDIA/settings.xml": True,
            "Users/Public/Music/a.mp3": False,
            "Windows/a.txt": False,
        }
        for path, keep in cases.items():
            self.assertEqual(plan.profile_match(path, pats), keep, path)

    def test_media_filter(self):
        exts = set(plan.load_list(os.path.join(LISTS, "media-extensions.txt")))
        self.assertTrue(plan.is_media("x/IMG_0001.JPG", exts))
        self.assertTrue(plan.is_media("x/notes.TXT", exts))
        self.assertFalse(plan.is_media("x/setup.exe", exts))
        self.assertTrue(plan.is_media("DSC01.ARW", exts))  # unknown path: the name is enough

    def test_bands(self):
        self.assertEqual([plan.band(s) for s in (999_999, 1_000_000, 50_000_000, 50_000_001)],
                         [1, 2, 2, 3])

    def test_bitmap_to_ranges(self):
        mib = 1 << 20
        self.assertEqual(plan.bitmap_to_ranges(bytes([0b00000101, 0xFF]), 4096, mib),
                         [(mib, 4096), (mib + 8192, 4096), (mib + 32768, 32768)])

    def test_map_matches_ddmap(self):
        blocks = [(0, 100, "+"), (100, 50, "?"), (150, 50, "-"), (200, 100, "+")]
        m = plan.Map(blocks)
        for s, n in [(0, 100), (0, 101), (90, 20), (200, 100), (250, 60), (310, 5), (150, 10)]:
            self.assertEqual(m.finished(s, n), ddmap.is_finished(blocks, s, n), (s, n))
        self.assertEqual(m.parts([(50, 200)], "?"), [(100, 50)])
        self.assertEqual(m.parts([(50, 200)], "?*/-"), [(100, 50), (150, 50)])

    def test_plan_files_flow(self):
        # 3 files on a volume at 1 MiB with 4 KiB clusters; part of the disk already read
        mib, cs = 1 << 20, 4096
        blocks = [(0, 2 * mib, "+"), (2 * mib, 98 * mib, "?")]
        m = plan.Map(blocks)
        small = plan.ntfs.FileEntry(30, "Users/Ana/a.txt", False, 5000, [(10, 2)], [], True)  # already read
        mid = plan.ntfs.FileEntry(31, "Users/Ana/b.jpg", False, 2_000_000, [(1000, 489)], [], True)
        big = plan.ntfs.FileEntry(32, "Users/Ana/c.mkv", False, 60_000_000, [(2000, 20000)], [], False)
        items = [(e.path, e.size, plan.ntfs.runs_to_ranges(e.runs, mib, cs, limit=e.size), e.complete)
                 for e in (small, mid, big)]
        bands, rows, incomplete = plan.plan_files(items, m)
        self.assertEqual(rows, [("Users/Ana/a.txt", 5000, 1, True), ("Users/Ana/b.jpg", 2_000_000, 2, True),
                                ("Users/Ana/c.mkv", 60_000_000, 3, False)])
        self.assertEqual(bands[1], [])  # inside the area already "+"
        self.assertEqual(bands[2], [(mib + 1000 * cs, 2_000_000)])  # cut to the file size
        self.assertEqual(bands[3], [(mib + 2000 * cs, 60_000_000)])
        self.assertEqual(incomplete, 1)

    def test_file_ranges_missing_first_piece(self):
        # the VCN-0 $DATA piece is in a missing extension record: size unknown, keep the known runs
        e = plan.ntfs.FileEntry(40, "x", False, 0, [(10, 2)], [], False)
        self.assertEqual(plan.file_ranges(e, VOLUME, GEO), [(VOL + 10 * CS, 2 * CS)])

    def test_ranges_clamped_to_volume(self):
        # a corrupted record must not send ddrescue outside its volume
        e = plan.ntfs.FileEntry(40, "x", False, 100 * CS, [(-300, 2), (60, 8), (200, 2)], [], True)
        self.assertEqual(plan.file_ranges(e, VOLUME, GEO), [(VOL + 60 * CS, 4 * CS)])
        e.other_runs = [(0x80, "$SDS", [(62, 4)])]
        self.assertEqual(plan.attr_ranges(e, VOLUME, GEO, lambda typ, name: True), [(VOL + 62 * CS, 2 * CS)])


CS, VOL = 4096, 1 << 20  # synthetic volume: MBR partition at 1 MiB, 64 clusters of 4 KiB
SECTORS = (VOL + 64 * CS) // 512


def sector(lcn):
    return (VOL + lcn * CS) // 512


VOLUME = disk.Volume(VOL, 64 * CS, True)
GEO = disk.NtfsGeometry(512, CS, 8, 2, 1024, 64 * CS // 512 - 1)
BAD = set(range(sector(22), sector(23)))  # cluster 22 (Ana's directory index) cannot be read


def run1(lcn, n=1):
    return bytes([0x11, n, lcn, 0])


def synthetic_image(path, mft_ext=True):
    """Fragmented $MFT: records 0-31 at clusters 8-15, records 32-63 at 48-55; the second
    $DATA piece lives in extension record 20 (dropped when mft_ext is False)."""
    data = resident(0x80, b"")
    recs = {
        0: record([nonresident(0x20, run1(58), 0, 0, 100), nonresident(0x80, run1(8, 8), 0, 7, 64 * 1024)]),
        20: record([nonresident(0x80, run1(48, 8), 8, 15, 0)], base=0),
        2: record([data]), 3: record([data]), 4: record([data]), 10: record([data]),
        8: record([data, nonresident(0x80, run1(56), 0, 0, CS, "$Bad")]),  # never read on purpose
        9: record([nonresident(0x80, run1(50), 0, 0, CS, "$SDS")]),  # $Secure: needed to mount
        24: record([file_name(5, "$UsnJrnl"), nonresident(0x80, run1(57), 0, 0, CS, "$J")]),  # skipped
        34: record([file_name(17, "w.dll"), nonresident(0x80, bytes([0x01, 3, 0]), 0, 2, 10000, alloc=3 * CS),
                    nonresident(0x80, run1(61), 0, 0, 3000, "WofCompressedData")]),  # WOF file
        5: record([file_name(5, "."), nonresident(0xA0, run1(20), 0, 0, CS, "$I30")], is_dir=True),
        6: record([nonresident(0x80, run1(30), 0, 0, 8, alloc=CS)]),
        16: record([file_name(5, "Users"), nonresident(0xA0, run1(21), 0, 0, CS, "$I30")], is_dir=True),
        17: record([file_name(16, "Ana"), nonresident(0xA0, run1(22), 0, 0, CS, "$I30")], is_dir=True),
        18: record([file_name(17, "a.jpg"), nonresident(0x80, run1(40, 2), 0, 1, 5000, alloc=2 * CS)]),
        19: record([file_name(5, "b.txt"), nonresident(0x80, run1(44), 0, 0, 100, alloc=CS)]),
        33: record([file_name(17, "c.docx"), nonresident(0x80, run1(60), 0, 0, 300, alloc=CS)]),
    }
    if not mft_ext:
        del recs[20]
    img = bytearray(SECTORS * 512)
    img[:512] = mbr([(0x07, VOL // 512, 64 * CS // 512)])
    img[VOL:VOL + 512] = ntfs_boot(spc=8, mft=8, mirr=2, rec=0xF6, total=64 * CS // 512 - 1)
    for i, r in recs.items():
        at = VOL + (8 * CS + i * 1024 if i < 32 else 48 * CS + (i - 32) * 1024)
        img[at:at + 1024] = r
        if i < 4:
            img[VOL + 2 * CS + i * 1024:VOL + 2 * CS + (i + 1) * 1024] = r
    img[VOL + 30 * CS:VOL + 30 * CS + 2] = bytes([0xFF, 0xFF])  # clusters 0-15 in use
    with open(path, "wb") as f:
        f.write(img)


def write_map(path, status):
    with open(path, "w") as f:
        f.write("0x00000000 ? 1\n")
        i = 0
        while i < len(status):
            j = i
            while j < len(status) and status[j] == status[i]:
                j += 1
            f.write(f"0x{i * 512:X} 0x{(j - i) * 512:X} {status[i]}\n")
            i = j


def fake_ddrescue(domain, status):
    for p, n, st in ddmap.read_mapfile(domain):
        if st == "+":
            for s in range(p // 512, (p + n) // 512):
                if status[s] == "?":
                    status[s] = "-" if s in BAD else "+"


class SyntheticFlowTest(unittest.TestCase):
    def call(self, *args):
        with contextlib.redirect_stdout(io.StringIO()) as out:
            code = plan.main(list(args))
        return code, out.getvalue()

    def metadata_loop(self, img, mapf, out, status):
        codes = []
        for _ in range(12):
            write_map(mapf, status)
            code, text = self.call("metadata", img, mapf, out)
            codes.append(code)
            if code != 10:
                break
            fake_ddrescue(os.path.join(out, "metadata.domain"), status)
        return codes, text

    def test_metadata_loop_then_targets(self):
        with tempfile.TemporaryDirectory() as tmp:
            img, mapf, out = (os.path.join(tmp, n) for n in ("img", "map", "out"))
            synthetic_image(img)
            status = ["?"] * SECTORS
            codes, text = self.metadata_loop(img, mapf, out, status)
            self.assertEqual(codes[-1], 0, codes)
            # MBR, boot sector, MFT head, MFT part 1 + system files, MFT part 2 (from record 20), indexes, done
            self.assertEqual(len(codes), 7)
            self.assertEqual(status[sector(48)], "+")  # second MFT fragment requested and read
            self.assertNotIn("Incomplete MFT", text)
            self.assertIn("Steps skipped (unreadable area): 1", text)  # Ana's index
            self.assertFalse(os.path.exists(os.path.join(out, "metadata.domain")))
            self.assertEqual(status[sector(20)], "+")  # root index read
            self.assertEqual(status[sector(40)], "?")  # file data not read yet
            self.assertEqual(status[sector(58)], "+")  # $MFT's non-resident attribute list
            self.assertEqual(status[sector(50)], "+")  # $Secure:$SDS
            self.assertEqual(status[sector(56)], "?")  # $BadClus:$Bad never
            self.assertEqual(status[sector(57)], "?")  # $UsnJrnl:$J skipped
            self.assertEqual(status[sector(61)], "?")  # WOF content: a file's data, not metadata

            self.assertEqual(self.call("profile", img, mapf, out)[0], 0)
            with open(os.path.join(out, "profile-files.tsv"), encoding="utf-8") as f:
                self.assertEqual(sorted(f.read().splitlines()),
                                 ["vol1/Users/Ana/a.jpg\t5000\t1\tcomplete",
                                  "vol1/Users/Ana/c.docx\t300\t1\tcomplete",
                                  "vol1/Users/Ana/w.dll\t10000\t1\tcomplete"])
            dom = ddmap.read_mapfile(os.path.join(out, "profile-1.domain"))
            self.assertEqual([b[:2] for b in dom if b[2] == "+"],  # whole sectors, WOF content included
                             [(VOL + 40 * CS, 5120), (VOL + 60 * CS, 512), (VOL + 61 * CS, CS)])
            self.assertFalse(os.path.exists(os.path.join(out, "profile-2.domain")))

            self.assertEqual(self.call("media", img, mapf, out)[0], 0)
            with open(os.path.join(out, "media-files.tsv"), encoding="utf-8") as f:
                self.assertEqual(sorted(f.read().splitlines()),
                                 ["vol1/Users/Ana/a.jpg\t5000\t1\tcomplete",
                                  "vol1/Users/Ana/c.docx\t300\t1\tcomplete", "vol1/b.txt\t100\t1\tcomplete"])

            # a.jpg failed: still in the domain (a later retry may read it), not counted "to read"
            for s in range(sector(40), sector(42)):
                status[s] = "-"
            write_map(mapf, status)
            code, text = self.call("profile", img, mapf, out)
            self.assertIn("Band 1: 4.6 kB to read", text)  # c.docx 512 B + w.dll 4096 B
            dom = ddmap.read_mapfile(os.path.join(out, "profile-1.domain"))
            self.assertIn((VOL + 40 * CS, 5120, "+"), dom)

            self.assertEqual(self.call("used", img, mapf, out)[0], 0)
            dom = ddmap.read_mapfile(os.path.join(out, "used.domain"))
            todo = [b[:2] for b in dom if b[2] == "+"]
            self.assertEqual(sum(n for _, n in todo), 16 * CS - status[sector(0):sector(16)].count("+") * 512)

    def test_mft_missing_extension_reported(self):
        with tempfile.TemporaryDirectory() as tmp:
            img, mapf, out = (os.path.join(tmp, n) for n in ("img", "map", "out"))
            synthetic_image(img, mft_ext=False)
            status = ["?"] * SECTORS
            codes, text = self.metadata_loop(img, mapf, out, status)
            self.assertEqual(codes[-1], 0, codes)
            self.assertIn("Incomplete MFT (missing piece, files may be missing): 1 volume(s)", text)
            code, text = self.call("profile", img, mapf, out)
            self.assertIn("Incomplete MFT", text)
            with open(os.path.join(out, "profile-files.tsv"), encoding="utf-8") as f:
                self.assertEqual(f.read(), "vol1/Users/Ana/a.jpg\t5000\t1\tcomplete\n")

    def test_new_job(self):
        # neither the image nor the mapfile exists yet; the tool never opens the source disk
        with tempfile.TemporaryDirectory() as tmp:
            img, mapf, out = (os.path.join(tmp, n) for n in ("img", "map", "out"))
            code, text = self.call("metadata", img, mapf, out)
            self.assertEqual(code, 1)
            self.assertIn("ctrlz plan init", text)
            self.assertNotIn("Errno", text)
            self.assertEqual(self.call("init", str(SECTORS * 512), mapf)[0], 0)
            self.assertEqual(ddmap.read_mapfile(mapf), [(0, SECTORS * 512, "?")])
            self.assertEqual(self.call("metadata", img, mapf, out)[0], 10)  # missing image: zeros
            dom = ddmap.read_mapfile(os.path.join(out, "metadata.domain"))
            self.assertEqual([b[:2] for b in dom if b[2] == "+"], [(0, 1 << 20)])
            write_map(mapf, ["+"] * SECTORS)
            for mode in ("profile", "media", "used"):
                self.assertEqual(self.call(mode, img, mapf, out)[0], 2, mode)

    def test_init_refuses_overwrite_and_bad_size(self):
        with tempfile.TemporaryDirectory() as tmp:
            mapf, other = os.path.join(tmp, "map"), os.path.join(tmp, "other")
            self.assertEqual(self.call("init", "4096", mapf)[0], 0)
            code, text = self.call("init", "8192", mapf)
            self.assertEqual(code, 1)
            self.assertIn("already exists", text)
            self.assertEqual(ddmap.read_mapfile(mapf), [(0, 4096, "?")])
            for bad in ("0", "-5", "abc"):
                self.assertEqual(self.call("init", bad, other)[0], 1, bad)
            self.assertFalse(os.path.exists(other))
            self.assertEqual(self.call("init", "4096")[0], 1)

    def test_not_ntfs(self):
        with tempfile.TemporaryDirectory() as tmp:
            img, mapf = os.path.join(tmp, "img"), os.path.join(tmp, "map")
            with open(img, "wb") as f:
                f.write(bytes(4096))
            write_map(mapf, ["+"] * 8)
            self.assertEqual(self.call("metadata", img, mapf, tmp)[0], 2)
            self.assertEqual(self.call("profile", img, mapf, tmp)[0], 2)
            self.assertEqual(self.call("bogus", img, mapf, tmp)[0], 1)


if __name__ == "__main__":
    unittest.main()
