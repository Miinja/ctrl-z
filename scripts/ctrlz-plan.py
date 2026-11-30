#!/usr/bin/env python3
"""Rescue priorities: write ddrescue domain mapfiles for a failing disk (read-only).

  ctrlz-plan.py init <disk size in bytes> <mapfile>
  ctrlz-plan.py <metadata|profile|media|used> <image> <mapfile> <output folder>

  init      new job: writes an all-"?" mapfile of the disk's size (`blockdev --getsize64`);
            never overwrites one. The tool never opens the source disk.

Then run between `ddrescue -m <domain>` passes, always on the same image and mapfile
(an image ddrescue has not created yet reads as zeros):
  metadata  call in a loop until exit 0: partition table, NTFS boot sectors, MFT,
            system files needed to mount, directory indexes, the other non-resident
            attributes of every file (attribute lists, $Secure:$SDS, $BITMAP, ...)
  profile   files under Users/<name>/, minus profile-exclude.txt, in 3 size bands
  media     files whose extension is in media-extensions.txt, in 3 size bands
  used      clusters in use according to each volume's $Bitmap

Exit codes: 0 plan written (metadata: nothing more to read), 10 metadata still has
areas to read (domain written), 2 no readable NTFS volume (usual clone), 1 usage error.
"Readable" means finished ("+") in the mapfile. metadata requests only never-tried ("?")
areas, so it never asks again for an area that already failed. profile, media and used
request every area not finished (a later retry pass may still read a failed one), but
the sizes "to read" they print count never-tried areas only.
"""
import fnmatch
import os
import re
import sys
from bisect import bisect_right

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from rescue import ddmap, disk, ntfs  # noqa: E402

LANG = os.environ.get("CR_LANG", "en")
LISTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "rescue")
MIB = 1 << 20
SYSTEM_FILES = (2, 3, 4, 6, 9, 10)  # $LogFile $Volume $AttrDef $Bitmap $Secure $UpCase; never 8 $BadClus
BADCLUS = 8
WOF = "WofCompressedData"  # content of a WOF-compressed file; its unnamed $DATA is sparse
NOT_PROFILES = {"default", "default user", "public", "all users"}
FAILED = "*/-"


def t(fr, en):
    return fr if LANG == "fr" else en


def say(fr, en):
    print(t(fr, en))


def human(n):
    for unit_fr, unit_en, div in (("Go", "GB", 1e9), ("Mo", "MB", 1e6), ("ko", "kB", 1e3)):
        if n >= div:
            return f"{n / div:.1f} {t(unit_fr, unit_en)}"
    return f"{n} {t('o', 'B')}"


class Map:
    """Mapfile blocks with bisect lookups (ddmap's helpers scan every block)."""

    def __init__(self, blocks):
        self.blocks = sorted(blocks)
        self.starts = [b[0] for b in self.blocks]

    def _from(self, start):
        return max(bisect_right(self.starts, start) - 1, 0)

    def finished(self, start, size):
        end, covered, i = start + size, start, self._from(start)
        while covered < end:
            if i >= len(self.blocks):
                return False
            p, n, st = self.blocks[i]
            i += 1
            if p + n <= covered:
                continue
            if p > covered or st != "+":
                return False
            covered = p + n
        return True

    def parts(self, ranges, statuses):
        """Pieces of `ranges` lying in blocks whose status is in `statuses`."""
        out = []
        for start, size in ranges:
            end, i = start + size, self._from(start)
            while i < len(self.blocks) and self.blocks[i][0] < end:
                p, n, st = self.blocks[i]
                lo, hi = max(p, start), min(p + n, end)
                if st in statuses and lo < hi:
                    out.append((lo, hi - lo))
                i += 1
        return out


def load_list(path):
    with open(path, encoding="utf-8") as f:
        return [s.lower() for s in (line.strip() for line in f) if s and not s.startswith("#")]


def profile_match(path, patterns):
    parts = path.split("/")
    if len(parts) < 3 or parts[0].lower() != "users" or parts[1].lower() in NOT_PROFILES:
        return False
    rel = "/".join(parts[2:]).lower()
    return not any(fnmatch.fnmatchcase(rel, p) for p in patterns)


