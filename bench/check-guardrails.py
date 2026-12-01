"""Checks the /ctrlz working folder's guard-rails (bench/workspace/.claude/settings.json).

1. Every deny rule of the key (config/personal/settings.json) has a `*...*` counterpart.
2. Sample commands from the procedure get the intended decision (allow / ask / deny).
3. No command line of the procedure's code blocks is denied by accident.

Approximation of Claude Code's matching: a rule `Bash(p)` matches when the whole command
string matches p, `*` standing for any characters (newlines included, so heredoc bodies
count). Claude Code also splits compound commands (&&, ;, |) and may treat heredocs
differently: this script does neither. Order: deny, then ask, then allow, else "prompt".

Usage: python bench/check-guardrails.py   (exit 1 on any failure)
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BENCH = json.loads((ROOT / 'bench/workspace/.claude/settings.json').read_text(encoding='utf-8'))
KEY = json.loads((ROOT / 'config/personal/settings.json').read_text(encoding='utf-8'))
W = 'MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e '
PS = 'powershell -NoProfile -ExecutionPolicy Bypass -File "$USERPROFILE\\Ctrl-Z\\ctrlz.ps1" '


def bash_rules(kind):
    return [r[5:-1] for r in BENCH['permissions'][kind] if r.startswith('Bash(')]


def matches(pattern, command):
    rx = '.*'.join(re.escape(part) for part in pattern.split('*'))
    return re.fullmatch(rx, command, re.S) is not None


def decide(command):
    for kind in ('deny', 'ask', 'allow'):
        if any(matches(p, command) for p in bash_rules(kind)):
            return kind
    return 'prompt'


failures = []

# 1. The key's refusals, sudo or not, each with a leading and trailing *.
bench_deny = set(bash_rules('deny'))
for rule in KEY['permissions']['deny']:
    body = rule[5:-1].removeprefix('sudo ')
    wanted = '*' + body.lstrip('*')
    wanted = wanted if wanted.endswith('*') else wanted + '*'
    if wanted not in bench_deny:
        failures.append(f'key deny {rule!r}: no {wanted!r} in bench deny')

# 2. Intended decisions.
SAMPLES = {
    'allow': [
        PS + 'check', PS + 'devices', PS + 'drives', 'wsl --status',
        W + 'lsblk -o NAME,SIZE,MODEL,SERIAL,RO /dev/sdb',
        W + 'blockdev --getro /dev/sdb', W + 'blockdev --setro /dev/sdb',
        W + 'fls -r -d -p /dev/sdb2',
        W + 'mactime -b body.txt -d 2024-01-01..2024-02-01', W + 'fsstat /dev/sdb2',
        W + 'ifind -n Users/x/a.jpg /dev/sdb2', W + 'ffind /dev/sdb2 1234',
        W + 'icat /dev/sdb2 1234', W + 'mmls image/image.img', W + 'grep -c x notes.md',
        W + 'find /mnt/ctrlz/src-sdb2/Users -iname *.jpg', W + 'file -b a.jpg',
        W + 'pdfinfo a.pdf', W + '7z t a.zip', W + 'vshadowinfo /dev/sdb2',
        W + 'hashdeep -c sha256 -r -l recovered', W + '/usr/local/bin/ctrlz plan used a b c',
        W + 'ddrescuelog -t image/image.map',
        W + 'ddrescuelog -t /mnt/ctrlz/dest/Ctrl-Z/2026-12-01_dupont-laptop/image/image.map',
        W + 'sleep infinity', W + 'cat /opt/ctrl-z/repo/config/bench/CLAUDE.fr.md',
        W + 'cat /opt/ctrl-z/repo/config/bench/CLAUDE.en.md', W + 'dmesg', W + 'lsblk', 'tail -n 30',
        W + "find /mnt/x -name '$Recycle.Bin'",
    ],
    'ask': [
        W + 'ddrescue -d -n /dev/sdb image/image.img image/image.map',
        W + 'testdisk /list image/image.img', W + 'photorec /list /dev/sdb',
        W + 'mount -o ro /dev/sdb2 /mnt/x', W + 'ntfs-3g -o ro,noexec /dev/loop0p2 /mnt/ctrlz/img-p2',
        W + 'ntfsfix -n /dev/sdb2', W + 'fsck -n /dev/sdb2', W + 'e2fsck -n /dev/sdb2',
        'usbipd attach --wsl --busid 2-3', 'usbipd detach --busid 2-3',
        PS + 'attach -BusId 2-3', PS + 'detach -BusId 2-3', PS + 'setup',
        W + 'rsync -rt /mnt/a/ recovered/', W + 'ext4magic /dev/sdb2',
        'winget install --exact dorssel.usbipd-win', 'wsl --install --no-distribution',
        W + 'umount /mnt/ctrlz/vss', W + 'find /mnt/x -exec cat {} +',
        "wsl -d CtrlZ -u root -- bash -s <<'EOF'\ncd /mnt/ctrlz/dest/Ctrl-Z/job\nmount -o ro /dev/loop0p2 /mnt/x\nEOF",
        "wsl -d CtrlZ -u root -- bash -s <<'EOF'\nls '/mnt/x/$Recycle.Bin'\nEOF",
        "MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -- lsblk '$(sfdisk --delete /dev/sdb)'",
        "MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -- lsblk /dev/sdb",
        W + 'smartctl -t long /dev/sdb', W + 'smartctl --test=short /dev/sdb',
        W + 'smartctl -s off /dev/sdb', W + 'smartctl --set=standby,now /dev/sdb',
        W + 'find /mnt/x -fprint /mnt/x/a', W + 'find /mnt/x -fls /dev/sdb',
        W + 'sfdisk -d /dev/sdb', W + 'fdisk -l image/image.img', W + 'parted /dev/sdb print',
        W + 'cp a /dev/sdb', W + 'mv a b', W + 'truncate -s 0 /dev/sdb', W + 'tee /dev/sdb',
        W + 'smartctl -tlong /dev/sdb', W + 'smartctl -a -soff /dev/sdb',
        W + 'smartctl -a -o on /dev/sdb', W + 'smartctl -a -S on /dev/sdb',
        W + 'smartctl -a --smart=off /dev/sdb', W + 'smartctl -a --offlineauto=on /dev/sdb',
        W + 'smartctl -a --saveauto=on /dev/sdb', W + 'smartctl -a -X /dev/sdb',
        W + 'smartctl -d sat -a -t short /dev/sdb',
        W + 'grep -r x /mnt/x > .claude/settings.json', W + 'lsblk >> notes.md',
        W + 'dmesg 2>&1', W + 'icat /dev/sdb2 12 > recovered/a.jpg',
        W + 'ddrescuelog -t -d image/image.map', W + 'ddrescuelog -t image/image.map --delete-if-done',
        r"echo 'D:\Ctrl-Z\2026-12-01_dupont-laptop' > " + '"$USERPROFILE/Ctrl-Z/current-job.txt"',
        ': > "$USERPROFILE/Ctrl-Z/current-job.txt"',
    ],
    'prompt': [W + 'filefrag a', W + 'findfs LABEL=x', 'MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e bash -c id',
               W + 'smartctl -l selftest /dev/sdb', W + 'smartctl -d foo -a /dev/sdb',
               W + 'ctrlz plan used a b c',
               W + 'smartctl -a /dev/sdb', W + 'smartctl -d sat -a /dev/sdb', W + 'smartctl -H /dev/sdb',
               W + 'smartctl --scan', W + 'smartctl -a -xtlong /dev/sdb',
               W + 'smartctl -d sat -a -xsoff /dev/sdb', W + 'smartctl -a -asoff /dev/sdb',
               W + 'jpeginfo -c a.jpg', W + 'jpeginfo -c -d a.jpg', W + 'ddrescuelog -d image/image.map',
               W + 'ddrescuelog -td image/image.map', W + 'rifiuti-vista /mnt/x/S-1-5-21',
               W + 'rifiuti-vista -o x /mnt/x/S-1-5-21', W + 'sleep 5',
               W + 'cat /opt/ctrl-z/repo/config/bench/CLAUDE.fr.md /dev/sdb',
               W + 'cat /mnt/ctrlz/dest/Ctrl-Z/2026-12-01_dupont-laptop/notes.md'],
    'deny': [
        W + 'mkfs.ntfs /dev/sdb1', 'sudo mkfs.ext4 /dev/sdb1', W + 'wipefs -a /dev/sdb',
        W + 'shred /dev/sdb', W + 'blkdiscard /dev/sdb', W + 'dd if=x of=/dev/sdb bs=1M',
        W + 'sgdisk --zap-all /dev/sdb', W + 'hdparm --security-erase x /dev/sdb',
        W + 'nvme format /dev/nvme0', W + 'cryptsetup luksFormat /dev/sdb2',
        W + 'blockdev --setrw /dev/sdb',
        "MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -- lsblk '$(mkfs.ext4 /dev/sdb)'", W + 'rm -rf /mnt/ctrlz', W + 'chntpw -i SAM',
        W + 'hivexregedit --merge SYSTEM x.reg', W + 'hivexsh -w SAM',
        "wsl -d CtrlZ -u root -- env RECOVERY_LANG=fr /opt/ctrl-z/repo/scripts/bitlocker-open.sh sdb3",
        'usbipd bind --force --busid 2-3', 'mountvol /N', 'mountvol E: /D',
        'reg add HKLM\\SYSTEM\\CurrentControlSet\\Services\\mountmgr /v NoAutoMount /d 0',
        W + 'mount -o password=x /dev/sdb2 /mnt/x', W + 'find /mnt/x -delete',
        "wsl -d CtrlZ -u root -- bash -s <<'EOF'\nwipefs -a /dev/sdb\nEOF",
    ],
}
for want, commands in SAMPLES.items():
    for c in commands:
        got = decide(c)
        if got != want:
            failures.append(f'{want} expected, {got} got: {c!r}')

# 3. Procedure code blocks: nothing denied except the command the person runs herself.
for lang in ('fr', 'en'):
    text = (ROOT / f'config/bench/CLAUDE.{lang}.md').read_text(encoding='utf-8')
    for block in re.findall(r'```\n(.*?)```', text, re.S):
        for line in block.splitlines():
            line = line.strip()
            if not line or 'bitlocker-open' in line:
                continue
            c = line if line.startswith(('wsl', 'MSYS_', 'powershell')) else W + line
            if decide(c) == 'deny':
                failures.append(f'CLAUDE.{lang}.md line denied: {line!r}')

for f in failures:
    print('FAIL', f)
print('ok' if not failures else f'{len(failures)} failure(s)')
sys.exit(1 if failures else 0)
