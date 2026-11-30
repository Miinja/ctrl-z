"""End-to-end test of ctrlz-plan.py with the real ddrescue on a real NTFS image.

Needs root, ddrescue, ntfs-3g, losetup and tests/fixtures/ built by make-ntfs-fixture.sh
(tests/run.sh does all of it). Works on copies in a temp dir; the fixture is only read.
"""
import contextlib
import hashlib
import importlib.util
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
SCRIPTS = os.path.join(HERE, "..", "scripts")
PLAN = os.path.join(SCRIPTS, "ctrlz-plan.py")
FIXTURE = os.path.join(HERE, "fixtures")
DISK = os.path.join(FIXTURE, "disk.img")
sys.path.insert(0, SCRIPTS)
from rescue import disk  # noqa: E402

_spec = importlib.util.spec_from_file_location("ctrlz_plan", PLAN)
plan = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(plan)

ROOT = hasattr(os, "geteuid") and os.geteuid() == 0
TOOLS = all(shutil.which(t) for t in ("ddrescue", "ntfs-3g", "losetup", "umount"))
RESIDENT = 1024  # smaller files may live in their MFT record, read with the metadata


def write_map(path, size, bad, status):
    """ddrescue mapfile: `status` everywhere except the `bad` ranges, marked "-"."""
    blocks, pos = [], 0
    for s, n in sorted(bad):
        if s > pos:
            blocks.append((pos, s - pos, status))
        blocks.append((s, n, "-"))
        pos = s + n
    if pos < size:
        blocks.append((pos, size - pos, status))
    with open(path, "w") as f:
        f.write("# Mapfile written by test_plan_ntfs\n0x00000000     ?               1\n")
        for s, n, st in blocks:
            f.write(f"0x{s:08X}  0x{n:08X}  {st}\n")


