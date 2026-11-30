#!/usr/bin/env bash
# Prepares the CtrlZ WSL distribution of the workshop PC (run as root inside it, by
# `ctrlz.ps1 setup`): recovery tools, the Ctrl-Z repository in /opt/ctrl-z/repo
# (cloned, or updated), and the `ctrlz` command (for `ctrlz plan`).
# Idempotent: run it again to update.
set -eu

REPO=/opt/ctrl-z/repo
GIT_URL=https://github.com/Miinja/ctrl-z.git
PACKAGES="gddrescue smartmontools sleuthkit ntfs-3g exfatprogs testdisk hashdeep clamav python3 python3-evtx libhivex-bin reglookup cryptsetup git usbutils rsync rifiuti2 libvshadow-utils file jpeginfo poppler-utils 7zip"

export DEBIAN_FRONTEND=noninteractive
apt-get update
# shellcheck disable=SC2086
apt-get install -y $PACKAGES

if [ -d "$REPO/.git" ]; then
  git -C "$REPO" pull --ff-only
else
  mkdir -p "$(dirname "$REPO")"
  git clone "$GIT_URL" "$REPO"
fi

ln -sfn "$REPO/scripts/session.sh" /usr/local/bin/ctrlz
