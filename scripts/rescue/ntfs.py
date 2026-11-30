"""NTFS MFT reading: records, runlists and the directory tree (standard library only)."""
import struct
from dataclasses import dataclass, field
from typing import Callable, Optional

Run = tuple  # (LCN or None for a sparse run, length in clusters)

REF_MASK = (1 << 48) - 1
FILE_NAME, DATA, INDEX_ALLOCATION, END = 0x30, 0x80, 0xA0, 0xFFFFFFFF
ROOT = 5
CHUNK = 4 << 20  # MFT bytes read per Image.read call


def parse_runlist(data):
    runs, pos, lcn = [], 0, 0
    while pos < len(data) and data[pos]:
        len_size, off_size = data[pos] & 0x0F, data[pos] >> 4
        pos += 1
        if not len_size or pos + len_size + off_size > len(data):
            break  # corrupt or truncated runlist
        length = int.from_bytes(data[pos:pos + len_size], "little")
        pos += len_size
        if off_size:
            lcn += int.from_bytes(data[pos:pos + off_size], "little", signed=True)
            runs.append((lcn, length))
        else:
            runs.append((None, length))
        pos += off_size
    return runs


def apply_fixups(rec, sector_size):
    usa_ofs, count = struct.unpack_from("<HH", rec, 4)
    # NTFS fixups stride 512 bytes even on 4Kn disks
    stride = sector_size if (count - 1) * sector_size == len(rec) else 512
    if count < 2 or (count - 1) * stride != len(rec) or usa_ofs + 2 * count > len(rec):
        return False
    usn = rec[usa_ofs:usa_ofs + 2]
    for i in range(1, count):
        end = i * stride
        if rec[end - 2:end] != usn:
            return False
        rec[end - 2:end] = rec[usa_ofs + 2 * i:usa_ofs + 2 * i + 2]
    return True


@dataclass
class Record:
    index: int
    base: int
    in_use: bool
    is_dir: bool
    names: list = field(default_factory=list)  # (parent reference, name, namespace)
    data_size: int = 0
    data_runs: list = field(default_factory=list)
    index_runs: list = field(default_factory=list)
    data_vcn: int = 0  # start VCN of this record's first $DATA piece, orders extension records
    index_vcn: int = 0


def _name(a):
    n, off = a[9], struct.unpack_from("<H", a, 10)[0]
    return a[off:off + 2 * n].decode("utf-16-le", "replace")


def _parse(rec, index):
    first, flags = struct.unpack_from("<HH", rec, 20)
    base = struct.unpack_from("<Q", rec, 32)[0] & REF_MASK
    r = Record(index, base, bool(flags & 1), bool(flags & 2))
    seen_data = seen_index = False
    off = first
    while True:
        typ, length = struct.unpack_from("<II", rec, off)
        if typ == END:
            return r
        if length < 16 or off + length > len(rec):
            return None  # damaged attribute: undecodable rather than silently missing runs
        a = rec[off:off + length]
        off += length
        nonres = a[8]
        if typ == FILE_NAME and not nonres:
            vlen, voff = struct.unpack_from("<IH", a, 16)
            v = a[voff:voff + vlen]
            parent = struct.unpack_from("<Q", v, 0)[0] & REF_MASK
            r.names.append((parent, v[66:66 + 2 * v[64]].decode("utf-16-le", "replace"), v[65]))
        elif typ == DATA and a[9] == 0:
            if not nonres:
                r.data_size = struct.unpack_from("<I", a, 16)[0]
                continue
            vcn, _, run_off = struct.unpack_from("<QQH", a, 16)
            if vcn == 0:
                r.data_size = struct.unpack_from("<Q", a, 48)[0]
            if not seen_data:
                r.data_vcn, seen_data = vcn, True
            r.data_runs += parse_runlist(a[run_off:])
        elif typ == INDEX_ALLOCATION and nonres and _name(a) == "$I30":
            vcn, _, run_off = struct.unpack_from("<QQH", a, 16)
            if not seen_index:
                r.index_vcn, seen_index = vcn, True
            r.index_runs += parse_runlist(a[run_off:])


