#!/usr/bin/env bash
# Opens one Windows disk for repair, and closes it again. Run by the launcher only.
#
#   sudo windows-repair.sh check <disk> <windows folder of the job> [--wake]
#   sudo windows-repair.sh open  <disk> <windows folder of the job> [--wake]
#   sudo windows-repair.sh close <disk>
#
# check: exit 0 repair possible, 3 SMART failure, 4 Windows hibernated (--wake accepts to
#        lose the sleeping session), 5 BitLocker, 6 no Windows found, 1 anything else
# open:  saves partition table, EFI partitions, boot stores and registry to
#        <folder>/before/<time>, checks the copies, and only then unlocks the Windows and
#        boot partitions of that disk and mounts them writable under /mnt/windows.
#        On any failure the disk is locked again.
# close: unmounts everything of the disk, locks it read-only again.
#
# <folder>/repair.tsv comes from windows-detect.sh: role, device, state.
set -u -o pipefail

# shellcheck source=scripts/lib.sh
. "$(dirname "$(readlink -f "$0")")/lib.sh"
CR_LANG="$(cr_lang)"

[ "$(id -u)" -eq 0 ] || { t "windows-repair : à lancer en root." "windows-repair: must be run as root." >&2; exit 1; }
ACTION="${1:-}"; DISK="${2:-}"; OUT="${3:-}"; WAKE="${4:-}"
case "$DISK" in ''|*/*) echo "Usage: windows-repair.sh check|open|close <disk> [<folder>] [--wake]" >&2; exit 1 ;; esac
[ -b "/dev/$DISK" ] || { echo "/dev/$DISK ?" >&2; exit 1; }
OWNER_UID="${SUDO_UID:-1000}"; OWNER_GID="${SUDO_GID:-1000}"
MNT_ROOT=/mnt/windows

fail() { printf '%s\n' "$1" >&2; exit "${2:-1}"; }

# rows <role>: devices of that role. Only partitions of this disk: the file sits in a
# folder anyone in the session can write to.
rows() {
  local role dev state
  while IFS=$'\t' read -r role dev state; do
    [ "$role" = "$1" ] || continue
    if [ "$role" != bitlocker ] && ! lsblk -lnpo NAME "/dev/$DISK" | sed 1d | grep -Fxq "$dev"; then
      fail "$dev: not a partition of /dev/$DISK"
    fi
    printf '%s %s\n' "$dev" "${state:-awake}"
  done < "$OUT/repair.tsv"
}

unmount_all() {
  local dev dir
  for dev in $(lsblk -lnpo NAME "/dev/$DISK"); do
    while dir="$(findmnt -rno TARGET -S "$dev" | tail -n 1)" && [ -n "$dir" ]; do
      umount "$dir" || return 1
    done
  done
}

close_disk() {
  sync
  unmount_all || return 1
  blockdev --flushbufs "/dev/$DISK" 2>/dev/null
  cr_lock_ro "$DISK"
}

check() {
  local status windows
  [ "$(blockdev --getro "/dev/$DISK")" = 1 ] || fail "$(t "/dev/$DISK n'est pas verrouillé." "/dev/$DISK is not locked.")"
  [ -s "$OUT/repair.tsv" ] || fail "$(t "Aucun Windows trouvé." "No Windows found.")" 6
  smartctl -H "/dev/$DISK" >/dev/null 2>&1; status=$?
  [ $(( status & 8 )) -eq 0 ] || fail "$(t "SMART annonce la panne de ce disque." "SMART reports that this disk is failing.")" 3
  windows="$(rows windows)" && rows esp >/dev/null && rows boot >/dev/null || exit 1
  [ -z "$(rows bitlocker)" ] || fail "$(t "Windows est chiffré par BitLocker." "Windows is encrypted with BitLocker.")" 5
  [ -n "$windows" ] || fail "$(t "Aucun Windows trouvé." "No Windows found.")" 6
  if [ "$WAKE" != --wake ] && grep -q ' sleeping$' <<<"$windows"; then
    fail "$(t "Windows est en veille prolongée ou démarrage rapide." "Windows is hibernated or in Fast Startup.")" 4
  fi
}

keep() { cp "$1" "$2" && cmp -s "$1" "$2"; }

save() {
  local dir dev state name mnt f n
  umask 077
  dir="$OUT/before/$(date +%Y%m%d-%H%M%S)"
  mkdir -p "$dir" || return 1
  sfdisk -d "/dev/$DISK" > "$dir/partitions.txt" || return 1
  head -c 1048576 "/dev/$DISK" > "$dir/start.bin" || return 1
  while read -r dev state; do
    [ -n "$dev" ] || continue
    name="${dev##*/}"
    gzip -1 < "$dev" > "$dir/$name-efi.img.gz" || return 1
    gzip -dc "$dir/$name-efi.img.gz" | cmp -s - "$dev" || return 1
  done <<<"$(rows esp)"
  while read -r dev state; do
    [ -n "$dev" ] || continue
    name="${dev##*/}"
    mnt="$(findmnt -rno TARGET -S "$dev" | head -n 1)"
    [ -n "$mnt" ] || return 1
    if f="$(ci_path "$mnt" Boot BCD)"; then keep "$f" "$dir/$name-BCD" || return 1; fi
  done <<<"$(rows windows; rows boot)"
  while read -r dev state; do
    name="${dev##*/}"
    mnt="$(findmnt -rno TARGET -S "$dev" | head -n 1)"
    for n in SYSTEM SOFTWARE DEFAULT; do
      f="$(ci_path "$mnt" Windows System32 config "$n")" || return 1
      keep "$f" "$dir/$name-$n" || return 1
      for log in LOG1 LOG2; do
        if f="$(ci_path "$mnt" Windows System32 config "$n.$log")"; then keep "$f" "$dir/$name-$n.$log" || return 1; fi
      done
    done
  done <<<"$(rows windows)"
  chown -R "$OWNER_UID:$OWNER_GID" "$OUT/before" 2>/dev/null   # FAT destinations have no owners
  sync
  echo "$dir"
}

