---
name: ctrlz
description: Récupération de données à l'atelier et diagnostic Windows sur le disque d'un client branché sur un dock USB (copie, sauvetage ciblé, clonage, fichiers supprimés, rapport). Workshop data recovery and Windows diagnosis on a customer's disk plugged into a USB dock (copy, targeted rescue, clone, deleted files, report). Use on /ctrlz.
---

# /ctrlz

1. **Language**: read `%USERPROFILE%\Ctrl-Z\lang.txt` (`fr` or `en`; missing → the language the person writes in).
   Speak that language from now on.
2. **Shell**: use your Bash tool if you have one (Git Bash), otherwise your PowerShell
   tool; never cmd, a script file or anything else. You run the commands; the person
   approves with a click those that touch a disk. Never ask them to type a command,
   except the administrator ones the procedure names.
   - Bash: write `$USERPROFILE`, never `%USERPROFILE%`. A single Linux tool:
     `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e <tool> …` (no shell). Anything else
     (pipes, redirections, `cd`, several commands) on standard input:
     `wsl -d CtrlZ -u root -- bash -s <<'EOF'` … `EOF`.
   - PowerShell: write `$env:USERPROFILE`. A single Linux tool:
     `wsl.exe -d CtrlZ -u root -e <tool> …` (arguments holding `$ { } ( ) ; @ #` in single
     quotes). Anything else: the first line
     `$OutputEncoding = [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)`, then
     a here-string `(@'` … `'@)` ending with a `#` line, piped:
     ``'@) -replace "`r" | wsl.exe -d CtrlZ -u root -- bash -s``.
   - Never `wsl … -- <command>` otherwise.
3. **Checks**: run, with Bash,
   `powershell -NoProfile -ExecutionPolicy Bypass -File "$USERPROFILE\Ctrl-Z\ctrlz.ps1" check`,
   or with PowerShell, `& "$env:USERPROFILE\Ctrl-Z\ctrlz.ps1" check`. **If neither tool
   exists in this session or can start**, stop right now, before anything else: say that
   Claude cannot run commands on this PC yet; the fix is to install Git for Windows
   (https://git-scm.com/download/win), or set `CLAUDE_CODE_GIT_BASH_PATH` to its
   `bash.exe` if it is installed somewhere unusual, then quit and relaunch the Claude app.
   Never have the person type the commands instead. Otherwise it is the procedure's
   step 1 check: read every field as the procedure says. Anything missing (WSL,
   usbipd-win, virtualization, automount still on) is installed or fixed only after the
   person's OK, with the commands the procedure gives.
4. **Procedure**: read
   `\\wsl.localhost\CtrlZ\opt\ctrl-z\repo\config\bench\CLAUDE.<lang>.md` in full and
   follow it to the letter. If your file tool refuses or fails on that path, read it with
   `cat /opt/ctrl-z/repo/config/bench/CLAUDE.<lang>.md` in the single-tool form above.
   If it is missing (no `CtrlZ` distribution yet, or not set up), first run, with the
   person's OK, the same command with `setup` instead of `check` (timeout 600000 ms;
   warn that it takes several minutes), then `check` again, then read it. If `setup`
   fails, read `detail` first: `HCS_E_HYPERV_NOT_INSTALLED` (or `virtualization` false)
   means the processor's virtualization or the Windows feature "Virtual Machine
   Platform" is off (BIOS/UEFI, then Windows Features), never an old WSL. If `setup`
   answers with `admin_command` (WSL missing or too old), give that command to the person
   to run in an administrator PowerShell, never run it yourself, and stop until it is done.
