"""Image access, partition discovery and NTFS boot-sector geometry."""
import struct
from typing import NamedTuple, Optional

SECTOR = 512


class Image:
    def __init__(self, path):
        try:
            self.f = open(path, "rb")
        except FileNotFoundError:
            self.f = None  # new job: ddrescue has not created the image yet, all zeros

    def read(self, offset, size):
        if self.f is None:
            return bytes(size)
        self.f.seek(offset)
        data = self.f.read(size)
        return data + b"\0" * (size - len(data))  # sparse image: zeros past the end

    def close(self):
        if self.f:
            self.f.close()


class Volume(NamedTuple):
    start: int
    size: int
    ntfs: bool


class NtfsGeometry(NamedTuple):
    bytes_per_sector: int
    cluster_size: int
    mft_lcn: int
    mftmirr_lcn: int
    record_size: int
    total_sectors: int


def _is_ntfs(sector):
    return sector[3:11] == b"NTFS    "


def _volume(img, start, size):
    return Volume(start, size, _is_ntfs(img.read(start, SECTOR)))


def _gpt_volumes(img, size):
    hdr = img.read(SECTOR, SECTOR)
    if hdr[:8] != b"EFI PART":
        return []
    lba, count, esize = struct.unpack_from("<QII", hdr, 72)
    # damaged header: bound everything before allocating the entry table
    if not 0 < count <= 1024 or esize < 128 or esize > 4096 or esize % 8 or lba * SECTOR >= size:
        return []
    table = img.read(lba * SECTOR, count * esize)
    vols = []
    for i in range(count):
        e = table[i * esize:(i + 1) * esize]
        first, last = struct.unpack_from("<QQ", e, 32)
        if e[:16] != b"\0" * 16 and last >= first:
            vols.append(_volume(img, first * SECTOR, (last - first + 1) * SECTOR))
    return vols


def find_volumes(img, size):
    mbr = img.read(0, SECTOR)
    if _is_ntfs(mbr):  # NTFS boot sector, no partition table
        return [Volume(0, size, True)]
    if mbr[510:512] != b"\x55\xaa":
        return []
    parts = [struct.unpack_from("<4xB3xII", mbr, 446 + 16 * i) for i in range(4)]
    if any(t == 0xEE for t, _, _ in parts):
        return _gpt_volumes(img, size)
    # shortcut: extended partitions (0x05/0x0F/0x85) are ignored, add if a real case needs them
    return [_volume(img, lba * SECTOR, n * SECTOR)
            for t, lba, n in parts if t not in (0, 0x05, 0x0F, 0x85) and n]


def ntfs_geometry(boot) -> Optional[NtfsGeometry]:
    if len(boot) < 0x48 or not _is_ntfs(boot):
        return None
    bps = struct.unpack_from("<H", boot, 0x0B)[0]
    spc = boot[0x0D]
    total, mft, mirr = struct.unpack_from("<QQQ", boot, 0x28)
    rec = struct.unpack_from("<b", boot, 0x40)[0]
    if bps not in (512, 1024, 2048, 4096) or spc not in (1, 2, 4, 8, 16, 32, 64, 128):
        return None
    cluster = bps * spc
    record = rec * cluster if rec > 0 else 2 ** -rec if -rec <= 16 else 0
    if record < 256 or record > 65536 or total == 0:
        return None
    return NtfsGeometry(bps, cluster, mft, mirr, record, total)
