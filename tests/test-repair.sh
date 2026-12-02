#!/bin/bash
# windows-repair.sh on a loop disk: EFI, Windows and data partitions (root; CI container).
set -euo pipefail
cd "$(dirname "$0")/.."

tmp=$(mktemp -d)
loop=
cleanup() {
    if [ -n "$loop" ]; then
        for p in /dev/"${loop##*/}"p*; do
            while umount "$p" 2>/dev/null; do :; done
        done
        losetup -d "$loop" || true
    fi
    rm -rf "$tmp"
}
trap cleanup EXIT
# refused <text> <repair arguments>: fails, and for that reason
refused() {
    local why=$1 said; shift
    if said=$(repair "$@" 2>&1); then say_fail "accepted: $*"; fi
    grep -q "$why" <<<"$said" || say_fail "refused for another reason: $said"
}
say_fail() { echo "FAILED: $1" >&2; exit 1; }

truncate -s 200M "$tmp/disk.img"
sgdisk -o -n 1:2048:+40M -t 1:ef00 -n 2:0:+60M -t 2:0700 -n 3:0:0 -t 3:0700 "$tmp/disk.img" >/dev/null
loop=$(losetup -P --find --show "$tmp/disk.img")
disk=${loop##*/}
for s in /sys/block/"$disk"/"$disk"p*; do  # no udev in the container
    n=/dev/${s##*/}
    IFS=: read -r major minor < "$s/dev"
    rm -f "$n"; mknod "$n" b "$major" "$minor"
done
mkfs.vfat "${loop}p1" >/dev/null
mkntfs -f -q "${loop}p2"; mkntfs -f -q "${loop}p3"
mkdir -p "$tmp/m" "$tmp/out" /mnt/windows
ntfs-3g "${loop}p2" "$tmp/m"
mkdir -p "$tmp/m/Windows/System32/Config"
for h in SYSTEM SOFTWARE DEFAULT; do head -c 5000 /dev/urandom > "$tmp/m/Windows/System32/Config/$h"; done
cp "$tmp/m/Windows/System32/Config/SYSTEM" "$tmp/system"
umount "$tmp/m"

lock() { for d in "$loop" "$loop"p[123]; do blockdev --setro "$d"; done; }
mount_ro() { mkdir -p "/mnt/windows/${disk}p2"; ntfs-3g -o ro "${loop}p2" "/mnt/windows/${disk}p2"; }
repair() { bash scripts/windows-repair.sh "$@"; }
state() { for d in "$loop" "$loop"p[123]; do blockdev --getro "$d"; done | tr -d '\n'; }
printf 'windows\t%sp2\tawake\nesp\t%sp1\t\n' "$loop" "$loop" > "$tmp/out/repair.tsv"

export RECOVERY_LANG=en
refused "is not locked" check "$disk" "$tmp/out"
lock; mount_ro
repair check "$disk" "$tmp/out" || say_fail "check"

# No room for the backup: nothing is unlocked.
mkdir "$tmp/small"; mount -t tmpfs -o size=64k none "$tmp/small"; cp "$tmp/out/repair.tsv" "$tmp/small/"
refused "backup failed" open "$disk" "$tmp/small"
umount "$tmp/small"
[ "$(state)" = 1111 ] || say_fail "unlocked although the backup failed"

# A device of another disk in repair.tsv is refused.
mkdir "$tmp/bad"; printf 'windows\t/dev/null\tawake\n' > "$tmp/bad/repair.tsv"
refused "not a partition" open "$disk" "$tmp/bad"
[ "$(state)" = 1111 ] || say_fail "unlocked for a foreign device"

for case in 'windows\t%sp2\tsleeping\n:4' 'bitlocker\t/dev/mapper/x\t\n:5' 'esp\t%sp1\t\n:6'; do
    # shellcheck disable=SC2059
    printf "${case%:*}" "$loop" > "$tmp/bad/repair.tsv"
    code=0; repair check "$disk" "$tmp/bad" 2>/dev/null || code=$?
    [ "$code" = "${case##*:}" ] || say_fail "check gave $code for $case"
done

saved=$(repair open "$disk" "$tmp/out") || say_fail "open"
[ "$(state)" = 0001 ] || say_fail "locks after open: $(state)"
cmp "$saved/${disk}p2-SYSTEM" "$tmp/system" || say_fail "saved hive"
gzip -t "$saved/${disk}p1-efi.img.gz" && [ -s "$saved/partitions.txt" ] || say_fail "saved partitions"
echo repaired > "/mnt/windows/${disk}p2/Windows/proof"
echo repaired > "/mnt/windows/${disk}p1/proof"

repair close "$disk" || say_fail "close"
[ "$(state)" = 1111 ] || say_fail "locks after close"
! findmnt -S "${loop}p2" >/dev/null || say_fail "still mounted"
mount_ro
grep -q repaired "/mnt/windows/${disk}p2/Windows/proof" || say_fail "the write was lost"
umount "/mnt/windows/${disk}p2"

# A partition that cannot be opened for writing: everything is locked again.
printf 'windows\t%sp2\tawake\nesp\t%sp3\t\n' "$loop" "$loop" > "$tmp/out/repair.tsv"
for d in "$loop" "${loop}p3"; do blockdev --setrw "$d"; done; head -c 1048576 /dev/zero | dd of="${loop}p3" conv=notrunc status=none; lock
mount_ro
refused "does not open for writing" open "$disk" "$tmp/out"
[ "$(state)" = 1111 ] || say_fail "unlocked after a failed open"
echo "windows-repair.sh: OK"