@unittest.skipUnless(os.path.exists(DISK), "no tests/fixtures/disk.img (tests/run.sh builds it as root)")
@unittest.skipUnless(ROOT and TOOLS, "needs root with ddrescue, ntfs-3g and losetup")
class NtfsPlanTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.size = os.path.getsize(DISK)
        with open(os.path.join(FIXTURE, "manifest.tsv"), encoding="utf-8") as f:
            cls.manifest = [line.rstrip("\n").split("\t") for line in f if line.strip()]
        img = disk.Image(DISK)
        try:
            (cls.vol,) = [v for v in disk.find_volumes(img, cls.size) if v.ntfs]
            cls.geo = disk.ntfs_geometry(img.read(cls.vol.start, disk.SECTOR))
            # record numbers by path, from the original (fully readable) image
            m = plan.Map([(0, cls.size, "+")])
            mft = plan.system_tree(img, m, cls.vol, cls.geo)[0]
            mft, (entries, _, _) = plan.load_mft(img, m, cls.vol, cls.geo, mft)
            cls.mft_ranges = plan.file_ranges(mft, cls.vol, cls.geo)
            cls.records = {e.path: e.index for e in entries.values() if e.path}
            frag = [e for e in entries.values() if e.path == "Users/Ana/Documents/fragmente.dat"]
        finally:
            img.close()
        if len(frag) != 1:
            raise AssertionError("fixture: fragmente.dat not found (%d matches; %d entries, %d with a path)"
                                 % (len(frag), len(entries), len(cls.records)))
        if len(frag[0].runs) <= 1:
            raise AssertionError("fixture: fragmente.dat is not fragmented (runs: %r)" % (frag[0].runs,))

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp)
        self.copy = os.path.join(self.tmp, "copie.img")
        self.map = os.path.join(self.tmp, "copie.map")
        self.out = os.path.join(self.tmp, "plan")

    # --- helpers ------------------------------------------------------------------------

    def blank(self, bad=()):
        """A new job, as in the procedures: no image yet, the mapfile from `ctrlz plan init`."""
        code, text = self.plan("metadata")
        self.assertEqual(code, 1, text)
        self.assertIn("ctrlz plan init", text)
        code, text = self.plan("init", str(self.size), self.map)
        self.assertEqual(code, 0, text)
        if bad:  # simulated unreadable areas: marked as already failed
            write_map(self.map, self.size, bad, "?")

    def plan(self, mode, *args):
        r = subprocess.run([sys.executable, PLAN, mode, *(args or (self.copy, self.map, self.out))],
                           capture_output=True, text=True, env={**os.environ, "CR_LANG": "en"})
        self.assertNotIn("Traceback", r.stdout + r.stderr)
        return r.returncode, r.stdout

    def ddrescue(self, domain):
        # never -d: direct access does not apply to image files
        r = subprocess.run(["ddrescue", "-q", "-m", domain, DISK, self.copy, self.map],
                           capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)

    def metadata(self):
        for _ in range(12):  # the synthetic fragmented MFT took 7 calls
            code, text = self.plan("metadata")
            if code == 0:
                return text
            self.assertEqual(code, 10, text)
            self.ddrescue(os.path.join(self.out, "metadata.domain"))
        self.fail("metadata still had areas to read after 12 rounds")

    def read_bands(self, mode):
        code, text = self.plan(mode)
        self.assertEqual(code, 0, text)
        for b in (1, 2, 3):
            d = os.path.join(self.out, f"{mode}-{b}.domain")
            if os.path.exists(d):  # empty bands are not written
                self.ddrescue(d)
        return text

    @contextlib.contextmanager
    def mounted(self):
        if os.path.getsize(self.copy) < self.size:  # ddrescue does not preallocate the image
            os.truncate(self.copy, self.size)
        loop =subprocess.run(["losetup", "--find", "--show", "--read-only",
                               "--offset", str(self.vol.start), "--sizelimit", str(self.vol.size),
                               self.copy], capture_output=True, text=True, check=True).stdout.strip()
        mnt = tempfile.mkdtemp(dir=self.tmp)
        try:
            r = subprocess.run(["ntfs-3g", "-o", "ro", loop, mnt], capture_output=True, text=True)
            self.assertEqual(r.returncode, 0, "ntfs-3g on the partial copy: " + r.stdout + r.stderr)
            try:
                yield mnt
            finally:
                subprocess.run(["umount", mnt], check=True)
        finally:
            subprocess.run(["losetup", "-d", loop], check=True)

    def files(self, mnt):
        """{path: (sha256 or None if unreadable, size)} of every manifest file in the copy."""
        got = {}
        for path, _, _ in self.manifest:
            try:
                with open(os.path.join(mnt, path), "rb") as f:
                    data = f.read()
                got[path] = (hashlib.sha256(data).hexdigest(), len(data))
            except OSError:
                got[path] = (None, 0)
        return got

    def assert_intact(self, got, cats):
        bad = [p for p, sha, cat in self.manifest if cat in cats and got[p][0] != sha]
        self.assertEqual(bad, [], f"{cats} files damaged in the copy")

    def assert_unread(self, got, keep):
        """Files chosen by `keep(path, category)` must not have been read (resident ones excepted)."""
        read = [p for p, sha, cat in self.manifest
                if keep(p, cat) and got[p][1] >= RESIDENT and got[p][0] == sha]
        self.assertEqual(read, [], "files read although no plan asked for them")

    # --- tests ----------------------------------------------------------------------------

    def test_metadata_then_profile(self):
        self.blank()
        self.metadata()
        self.read_bands("profile")
        with self.mounted() as mnt:
            got = self.files(mnt)
        self.assert_intact(got, {"profile"})
        self.assert_unread(got, lambda p, cat: cat == "cache")

    def test_media_only(self):
        exts = set(plan.load_list(os.path.join(SCRIPTS, "rescue", "media-extensions.txt")))
        self.blank()
        self.metadata()
        self.read_bands("media")
        with self.mounted() as mnt:
            got = self.files(mnt)
        self.assert_intact(got, {"media"})
        self.assert_unread(got, lambda p, cat: cat == "profile" and not plan.is_media(p, exts))

    def test_metadata_stops_on_bad_area(self):
        start, size = plan.first16(self.vol, self.geo, self.geo.mft_lcn)
        self.blank(bad=[(start, size)])
        text = self.metadata()
        self.assertRegex(text, r"Steps skipped \(unreadable area\): [1-9]")
        self.assertGreaterEqual(int(re.search(r"Unreadable records: (\d+)", text)[1]), 16)

    def test_corrupt_mft_records(self):
        shutil.copyfile(DISK, self.copy)
        rs = self.geo.record_size
        offsets = [self.record_offset(self.records[p])
                   for p, _, cat in self.manifest if cat == "profile"][:20]
        self.assertEqual(len(offsets), 20)
        with open(self.copy, "r+b") as f:
            for o in offsets:
                f.seek(o)
                f.write(bytes(rs))
        write_map(self.map, self.size, [(o, rs) for o in offsets], "+")
        code, text = self.plan("profile")
        self.assertEqual(code, 0, text)
        self.assertIn("Unreadable records: 20\n", text)

    def test_used_covers_files(self):
        self.blank()
        self.metadata()
        code, text = self.plan("used")
        self.assertEqual(code, 0, text)
        used = os.path.join(self.out, "used.domain")
        if os.path.exists(used):
            self.ddrescue(used)
        with self.mounted() as mnt:
            got = self.files(mnt)
        self.assert_intact(got, {"profile", "cache", "media", "other"})

    def record_offset(self, index):
        pos = index * self.geo.record_size
        for s, n in self.mft_ranges:
            if pos < n:
                return s + pos
            pos -= n
        self.fail(f"MFT record {index} past the end of the MFT")


if __name__ == "__main__":
    unittest.main()
