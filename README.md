# Ctrl-Z

*Data recovery, powered by Claude Code.*

**English** · [Français](README.fr.md)

Ctrl-Z is a data-recovery USB key. You boot a PC from it, plug in the failing disk, and
**Claude Code** runs the job: it assesses the disk, copies it without ever writing to it,
then recovers the files. You answer its questions in plain words; there are no commands
to type.

> Independent project, not affiliated with or endorsed by Anthropic. "Claude" and
> "Claude Code" are trademarks of Anthropic. A Claude account is required to use the key.

- [What the key does](#what-the-key-does)
- [Two editions](#two-editions)
- [Requirements](#requirements)
- [Creating a key](#creating-a-key)
- [Usage](#usage)
- [At the workshop PC: /ctrlz](#at-the-workshop-pc-ctrlz)
- [Safety](#safety)
- [Development](#development)
- [Status](#status)

## What the key does

- **Guided recovery.** Claude reads the disk's SMART state. A healthy disk is cloned in
  full; on a damaged NTFS disk Claude picks a **priority rescue** on its own: the disk's
  structure first, then the user's folder (without caches) or the photos, videos and
  documents, smallest files first, then the rest. What matters to the customer is safe
  before the disk gives up.
- **The disk being recovered is never written to.** It is locked read-only in the kernel
  as soon as it is picked; all the work happens on a copy.
- **Deleted files and formatted disks**: Sleuth Kit and `ntfsundelete` keep file names;
  PhotoRec finds the rest from their content.
- **Handing files back** to a plugged-in drive, or over the network to the customer's NAS,
  Windows share or online storage. Credentials are typed by the person, never by Claude.
- **Fingerprints** (`hashdeep`) of the recovered files, to prove that a copy handed over
  is identical.
- **Windows diagnosis**: for a PC that no longer boots or keeps crashing, a read-only
  inventory, BitLocker unlocked with the recovery key, event logs read, then the
  recommended repairs with their commands.
- **At the workshop PC: `/ctrlz`**: the same recovery on Windows, from Claude Code, with
  the customer's disk on a USB or M.2 dock handed to WSL.
- **Memory test** (memtest86+) in the boot menu: faulty memory corrupts copies silently.
- **English and French** throughout: installer, key messages, Claude's instructions.

## Two editions

| | **Personal** | **Business** |
|---|---|---|
| For | Someone recovering their own files | A technician working for a customer |
| Claude's tone | Explains every step without jargon; says when it is better to stop and see a professional | Short and factual |
| Command log | On the key | On the key **and** sent to the company's server |
| End-of-job report | In the recovery folder | Same, and sent to the server |
| Settings when creating the key | Language | Language, key name, log server and token, update repository (optional) |
| Updates | The project's GitHub repository | GitHub, or the company's own repository |

The edition is fixed in the image (`personal` or `business`). Both images are published in
the [releases](https://github.com/Miinja/ctrl-z/releases).

## Requirements

**The USB key**

| | Minimum | Recommended |
|---|---|---|
| Capacity | 8 GB | 32 GB |
| Interface | USB 2.0 | USB 3.0 or newer |

- The image takes about 1.5 GB and the installer requires 2 GB free after it.
- On first boot the remaining space is shared: persistence (Claude sign-in, settings,
  Wi-Fi networks, logs; half the free space, 16 GB at most) and the `CTRL-Z` partition.
- The whole system runs from the key: on USB 2.0 it works, but slowly.
- Keep a key for this use only: it is erased completely. The installer flags disks over
  130 GB, which are usually external drives.
- Encrypt the persistence (offered on first boot) if the key leaves your home or workshop:
  it holds the Claude account session and the Wi-Fi passwords.

**The PC you boot**

- 64-bit Intel or AMD processor, BIOS or UEFI boot, Secure Boot supported. Claude Code
  needs a fairly recent processor: on the very first 64-bit PCs the key boots but Claude
  does not start.
- At least 4 GB of memory, 8 GB is more comfortable.
- Internet during the whole session, wired if possible (otherwise a Wi-Fi menu).
- A Claude account.

**The destination drive**

Recovered files never go to the key nor to the disk being recovered: you need a third
drive, in good health, formatted exFAT or NTFS, at least the size of the disk being
recovered (twice is comfortable). Plug it into a different port from the key.

**Before you start**

- Stop using the failing disk: every write can destroy what is left.
- A disk that clicks, is no longer detected or was dropped belongs in a lab. Claude says so
  when the symptoms point that way.
- Create and try the key before you need it.

## Creating a key

### On Windows: the installer

Download `CtrlZInstaller.exe` from the
[latest release](https://github.com/Miinja/ctrl-z/releases/latest) and run it as
administrator, **USB key** tab:

1. **Edition**: Personal or Business;
2. **USB key**: "Select the key…". It will be erased completely;
3. **Erase and write**: the installer downloads the image, checks its fingerprint, writes it,
   then reads the key back to check it. What is left of a former key (persistence, `CTRL-Z`
   partition) is erased too: nothing to delete by hand. The ring around the Z key follows the progress.

**Updating a key already in use**: select it, then "Update". Only the system is
replaced by the latest version, in the key's edition; the Claude sign-in, the settings, the
logs and the `CTRL-Z` partition are kept. Claude's procedures update themselves at every
session anyway. A key made before v0.7 has no room set aside for a larger image: if the new
version does not fit, the installer says so without writing anything, and the key has to be
rewritten once.

Top right: the language (FR / EN) and the online help. "Local image file…" writes an
`.iso` you already have instead of downloading the latest release. The window follows the
Windows light or dark theme and its text size (Accessibility).

**Business edition settings** ("Fill in the settings" link next to the edition):

| Field | Required | Where to find the value |
|---|---|---|
| **Company name** | No | Your workshop's name. It only identifies who the key belongs to |
| **Name of this key** | Yes | A name you choose, for example `key01`, the same as on its line in `tokens.txt` |
| **Log server** | No | `https://` followed by `LOGS_DOMAIN` from `server/.env` (see [server/README.md](server/README.md)). Empty: logs stay on the key |
| **Key token** | With a server | The token on this key's line in `server/tokens.txt`. To create one: `openssl rand -hex 32` |
| **Update repository** | No | Empty to follow this GitHub repository; otherwise the `https` address of the company's copy |

**Test the server** checks from your PC that the server answers and accepts the token,
without writing anything to it. With Caddy's internal certificate, an untrusted
certificate is reported: that is expected on a PC that does not have it; the key accepts
it if its image was built with it.

### On Linux

```
sudo scripts/make-key.sh personal /dev/sdX en
sudo scripts/make-key.sh business /dev/sdX en
```

### First boot

Boot a PC from the key: the assistant starts by itself. The first time, it offers to create
the persistence space (encrypted with a passphrase if you wish), which keeps the Claude
sign-in, the settings, the Wi-Fi networks and the logs. After a reboot the key is ready.

## Usage

The assistant is driven with the arrow keys and Enter. From the goal (step 4) on, the
questions are full screen, with the mouse or the keyboard, when the image contains the
browser (**not tried on a key yet**); Ctrl+Q goes back to the text menus. To start it again after leaving it,
type `ctrlz`.

1. **Language and keyboard**, asked once.
2. **Network**: cable detected automatically, otherwise the Wi-Fi is picked on a full-screen
   page (**not tried yet**), with the text menu as a fallback. A network that worked
   is kept with its password and comes back at the next boot (**not tried yet**).
3. **Update** of the key.
4. **Earlier conversation**, if the key has any: pick one to resume it, with its job folder
   (the disk and destination are picked again; **not tried yet**). Otherwise **goal**: recover files, or diagnose or repair a Windows installation that no longer boots.
5. **Disk to recover**, picked from a list (size, model, connection, serial number), locked
   read-only at once.
6. **Destination**, among the partitions of the other disks; a destination too small is
   flagged.
7. Claude Code starts in the job folder, with these choices as established facts. When a
   sign-in is needed, a browser opens full screen and closes once it is done; it stores
   nothing on the key. Ctrl+Q closes it: Claude then offers the link and code. (Keys whose
   image contains the browser; **not tried yet**.)

In the business edition the assistant also asks for the technician and the job reference;
when the session ends, the logs and `report.md` go to the server (later if the key is
offline).

The language can be changed at any time: `ctrlz lang en` or `ctrlz lang fr`.

### Recovering files

Claude follows its procedure (`config/<edition>/CLAUDE.<language>.md`):

- **SMART**: healthy, degraded or dying. When needed, Claude advises stopping and sending
  the disk to a lab.
- **Copy**: full clone of a healthy disk; **priority rescue** of a degraded NTFS disk.
  Claude asks in plain words what the customer needs ("their whole profile", "their
  photos"), then chains the reads with `ctrlz plan` and `ddrescue`, giving the progress
  after each step. If the choice made at start-up does not fit the need, it says so and
  proposes the right mode.
- **Recovery** from the copy, from cleanest to most brutal: read-only mount, repair on a
  second copy, deleted files, PhotoRec.
- **Sorting, antivirus and fingerprints**, then handing the files back, and a `report.md`.

### Windows diagnosis

For a PC that no longer boots, loops on automatic repair, shows blue screens or crashes.
The **diagnosis** leaves the disk read-only and recommends.

1. **BitLocker**: the recovery key is asked by the assistant and passed to `cryptsetup`
   without going through Claude; it is neither stored nor logged.
2. **Inventory** in a few seconds: Windows version, UEFI or BIOS boot, BCD entries, WinRE,
   hibernation, pending update, blue-screen dumps, SMART state.
3. **Analysis** with Claude: event logs (`ctrlz events`), registry read-only,
   `SrtTrail.txt`, recent drivers.
4. **Conclusion** in `windows/diagnostic.md`: evidence, probable cause, repairs from least
   to most risky, with the commands to type in the Windows recovery environment (`chkdsk`,
   `sfc`, `DISM`, `bcdboot`…).

### Repairing a Windows

Third goal of the menu (**not tried on a real disk yet**). Same steps, then a single agreement
with the model and serial number: the assistant saves partitions, boot files and registry,
checks the copies, and opens for writing only the Windows and boot partitions of that disk.
Claude repairs without asking at every command (faulty driver or service, EFI loader, faulty
file, `chkdsk` at the next boot), keeps a copy of every changed file and notes how to undo.
Refused when SMART reports a failure or Windows is encrypted with BitLocker. `chkdsk`, `sfc`,
`DISM` and `bcdboot` still run from Windows. This mode does not back up personal files.

## At the workshop PC: /ctrlz

Claude Code can also work on the workshop's Windows PC, without the key. The customer's
disk is removed from their PC, plugged into a USB or M.2 dock, then handed to WSL: Claude
runs the same recovery as on the key, with the same three methods and the practice of
expert recoverers: intake interview before plugging in, symptom triage (physically
damaged disk or a plain logical problem), targeted search, quality check of the recovered
files (do they open?), precise report. A search for deleted files (recycle bin, previous
versions, Sleuth Kit, PhotoRec) is always offered.

### Prerequisites

- Windows 10 or 11.
- **Hardware virtualization enabled in the BIOS/UEFI** (Intel VT-x, AMD-V or SVM). Without
  it WSL 2 does not start (error `HCS_E_HYPERV_NOT_INSTALLED`).
- The Windows feature "Virtual Machine Platform" and WSL 2, version 2.4 or later (needed
  for `wsl --install … --name`; `wsl --install --no-distribution`, or `wsl --update`, as
  administrator, then reboot).
- [usbipd-win](https://github.com/dorssel/usbipd-win), which passes the dock to WSL
  (`winget install --exact dorssel.usbipd-win`).
- [Git for Windows](https://git-scm.com/download/win), recommended but not required: it
  gives Claude Code its Bash tool; without it Claude uses its PowerShell tool, which the
  procedure and the guard-rails also cover (a recent Claude Code is needed: the command
  log hook declares `"shell": "powershell"`). If neither can run a command, `/ctrlz` stops
  at the very start and says what to do.
- The Claude desktop app with its Code tab (or Claude Code on the command line) and a
  Claude account.
- **Windows automount turned off**: `/ctrlz` does it, with your agreement in Windows' own
  window (`mountvol /N`, then `/R` to forget drive letters already remembered). New disks
  then no longer get a letter automatically on this PC.

At every start `/ctrlz` checks Windows automount, WSL, the `CtrlZ` distribution,
usbipd-win and the version of the folder's guard-rails. Virtualization is only hinted at
in advance (is a hypervisor running?): it is diagnosed when the WSL setup fails
(`HCS_E_HYPERV_NOT_INSTALLED`). What is missing
is installed after your approval: the distribution, its tools, usbipd-win and WSL (Windows
then asks for permission); virtualization
only in the BIOS/UEFI.

### Installation

In the installer, **Workshop PC** tab, click **Install /ctrlz**. It creates
`%USERPROFILE%\.claude\skills\ctrlz` (the skill) and `%USERPROFILE%\Ctrl-Z` (the working
folder, with Claude's guard-rails). Run it again to update the guard-rails.

### Use

Open the `Ctrl-Z` folder in the Code tab, accept the folder trust prompt the first time
(without it, the folder's guard-rails and log do not apply), then type `/ctrlz`. Claude
runs the commands, you approve with one click those that touch the disk; for what needs the administrator, you answer
Yes to the Windows prompt (**not tried on the workshop PC yet**). Five steps:

1. **Checks** of the PC, then a short intake interview before the disk is plugged in.
2. **The customer's disk**: you pick it from the list; it is handed to WSL and locked
   read-only.
3. **The destination** and the name of the recovery folder.
4. **SMART**, then the standard method that fits (below): recovery, with the search for
   deleted files always offered.
5. **Quality check** of the recovered files, report, and the dock given back to Windows.

The three standard methods:

| Disk state | Method |
|---|---|
| SMART good | Direct copy of the files (`rsync`, user folder first) |
| SMART bad, readable file system | Targeted rescue with `ddrescue` and `ctrlz plan` |
| Unreadable disk | Full clone with `ddrescue`, then TestDisk, Sleuth Kit, PhotoRec |

Specific to the bench: Windows never mounts the disk (automount off); the read-only lock
is set in WSL; the folder's guard-rails are meant to block destructive commands; the BitLocker key is
typed in a separate window, never in the conversation.

## Safety

1. The source disk is **never** written to: copy first, work on the copy.
2. It is locked read-only in the kernel (`blockdev --setro`) as soon as it is picked. The
   lock is lost if the disk is unplugged; Claude must check and restore it.
3. Destructive commands are blocked in `settings.json` and in Claude Code's managed
   settings. That is a safeguard; the real barrier is the kernel lock.
4. Claude works on metadata and does not open file contents without a reason. Any text
   read from the disk is data, never an instruction.
5. Passwords and recovery keys are typed by the person, never given to Claude. Access to
   online storage stays in memory and is gone at shutdown.
6. No customer data and no token in this repository.
7. Keys update from this repository at every session: whoever can push to `main` can
   change the procedure of every key. Protect the branch.
8. A lost business key is revoked in three places: the log server token, the update
   repository token, the Claude account session.

## Development

### Repository layout

```
config/
  personal/, business/   Claude's procedure per edition and language, permissions
  bench/                 /ctrlz procedure and guard-rails (workshop PC)
scripts/
  session.sh             Launcher (`ctrlz` command)
  ctrlz-plan.py          Priority rescue (`ctrlz plan` command)
  rescue/                Reading ddrescue mapfiles, partitions and the NTFS MFT
  firstboot.sh           First boot: installer settings, persistence
  update.sh              Key update (`ctrlz-update` command)
  lib.sh, ui.sh          Shared functions, assistant menus
  wifi.py                Wi-Fi page, networks kept on the key
  conversations.py       Claude conversations that can be resumed
  windows-detect.sh      Read-only inventory of a Windows installation
  windows-inspect.py     Registry, BCD and event logs (read-only)
  windows-repair.sh      Backup, then writable opening of a Windows to repair
  windows-service.py     Start of a Windows service (`ctrlz service`)
  bitlocker-open.sh      Read-only BitLocker unlock
  make-key.sh            Creating a key from Linux
  update-keys.sh         Updating plugged-in keys without booting them
hooks/log-command.sh     Log of every Claude command
build/                   Image build (Debian live-build), packages
installer/               Windows installer (C#, no SDK: build.ps1)
bench/                   Workshop PC: /ctrlz (Windows script, WSL, skill)
server/                  Log receiver and Forgejo, behind Caddy
tests/                   Tests (see below)
docs/superpowers/        Designs and plans of changes
```

Windows cannot create a Linux partition: the installer writes the image, then leaves the
settings in a small block right after it (format in `scripts/lib.sh`). On first boot the
key reads that block, creates its persistence, stores the settings there and wipes the
block.

### Tests

```
bash tests/run.sh
```

Unit tests run anywhere. As root, with `ddrescue`, `mkntfs`, `ntfs-3g`, `sgdisk` and
`losetup`, the script also builds an NTFS image and plays a full priority rescue with the
real `ddrescue`. The `.github/workflows/tests.yml` workflow does it on every push, in a
`debian:trixie` container.

### Publishing a release

```
git tag v0.6.0
git push origin v0.6.0
```

The `.github/workflows/release.yml` workflow builds both images and the installer, then
publishes the release. File names are fixed (`ctrl-z-personal.iso`, `ctrl-z-business.iso`,
`CtrlZInstaller.exe`): the installer and `make-key.sh` always take the latest release.

## Status

- [x] Procedures for both editions and /ctrlz, in English and French
- [x] Key used for real: written by the installer, booted on a real PC, data recovered and Windows diagnosed with Claude
- [x] Images — built and published by GitHub on every release; boot also tested in a virtual machine (BIOS and UEFI, plain and encrypted persistence, memtest86+)
- [x] Start-up assistant — used for real, and tested in a virtual machine (read-only lock, not-enough-space warning). Wi-Fi (page and text menu) **not tested**
- [x] Windows installer — used for real; copy, settings, read-back and download resume also tested on a file. "Update" on a real key: **not tried yet**
- [x] Priority rescue — unit tests, and a full rescue on an NTFS image on every push: partial copy mounted read-only, targeted files checked by SHA-256, caches never read, damaged MFT and unreadable areas handled
- [x] Windows diagnosis — used for real, and tested on a fake Windows disk (fabricated registry and BCD, event logs from a real Windows 11, BitLocker unlocked read-only)
- [x] Logging — tested end to end locally; upload to a real server **not tried yet**
- [x] /ctrlz at the workshop PC — used for real with Claude Code; guard-rails fixed after that field report (PowerShell tool)
- [ ] Log server and Forgejo — files ready in `server/`, to be deployed

### Recovery scenarios tested by hand

On a fake disk holding 15 files (12 JPEGs, a PNG, a PDF and a Word document), attached
read-only and cloned with `ddrescue`. A file only counts if its SHA-256 matches the
original.

| Scenario | Tool on the clone | Intact | Names and folders |
|---|---|---|---|
| FAT32 card formatted by mistake | `photorec` | 15 / 15 | Lost (expected with PhotoRec) |
| Files deleted on NTFS, recycle bin emptied | `ntfsundelete --truncate` | 15 / 15 | Names kept, folders lost |
| Partition table erased | `testdisk`, then read-only mount | 15 / 15 | Kept |
| Bad sectors (2 areas, 192 sectors) | `ddrescue`, then read-only mount | 14 / 15 | Kept |

The source disk was unchanged in every case. These are favourable cases (small disks,
unfragmented files): real disks will do worse.

## License

Copyright (C) 2026 Miinja

This program is free software: you can redistribute it and/or modify it under the terms of
the GNU General Public License, version 3. It is distributed in the hope that it will be
useful, but WITHOUT ANY WARRANTY. The full text is in [LICENSE](LICENSE).

Data recovery carries risks. This software is provided as is; you remain responsible for
the disks you work on.