def is_media(name, exts):
    base = name.rsplit("/", 1)[-1]
    return "." in base and base.rsplit(".", 1)[1].lower() in exts


def band(size):
    return 1 if size < 1_000_000 else 2 if size <= 50_000_000 else 3


def bitmap_to_ranges(bitmap, cluster_size, vol_start):
    """Clusters set in an NTFS $Bitmap (low bit = first cluster of each byte) as absolute ranges."""
    out = []

    def add(cluster, count):
        start, size = vol_start + cluster * cluster_size, count * cluster_size
        if out and out[-1][0] + out[-1][1] == start:
            out[-1] = (out[-1][0], out[-1][1] + size)
        else:
            out.append((start, size))

    # runs of 0x00/0xFF bytes in one step: a large volume's bitmap has hundreds of millions of bits
    for m in re.finditer(rb"\xff+|[^\x00\xff]", bitmap):
        b = m.group()
        if b[0] == 0xFF:
            add(m.start() * 8, len(b) * 8)
        else:
            for bit in range(8):
                if b[0] >> bit & 1:
                    add(m.start() * 8 + bit, 1)
    return out


def plan_files(items, m):
    """items: (label, size, ranges cut to the size, complete). Returns bands, TSV rows, incomplete count."""
    bands, rows, incomplete = {1: [], 2: [], 3: []}, [], 0
    for label, size, ranges, complete in items:
        b = band(size)
        bands[b] += m.parts(ranges, "?" + FAILED)  # everything not already "+"
        rows.append((label, size, b, complete))
        incomplete += not complete
    return bands, rows, incomplete


# --- NTFS -------------------------------------------------------------------------------

def ntfs_volumes(img, m, volumes):
    out = []
    for v in volumes:
        if v.ntfs and m.finished(v.start, disk.SECTOR):
            geo = disk.ntfs_geometry(img.read(v.start, disk.SECTOR))
            if geo:
                out.append((v, geo))
    return out


def first16(v, geo, lcn):
    return v.start + lcn * geo.cluster_size, 16 * geo.record_size