def parse_record(buf, index, sector_size) -> Optional[Record]:
    if buf[:4] != b"FILE":  # also rejects an all-zero buffer
        return None
    rec = bytearray(buf)
    if not apply_fixups(rec, sector_size):
        return None
    try:
        return _parse(rec, index)
    except (struct.error, IndexError):
        return None


@dataclass
class FileEntry:
    index: int
    path: Optional[str]
    is_dir: bool
    size: int
    runs: list
    index_runs: list


def _best_name(names):
    rank = {1: 0, 3: 0, 0: 1, 2: 2}  # Win32 first, then POSIX, DOS only as a last resort
    return min(names, key=lambda n: rank.get(n[2], 3), default=None)


def build_tree(records):
    ext = {}
    for r in records.values():
        if r.base and r.in_use:
            ext.setdefault(r.base, []).append(r)
    entries, names = {}, {}
    for i, r in records.items():
        if r.base or not r.in_use:
            continue
        parts = [r] + ext.get(i, [])
        by_data = sorted(parts, key=lambda p: p.data_vcn)
        by_index = sorted(parts, key=lambda p: p.index_vcn)
        entries[i] = FileEntry(i, None, r.is_dir, max(p.data_size for p in parts),
                               [run for p in by_data for run in p.data_runs],
                               [run for p in by_index for run in p.index_runs])
        names[i] = _best_name([n for p in parts for n in p.names])
    paths = {ROOT: ""} if ROOT in entries else {}
    for i, e in entries.items():
        chain, cur = [], i
        while cur not in paths:
            n = names.get(cur)
            if n is None or cur in chain:
                break  # unnamed, missing parent or a loop
            chain.append(cur)
            cur = n[0]
            if cur != ROOT and (cur not in entries or not entries[cur].is_dir):
                cur = None  # missing parent or a reused record that is no longer a folder
                break
        base = paths.get(cur)
        for j in reversed(chain):
            base = None if base is None else (base + "/" if base else "") + names[j][1]
            paths[j] = base
        e.path = paths.get(i)
    return entries


def _pieces(extents, start, size):
    """(disk offset or None, length) pieces covering MFT bytes [start, start + size)."""
    out, end = [], start + size
    for s, disk, n in extents:
        lo, hi = max(s, start), min(s + n, end)
        if lo < hi:
            out.append((None if disk is None else disk + lo - s, hi - lo))
    return out


def read_mft(img, vol_start, geo, mft_runs, readable: Callable[[int, int], bool]):
    extents, pos = [], 0
    for lcn, n in mft_runs:
        extents.append((pos, None if lcn is None else vol_start + lcn * geo.cluster_size,
                        n * geo.cluster_size))
        pos += n * geo.cluster_size
    rs = geo.record_size
    chunk = CHUNK - CHUNK % rs
    records, bad = {}, 0

    def ok(pieces):
        return all(d is not None and readable(d, n) for d, n in pieces)

    for start in range(0, pos - pos % rs, chunk):
        size = min(chunk, pos - pos % rs - start)
        pieces = _pieces(extents, start, size)
        data = b"".join(bytes(n) if d is None else img.read(d, n) for d, n in pieces)
        whole = ok(pieces)  # common case: one readable check per chunk
        for i in range(0, size, rs):
            idx = (start + i) // rs
            r = None
            if whole or ok(_pieces(extents, start + i, rs)):
                r = parse_record(data[i:i + rs], idx, geo.bytes_per_sector)
            if r is None:
                bad += 1
            else:
                records[idx] = r
    return records, bad


def runs_to_ranges(runs, vol_start, cluster_size, limit=None):
    out, pos = [], 0
    for lcn, n in runs:
        size = n * cluster_size
        if limit is not None:
            size = min(size, limit - pos)
            if size <= 0:
                break
        if lcn is not None:
            out.append((vol_start + lcn * cluster_size, size))
        pos += size
    return out
