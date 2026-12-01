#!/usr/bin/env bash
# Prepares the CtrlZ WSL distribution of the workshop PC (run as root inside it, by
# `ctrlz.ps1 setup`): recovery tools, the Ctrl-Z repository in /opt/ctrl-z/repo
# (cloned, or updated), and the `ctrlz` command (for `ctrlz plan`).
# Idempotent: run it again to update. Exit 1 with "Packages not installed: …" when some
# tools could not be installed (everything else is done).
set -eu

REPO=/opt/ctrl-z/repo
GIT_URL=https://github.com/Miinja/ctrl-z.git
PACKAGES="gddrescue smartmontools sleuthkit ntfs-3g exfatprogs testdisk hashdeep clamav python3 python3-evtx libhivex-bin reglookup cryptsetup git usbutils rsync rifiuti2 libvshadow-utils file jpeginfo poppler-utils"

# root by default, even when the distribution is opened without `-u root`.
[ -f /etc/wsl.conf ] || printf '[user]\ndefault=root\n' > /etc/wsl.conf

export DEBIAN_FRONTEND=noninteractive
dpkg --configure -a || true  # an install interrupted earlier would block apt
apt-get update
# 7z for the quality check: package 7zip (7z or 7zz), else the older p7zip-full.
if apt-cache show 7zip >/dev/null 2>&1; then SEVENZIP=7zip; else SEVENZIP=p7zip-full; fi
# One package at a time: a name missing from this Debian release must not stop the others.
FAILED=""
for p in $PACKAGES $SEVENZIP; do
  apt-get install -y "$p" || FAILED="$FAILED $p"
done
[ -z "$FAILED" ] || echo "Packages not installed:$FAILED" >&2
freshclam || true  # virus signatures: offline or rate-limited is not fatal

if [ -d "$REPO/.git" ]; then
  git -C "$REPO" pull --ff-only
else
  mkdir -p "$(dirname "$REPO")"
  git clone "$GIT_URL" "$REPO"
fi

ln -sfn "$REPO/scripts/session.sh" /usr/local/bin/ctrlz

if [ -n "$FAILED" ]; then
  echo "Packages not installed:$FAILED" >&2
  exit 1
fi
