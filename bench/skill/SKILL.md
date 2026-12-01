---
name: ctrlz
description: Récupération de données à l'atelier et diagnostic Windows sur le disque d'un client branché sur un dock USB (copie, sauvetage ciblé, clonage, fichiers supprimés, rapport). Workshop data recovery and Windows diagnosis on a customer's disk plugged into a USB dock (copy, targeted rescue, clone, deleted files, report). Use on /ctrlz.
---

# /ctrlz

1. **Language**: read `%USERPROFILE%\Ctrl-Z\lang.txt` (`fr` or `en`; missing → the language the person writes in).
   Speak that language from now on.
2. **Shell rules** (your Bash tool is Git Bash): write `$USERPROFILE`, never
   `%USERPROFILE%`, in commands. A single Linux tool runs as
   `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e <tool> …` (no shell); anything else
   (pipes, redirections, `cd`, several commands) goes on standard input:
   `wsl -d CtrlZ -u root -- bash -s <<'EOF'` … `EOF`. Never `wsl … -- <command>`
   otherwise. Use only the Bash tool.
3. **Checks**: run
   `powershell -NoProfile -ExecutionPolicy Bypass -File "$USERPROFILE\Ctrl-Z\ctrlz.ps1" check`.
   It is the procedure's step 1 check: read every field as the procedure says. Anything
   missing (WSL, usbipd-win, virtualization, automount still on) is installed or fixed
   only after the person's OK, with the commands the procedure gives.
4. **Procedure**: read
   `\\wsl.localhost\CtrlZ\opt\ctrl-z\repo\config\bench\CLAUDE.<lang>.md` in full and
   follow it to the letter. If your file tool refuses or fails on that path, read it with
   `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e cat /opt/ctrl-z/repo/config/bench/CLAUDE.<lang>.md`.
   If it is missing (no `CtrlZ` distribution yet, or not set up), first run, with the
   person's OK, the same command with `setup` instead of `check` (Bash timeout
   600000 ms; warn that it takes several minutes), then `check` again, then read it. If
   `setup` fails, read `detail` first: `HCS_E_HYPERV_NOT_INSTALLED` (or `virtualization`
   false) means the processor's virtualization or the Windows feature "Virtual Machine
   Platform" is off (BIOS/UEFI, then Windows Features), never an old WSL. If `setup`
   answers with `admin_command` (WSL missing or too old), give that command to the person
   to run in an administrator PowerShell, never run it yourself, and stop until it is done.
