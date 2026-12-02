#!/usr/bin/env python3
"""Changes how one Windows service or driver starts: the only registry write of the key.

  ctrlz service <SYSTEM hive> <service> <0-4>    4 = disabled

Prints the old value (to undo it: the same command with that value). The hive is changed
in a copy, read back, then written over the original in place so it keeps its Windows
permissions. The launcher has saved the original in windows/before/.
"""
import os
import re
import shutil
import struct
import sys
import tempfile
from pathlib import Path


def is_clean(header):
    """Both sequence numbers equal: no change is waiting in the .LOG files. Otherwise Windows
    replays them over the hive at the next boot, on top of what we would have written."""
    return header[:4] == b"regf" and header[4:8] == header[8:12]


def open_hive(path, write):
    import hivex  # python3-hivex
    return hivex.Hivex(str(path), write=write)


def service_node(hive, service):
    def child(node, name):
        found = hive.node_get_child(node, name)
        if not found:
            raise ValueError("not found: " + name)
        return found

    root = hive.root()
    current = hive.value_dword(hive.node_get_value(child(root, "Select"), "Current"))
    return child(child(child(root, "ControlSet%03d" % current), "Services"), service)


def start_of(path, service):
    hive = open_hive(path, False)
    return hive.value_dword(hive.node_get_value(service_node(hive, service), "Start"))


def set_start(path, service, start):
    """Returns the old value. Raises ValueError, OSError or RuntimeError with the hive untouched
    until the last step, a plain overwrite."""
    path = Path(path)
    if not re.fullmatch(r"[^\\/\x00-\x1f]{1,255}", service):
        raise ValueError("service name")
    if start not in range(5):
        raise ValueError("start value: 0 to 4")
    with open(path, "rb") as f:
        if not is_clean(f.read(12)):
            raise ValueError("hive not clean: Windows has changes to replay, do not edit it")
    with tempfile.TemporaryDirectory() as tmp:
        copy = Path(tmp) / "hive"
        shutil.copyfile(path, copy)
        old = start_of(copy, service)
        hive = open_hive(copy, True)
        hive.node_set_value(service_node(hive, service), {"key": "Start", "t": 4, "value": struct.pack("<I", start)})
        hive.commit(None)
        if start_of(copy, service) != start:
            raise ValueError("read back failed")
        data = copy.read_bytes()
        if not is_clean(data):
            raise ValueError("changed hive is not clean")
        with open(path, "r+b") as f:
            f.write(data)
            f.truncate()
            f.flush()
            os.fsync(f.fileno())
    if start_of(path, service) != start:
        raise ValueError("read back failed: restore the hive from windows/before")
    return old


def main(argv):
    if len(argv) != 3 or not argv[2].isdigit():
        print(__doc__.split("\n\n")[1].strip(), file=sys.stderr)
        return 2
    try:
        old = set_start(argv[0], argv[1], int(argv[2]))
    except (ValueError, OSError, RuntimeError) as err:
        print(err, file=sys.stderr)
        return 1
    print("%s: Start %d -> %s" % (argv[1], old, argv[2]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