mount_rw() {  # <device> <state>
  local dir="$MNT_ROOT/${1##*/}" opts
  opts="rw,noexec,nosuid,nodev,uid=$OWNER_UID,gid=$OWNER_GID,umask=0022"
  mkdir -p "$dir"
  case "$(blkid -p -o value -s TYPE "$1")" in
    ntfs) opts="$opts,windows_names"
          [ "$2" = sleeping ] && opts="$opts,remove_hiberfile"
          ntfs-3g -o "$opts" "$1" "$dir" >&2 ;;
    vfat) mount -t vfat -o "$opts" "$1" "$dir" ;;
    *) false ;;
  esac || return 1
  # ntfs-3g falls back to read-only without an error on a volume it does not trust.
  findmnt -rno OPTIONS "$dir" | grep -Eq '(^|,)rw(,|$)'
}

open_disk() {
  local saved dev state list
  check
  saved="$(save)" || fail "$(t "La sauvegarde a échoué (place manquante ?) : le disque reste verrouillé." \
                               "The backup failed (no room?): the disk stays locked.")"
  list="$(rows windows; rows esp; rows boot)"
  unmount_all || fail "$(t "Une partition du disque est occupée : il reste verrouillé." "A partition of the disk is in use: it stays locked.")"
  trap 'close_disk' EXIT
  blockdev --setrw "/dev/$DISK" || exit 1
  while read -r dev state; do
    [ -n "$dev" ] || continue
    blockdev --setrw "$dev" && mount_rw "$dev" "$state" || fail "$(t "$dev ne s'ouvre pas en écriture : disque reverrouillé." \
                                                                     "$dev does not open for writing: disk locked again.")"
  done <<<"$list"
  trap - EXIT
  echo "$saved"
}

case "$ACTION" in
  check) check ;;
  open)  open_disk ;;
  close) close_disk ;;
  *) echo "Usage: windows-repair.sh check|open|close <disk> [<folder>] [--wake]" >&2; exit 1 ;;
esac
