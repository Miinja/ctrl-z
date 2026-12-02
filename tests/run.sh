#!/bin/bash
# All the tests: unit tests always; then, as root with ddrescue, mkntfs, ntfs-3g, sgdisk and
# losetup, builds tests/fixtures/ and runs the Windows repair and end-to-end NTFS tests (CI: debian:trixie --privileged).
set -euo pipefail
cd "$(dirname "$0")/.."

rm -rf tests/fixtures  # a stale fixture would make the first pass run the NTFS test too
python3 -m unittest discover -s tests -v

missing=
for tool in ddrescue mkntfs ntfs-3g sgdisk losetup; do
    command -v "$tool" >/dev/null || missing="$missing $tool"
done
if [ "$(id -u)" != 0 ] || [ -n "$missing" ]; then
    echo "NTFS end-to-end test skipped: needs root and ddrescue, mkntfs, ntfs-3g, sgdisk, losetup${missing:+ (missing:$missing)}"
    exit 0
fi

# a container sees only the loop nodes that existed when it started
for i in $(seq 0 255); do
    [ -e /dev/loop$i ] || mknod -m 660 /dev/loop$i b 7 $i
done

[ -e /dev/fuse ] || mknod -m 666 /dev/fuse c 10 229
bash tests/make-ntfs-fixture.sh tests/fixtures
log=$(mktemp)
trap 'rm -f "$log"' EXIT
bash tests/test-repair.sh
(cd tests && python3 -m unittest -v test_plan_ntfs) 2>&1 | tee "$log"
if grep -q "skipped" "$log"; then
    echo "NTFS end-to-end test was skipped although the fixture was built" >&2
    exit 1
fi
