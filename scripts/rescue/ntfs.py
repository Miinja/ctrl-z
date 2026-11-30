"""NTFS MFT reading: records, runlists and the directory tree (standard library only)."""
import struct
from dataclasses import dataclass, field
from typing import Callable, Optional

Run = tuple  # (LCN or None for a sparse run, length in clusters)

REF_MASK = (1 << 48) - 1
ATTRIBUTE_LIST, FILE_NAME, DATA, INDEX_ALLOCATION, END = 0x20, 0x30, 0x80, 0xA0, 0xFFFFFFFF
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
    index_vcn: int = 0  # start VCN of this record's first $I30 piece, orders extension records
    seq: int = 0  # sequence number of this record
    base_seq: int = 0  # sequence number in the base reference
    parent_seqs: list = field(default_factory=list)  # sequence number of each names[i] parent
    data_pieces: list = field(default_factory=list)  # (start VCN, last VCN, runs) of each $DATA piece
    data_alloc: int = -1  # allocated size of the VCN-0 $DATA piece, -1 if not in this record
    data_resident: bool = False
    has_attr_list: bool = False
    other_runs: list = field(default_factory=list)  # (type, name, runs) of other non-resident attributes


def _name(a):
    n, off = a[9], struct.unpack_from("<H", a, 10)[0]
    return a[off:off + 2 * n].decode("utf-16-le", "replace")


def _parse(rec, index):
    first, flags = struct.unpack_from("<HH", rec, 20)
    seq = struct.unpack_from("<H", rec, 16)[0]
    base = struct.unpack_from("<Q", rec, 32)[0]
    r = Record(index, base & REF_MASK, bool(flags & 1), bool(flags & 2),
               seq=seq, base_seq=base >> 48)
    seen_index = False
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
        if typ == ATTRIBUTE_LIST:
            r.has_attr_list = True
        if typ == FILE_NAME and not nonres:
            vlen, voff = struct.unpack_from("<IH", a, 16)
            v = a[voff:voff + vlen]
            parent = struct.unpack_from("<Q", v, 0)[0]
            r.names.append((parent & REF_MASK, v[66:66 + 2 * v[64]].decode("utf-16-le", "replace"), v[65]))
            r.parent_seqs.append(parent >> 48)
        elif typ == DATA and a[9] == 0:
            if not nonres:
                r.data_size, r.data_resident = struct.unpack_from("<I", a, 16)[0], True
                continue
            vcn, last, run_off = struct.unpack_from("<qqH", a, 16)
            if vcn == 0:
                r.data_alloc, r.data_size = struct.unpack_from("<QQ", a, 40)
            runs = parse_runlist(a[run_off:])
            r.data_pieces.append((vcn, last, runs))
            r.data_runs += runs
        elif typ == INDEX_ALLOCATION and nonres and _name(a) == "$I30":
            vcn, _, run_off = struct.unpack_from("<QQH", a, 16)
            if not seen_index:
                r.index_vcn, seen_index = vcn, True
            r.index_runs += parse_runlist(a[run_off:])
        elif nonres:  # attribute list, named stream, $BITMAP, other index: ntfs-3g needs them
            run_off = struct.unpack_from("<H", a, 32)[0]
            r.other_runs.append((typ, _name(a), parse_runlist(a[run_off:])))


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
    complete: bool  # False when a $DATA piece (missing extension record, truncated runlist) is absent
    other_runs: list = field(default_factory=list)  # Record.other_runs of the base and its extensions


def _best_name(names):
    rank = {1: 0, 3: 0, 0: 1, 2: 2}  # Win32 first, then POSIX, DOS only as a last resort
    return min(names, key=lambda n: rank.get(n[2], 3), default=None)


def _data_complete(pieces, alloc, cluster_size):
    expect = 0
    for start, last, runs in pieces:
        if start != expect or sum(n for _, n in runs) != last - start + 1:
            return False
        expect = last + 1
    return alloc >= 0 and expect * cluster_size == alloc


def _is_ext(r):
    return bool(r.base or r.base_seq)  # base reference 0 with a sequence: an extension of $MFT itself


def build_tree(records, cluster_size):
    ext = {}
    for r in records.values():
        b = records.get(r.base)
        if _is_ext(r) and r.in_use and b is not None and b.seq == r.base_seq:
            ext.setdefault(r.base, []).append(r)
    entries, names, seqs = {}, {}, {}
    for i, r in records.items():
        if _is_ext(r) or not r.in_use:
            continue
        parts = [r] + ext.get(i, [])
        pieces = sorted((pc for p in parts for pc in p.data_pieces), key=lambda pc: pc[0])
        if any(p.data_resident for p in parts):
            complete = True
        elif pieces:
            complete = _data_complete(pieces, max(p.data_alloc for p in parts), cluster_size)
        else:  # no $DATA: fine, unless an attribute list says it may live in a missing extension
            complete = r.is_dir or not r.has_attr_list
        by_index = sorted(parts, key=lambda p: p.index_vcn)
        entries[i] = FileEntry(i, None, r.is_dir, max(p.data_size for p in parts),
                               [run for pc in pieces for run in pc[2]],
                               [run for p in by_index for run in p.index_runs], complete,
                               [o for p in parts for o in p.other_runs])
        names[i] = _best_name([n + (q,) for p in parts for n, q in zip(p.names, p.parent_seqs)])
        seqs[i] = r.seq
    paths = {ROOT: ""} if ROOT in entries else {}
    for i, e in entries.items():
        chain, cur = [], i
        while cur not in paths:
            n = names.get(cur)
            if n is None or cur in chain:
                cur = None  # unnamed or a loop
                break
            chain.append(cur)
            parent, _, _, pseq = n
            p = entries.get(parent)
            if p is None or not p.is_dir or seqs[parent] != pseq:
                cur = None  # missing parent, or its record was reused for something else
                break
            cur = parent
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


def read_mft(img, vol_start, geo, mft_runs, readable: Callable[[int, int], bool], size=None):
    """size: $MFT data size; records past it (tail of the last cluster) are not records."""
    extents, pos = [], 0
    for lcn, n in mft_runs:
        extents.append((pos, None if lcn is None else vol_start + lcn * geo.cluster_size,
                        n * geo.cluster_size))
        pos += n * geo.cluster_size
    if size is not None:
        pos = min(pos, size)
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