def _first_records(img, m, v, geo, lcn, keep):
    clusters = -(-16 * geo.record_size // geo.cluster_size)  # records may be smaller than clusters
    recs, _ = ntfs.read_mft(img, v.start, geo, [(lcn, clusters)], m.finished)
    return {i: r for i, r in recs.items() if i < keep}


def system_tree(img, m, v, geo):
    """Entries of records 0..15 (records 0..3 from $MFTMirr when the MFT copy is unreadable)."""
    recs = _first_records(img, m, v, geo, geo.mftmirr_lcn, 4)
    recs.update(_first_records(img, m, v, geo, geo.mft_lcn, 16))
    return ntfs.build_tree(recs, geo.cluster_size)


def vol_ranges(runs, v, geo, limit=None):
    """Absolute ranges of `runs`, cut to the volume: a corrupted record must not send
    ddrescue across unrelated areas."""
    lo, hi = v.start, v.start + v.size
    return [(max(s, lo), min(s + n, hi) - max(s, lo))
            for s, n in ntfs.runs_to_ranges(runs, v.start, geo.cluster_size, limit) if s < hi and s + n > lo]


def file_ranges(e, v, geo):
    # VCN-0 piece in a missing extension record: size unknown (0), keep every known run
    return vol_ranges(e.runs, v, geo, None if not e.complete and e.size == 0 else e.size)


def attr_ranges(e, v, geo, keep):
    """Ranges of the entry's other non-resident attributes for which keep(type, name)."""
    return [r for typ, name, runs in e.other_runs if keep(typ, name) for r in vol_ranges(runs, v, geo)]


def metadata_attr(typ, name):
    # $UsnJrnl:$J can be gigabytes; WOF content is file data, read with profile/media
    return not (typ == ntfs.DATA and name in ("$J", WOF))


def wof_attr(typ, name):
    return typ == ntfs.DATA and name == WOF


def full_tree(img, m, v, geo, mft):
    """(entries, records, unreadable record count) of the whole MFT, read where readable."""
    runs, left = [], -(-mft.size // geo.cluster_size)
    for lcn, n in mft.runs:  # the allocated tail past the data size holds no records
        if left <= 0:
            break
        runs.append((lcn, min(n, left)))
        left -= n
    records, bad = ntfs.read_mft(img, v.start, geo, runs, m.finished, mft.size)
    return ntfs.build_tree(records, geo.cluster_size), records, bad


def load_mft(img, m, v, geo, mft, need=None):
    """Reads the MFT, rebuilding $MFT from every record read so far: an extension record
    numbered 16 or more (fragmented MFT) brings more runs, read in turn.
    Returns (final $MFT entry, (entries, records, bad)), or (entry, None) while `need`
    reports pieces still to be read (metadata: the next call goes on)."""
    if need and need(file_ranges(mft, v, geo)):
        return mft, None
    while True:
        tree = full_tree(img, m, v, geo, mft)
        new = tree[0].get(0)
        if new is None or len(new.runs) <= len(mft.runs):  # runs strictly grow, or stop: always ends
            return mft, tree
        old = file_ranges(mft, v, geo)
        mft = new
        if need and need([r for r in file_ranges(mft, v, geo) if r not in old]):
            return mft, None


def say_mft_incomplete(n):
    if n:
        say(f"MFT incomplète (morceau introuvable, fichiers manquants possibles) : {n} volume(s)",
            f"Incomplete MFT (missing piece, files may be missing): {n} volume(s)")


# --- Modes --------------------------------------------------------------------------------

def mode_metadata(img, m, size, out):
    want, skipped = [], [0]

    def need(ranges):
        """Requests the never-tried parts; True while some are pending (dependents wait)."""
        ask = m.parts(ranges, "?")
        want.extend(ask)
        if not ask and m.parts(ranges, FAILED):
            skipped[0] += 1  # tried and unreadable: skipped, never asked again
        return bool(ask)

    found, bad_total, mft_incomplete = [], 0, 0
    if not need([(0, min(MIB, size))]):
        volumes = disk.find_volumes(img, size)
        pending = [need([(v.start, disk.SECTOR)]) for v in volumes]
        found = ntfs_volumes(img, m, [v for v, p in zip(volumes, pending) if not p])
    for v, geo in found:
        a = need([first16(v, geo, geo.mft_lcn)])
        b = need([first16(v, geo, geo.mftmirr_lcn)])
        if a and b:
            continue
        tree = system_tree(img, m, v, geo)
        mft = tree.get(0)
        if mft is None:
            skipped[0] += not a  # record 0 unreadable in both copies: the MFT cannot be located
            continue
        for i in SYSTEM_FILES:
            if i in tree:
                need(file_ranges(tree[i], v, geo))
            else:
                skipped[0] += not a
        mft, tree = load_mft(img, m, v, geo, mft, need)
        if tree is None:
            continue
        entries, _, bad = tree
        bad_total += bad
        mft_incomplete += not mft.complete
        need([r for e in entries.values() if e.is_dir for r in vol_ranges(e.index_runs, v, geo)])
        # ntfs-3g cannot open a file (nor mount, for $MFT's own list) without its attribute list
        need([r for e in entries.values() if e.index != BADCLUS
              for r in attr_ranges(e, v, geo, metadata_attr)])

    say(f"Volumes NTFS trouvés : {len(found)}", f"NTFS volumes found: {len(found)}")
    todo = write_plan(os.path.join(out, "metadata.domain"), want, size, m)
    say(f"Zones à lire : {human(todo)}", f"Areas to read: {human(todo)}")
    say(f"Étapes sautées (zone illisible) : {skipped[0]}", f"Steps skipped (unreadable area): {skipped[0]}")
    say(f"Enregistrements illisibles : {bad_total}", f"Unreadable records: {bad_total}")
    say_mft_incomplete(mft_incomplete)
    if todo:
        return 10
    if not found:
        say("Aucun volume NTFS lisible : pas de plan, clonage habituel.",
            "No readable NTFS volume: no plan, usual clone.")
        return 2
    return 0


def mode_files(mode, img, m, size, out, found):
    if mode == "profile":
        pats = load_list(os.path.join(LISTS, "profile-exclude.txt"))
    else:
        exts = set(load_list(os.path.join(LISTS, "media-extensions.txt")))
    items, bad_total, unknown, mft_incomplete = [], 0, 0, 0
    for n, (v, geo) in enumerate(found, 1):
        say(f"vol{n} : volume NTFS à l'octet {v.start}", f"vol{n}: NTFS volume at byte {v.start}")
        mft = system_tree(img, m, v, geo).get(0)
        if mft is None:
            say(f"Volume à {v.start} : enregistrement 0 de la MFT illisible, volume ignoré.",
                f"Volume at {v.start}: MFT record 0 unreadable, volume skipped.")
            continue
        mft, (entries, records, bad) = load_mft(img, m, v, geo, mft)
        bad_total += bad
        mft_incomplete += not mft.complete
        for e in entries.values():
            if e.is_dir:
                continue
            label = e.path
            if label is None:
                unknown += 1
                best = ntfs._best_name(records[e.index].names)
                if mode == "profile" or best is None:
                    continue
                label = "?/" + best[1]  # media: the name is enough
            if profile_match(label, pats) if mode == "profile" else is_media(label, exts):
                ranges = file_ranges(e, v, geo) + attr_ranges(e, v, geo, wof_attr)
                items.append((f"vol{n}/{label}", e.size, ranges, e.complete))
    bands, rows, incomplete = plan_files(items, m)
    with open(os.path.join(out, f"{mode}-files.tsv"), "w", encoding="utf-8") as f:
        for label, fsize, b, complete in rows:
            label = re.sub(r"[\t\r\n]", " ", label)  # names come from the disk
            f.write(f"{label}\t{fsize}\t{b}\t{'complete' if complete else 'incomplete'}\n")
    say(f"Volumes NTFS trouvés : {len(found)}", f"NTFS volumes found: {len(found)}")
    say(f"Fichiers visés : {len(rows)}", f"Files targeted: {len(rows)}")
    for b, ranges in bands.items():
        todo = write_plan(os.path.join(out, f"{mode}-{b}.domain"), ranges, size, m)
        say(f"Tranche {b} : {human(todo)} à lire", f"Band {b}: {human(todo)} to read")
    say(f"Fichiers incomplets (morceau introuvable, plages connues incluses) : {incomplete}",
        f"Incomplete files (missing piece, known ranges included): {incomplete}")
    say(f"Enregistrements illisibles : {bad_total}", f"Unreadable records: {bad_total}")
    say(f"Fichiers au chemin inconnu : {unknown}", f"Files with an unknown path: {unknown}")
    say_mft_incomplete(mft_incomplete)
    return 0


def mode_used(img, m, size, out, found):
    ranges = []
    for v, geo in found:
        bm = system_tree(img, m, v, geo).get(6)
        pieces = file_ranges(bm, v, geo) if bm is not None and bm.complete else []
        # a sparse run would shift every bit after it: only a whole, readable $Bitmap is used
        if pieces and sum(n for _, n in pieces) == bm.size and all(m.finished(s, n) for s, n in pieces):
            data = b"".join(img.read(s, n) for s, n in pieces)
            end = v.start + v.size
            ranges += [(s, min(n, end - s)) for s, n in bitmap_to_ranges(data, geo.cluster_size, v.start)
                       if s < end]
        else:
            say(f"Volume à {v.start} : $Bitmap illisible, tout le volume.",
                f"Volume at {v.start}: $Bitmap unreadable, the whole volume.")
            ranges.append((v.start, v.size))
    todo = write_plan(os.path.join(out, "used.domain"), m.parts(ranges, "?" + FAILED), size, m)
    say(f"Volumes NTFS trouvés : {len(found)}", f"NTFS volumes found: {len(found)}")
    say(f"Clusters utilisés à lire : {human(todo)}", f"Used clusters to read: {human(todo)}")
    return 0


def write_plan(path, ranges, size, m):
    """Writes the domain (whole sectors: ddrescue reads sectors) and returns its never-tried
    ("?") byte count, what a -n pass will really try to read.
    An empty plan removes the file: a stale one from an earlier call must not be used again."""
    S = disk.SECTOR
    todo = ddmap.merge_ranges([(s // S * S, -(-(s + n) // S) * S - s // S * S) for s, n in ranges])
    todo = [(s, min(s + n, size) - s) for s, n in todo if s < size]
    if todo:
        ddmap.write_domain(path, todo, size)
    else:
        try:
            os.remove(path)
        except FileNotFoundError:
            pass
    return sum(n for _, n in m.parts(todo, "?"))


def mode_init(args):
    """New job: an all-"?" mapfile covering [0, size). Never opens the source disk."""
    try:
        size, mapfile = int(args[0]), args[1]
    except (IndexError, ValueError):
        size = 0
    if len(args) != 2 or size <= 0:
        say("Usage : ctrlz plan init <taille du disque en octets> <mapfile>",
            "Usage: ctrlz plan init <disk size in bytes> <mapfile>")
        return 1
    try:
        with open(mapfile, "x") as f:  # "x": an existing mapfile records what was read, keep it
            f.write("# Mapfile written by ctrlz plan init\n0x00000000     ?               1\n"
                    f"0x00000000  0x{size:08X}  ?\n")
    except FileExistsError:
        say(f"Erreur : {mapfile} existe déjà, il n'est pas remplacé (il garde ce qui a déjà été lu).",
            f"Error: {mapfile} already exists, not replaced (it records what was already read).")
        return 1
    except OSError as e:
        say(f"Erreur : {e}", f"Error: {e}")
        return 1
    say(f"Mapfile créé : {mapfile} ({human(size)}, rien de lu)",
        f"Mapfile created: {mapfile} ({human(size)}, nothing read)")
    return 0


def main(argv):
    if argv[:1] == ["init"]:
        return mode_init(argv[1:])
    modes = ("metadata", "profile", "media", "used")
    if len(argv) != 4 or argv[0] not in modes:
        say("Usage : ctrlz plan <metadata|profile|media|used> <image> <mapfile> <dossier>\n"
            "        ctrlz plan init <taille du disque en octets> <mapfile>",
            "Usage: ctrlz plan <metadata|profile|media|used> <image> <mapfile> <folder>\n"
            "       ctrlz plan init <disk size in bytes> <mapfile>")
        return 1
    mode, image, mapfile, out = argv
    if not os.path.exists(mapfile):
        say(f"Erreur : mapfile introuvable ({mapfile}). Nouveau travail : crée-le d'abord avec "
            f"« ctrlz plan init <taille> {mapfile} » (taille : sudo blockdev --getsize64 /dev/sdX).",
            f"Error: mapfile not found ({mapfile}). New job: create it first with "
            f"`ctrlz plan init <size> {mapfile}` (size: sudo blockdev --getsize64 /dev/sdX).")
        return 1
    try:
        blocks = ddmap.read_mapfile(mapfile)
        img = disk.Image(image)
        os.makedirs(out, exist_ok=True)
    except (OSError, ValueError) as e:
        say(f"Erreur : {e}", f"Error: {e}")
        return 1
    try:
        m, size = Map(blocks), ddmap.disk_size(blocks)  # the image may be shorter than the disk
        if mode == "metadata":
            return mode_metadata(img, m, size, out)
        found = ntfs_volumes(img, m, disk.find_volumes(img, size))
        if not found:
            say("Aucun volume NTFS lisible : pas de plan, clonage habituel.",
                "No readable NTFS volume: no plan, usual clone.")
            return 2
        if mode == "used":
            return mode_used(img, m, size, out, found)
        return mode_files(mode, img, m, size, out, found)
    finally:
        img.close()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
