"""Read and write ddrescue mapfiles (Python 3.10+, standard library only)."""

Block = tuple  # (position, size, status in "?*/-+")


def read_mapfile(path):
    blocks = []
    status_line_seen = False
    with open(path) as f:
        for line in f:
            line = line.strip()
            if not line or line.startswith("#"):
                continue
            if not status_line_seen:  # first uncommented line: current_pos status [pass]
                status_line_seen = True
                continue
            pos, size, st = line.split()[:3]
            blocks.append((int(pos, 0), int(size, 0), st))
    return sorted(blocks)


def disk_size(blocks):
    return max((p + s for p, s, _ in blocks), default=0)


def _overlapping(blocks, start, size):
    end = start + size
    return [(p, s, st) for p, s, st in blocks if p < end and p + s > start]


def has_status(blocks, start, size, statuses):
    return any(st in statuses for _, _, st in _overlapping(blocks, start, size))


def is_finished(blocks, start, size):
    covered = start
    for p, s, st in sorted(_overlapping(blocks, start, size)):
        if st != "+" or p > covered:
            return False
        covered = max(covered, p + s)
    return covered >= start + size


def merge_ranges(ranges):
    out = []
    for start, size in sorted(r for r in ranges if r[1] > 0):
        if out and start <= out[-1][0] + out[-1][1]:
            last = out[-1]
            out[-1] = (last[0], max(last[0] + last[1], start + size) - last[0])
        else:
            out.append((start, size))
    return out


def write_domain(path, ranges, size):
    with open(path, "w") as f:
        f.write("# Domain mapfile written by ctrlz plan\n0x00000000     ?\n")
        pos = 0
        for start, length in merge_ranges(ranges):
            start, end = max(start, 0), min(start + length, size)
            if end <= start:
                continue
            if start > pos:
                f.write(f"0x{pos:08X}  0x{start - pos:08X}  ?\n")
            f.write(f"0x{start:08X}  0x{end - start:08X}  +\n")
            pos = end
        if pos < size:
            f.write(f"0x{pos:08X}  0x{size - pos:08X}  ?\n")
