# Compétence /ctrlz pour le poste de l'atelier — plan d'implémentation

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal :** une compétence `/ctrlz` pour Claude Code sur le poste Windows de l'atelier, installée par l'installeur avec un dossier de travail `Ctrl-Z` et ses garde-fous, qui mène une récupération sur un disque branché au dock (transmis à WSL par usbipd-win) avec les trois méthodes types ; le mode Windows actuel disparaît.

**Architecture :** Claude Code tourne sous Windows, dans le dossier `%USERPROFILE%\Ctrl-Z`. Un script PowerShell du dépôt (`bench/ctrlz.ps1`) fait tout ce qui est propre à Windows (contrôles, préparation de WSL, docks usbipd, lecteurs Windows) et répond en JSON ; tout le travail sur les disques se fait dans une distribution WSL dédiée `CtrlZ` avec les outils et le dépôt de la clé (`/opt/ctrl-z/repo`, `ctrlz plan`). La procédure que Claude suit est un fichier du dépôt, mis à jour par `git pull` ; la compétence installée ne fait que pointer dessus.

**Tech Stack :** PowerShell 5.1, Bash et Python 3 dans WSL (Debian), usbipd-win 4+, C# .NET Framework (installeur), Claude Code (compétence, `settings.json`, hook PostToolUse).

**Spec :** `docs/superpowers/specs/2026-11-30-competence-ctrlz-poste-design.md`

## Global Constraints

- Le disque client n'est jamais écrit, et jamais monté par Windows ; verrou `blockdev --setro` dès son transfert à WSL.
- Claude ne voit jamais une clé de récupération BitLocker : elle est tapée par l'utilisateur dans une fenêtre à part.
- La compétence ne modifie jamais le montage automatique de Windows ni son propre `settings.json` : elle vérifie et signale.
- Rien n'est modifié dans la distribution WSL de l'utilisateur ni dans ses réglages Claude globaux, en dehors de l'ajout du dossier de la compétence.
- Mêmes méthodes et même outil `ctrlz plan` que la clé ; le poste suit `main`.
- Messages et procédure en français et en anglais ; ton de l'édition particulier.
- Distribution WSL : `CtrlZ` (Debian). Dépôt : `/opt/ctrl-z/repo`. Dossier de travail : `%USERPROFILE%\Ctrl-Z`. Compétence : `%USERPROFILE%\.claude\skills\ctrlz`.
- Paquets WSL : `gddrescue smartmontools sleuthkit ntfs-3g exfatprogs testdisk hashdeep clamav python3 python3-evtx libhivex-bin reglookup cryptsetup git usbutils rsync`.

## Review Focus

1. **Montage automatique de Windows réactivé** (`NoAutoMount` absent ou 0) : `check` doit le signaler et la procédure doit arrêter la séance avant tout branchement. Test : `Check-AutoMount` sur les deux valeurs (Task 1).
2. **Dock jamais autorisé** (`usbipd state` : appareil non partagé) : `attach` ne doit pas échouer en silence mais rendre la commande administrateur `usbipd bind --busid <id>` à faire lancer. Test : cas « non partagé » (Task 1).
3. **Destination = disque client** : la liste des destinations ne doit jamais proposer le disque transmis comme source. Consigne et contrôle dans la procédure (Task 2) ; `drives` ne liste que des lecteurs Windows avec lettre (Task 1).
4. **Réglages dépassés** : `check` compare `settings-version` installé et celui du dépôt et le signale. Test (Task 1).
5. **Installation relancée** : l'installeur réécrit les fichiers de la compétence et du dossier, sans toucher aux dossiers de récupération déjà présents dans `Ctrl-Z`. Test dans l'autotest (Task 4).

---

## Structure des fichiers

| Fichier | Rôle |
|---|---|
| `bench/ctrlz.ps1` | côté Windows : `check`, `setup`, `devices`, `attach`, `detach`, `drives`, sortie JSON |
| `bench/setup-wsl.sh` | dans la distribution `CtrlZ` : paquets, clone ou mise à jour du dépôt |
| `bench/skill/SKILL.md` | la compétence installée (courte, renvoie à la procédure du dépôt) |
| `bench/workspace/CLAUDE.md` | règles du dossier de travail |
| `bench/workspace/.claude/settings.json` | garde-fous (refus, confirmations, hook) |
| `bench/workspace/settings-version` | numéro de version des garde-fous |
| `bench/log-command.ps1` | journal des commandes (repris de `windows/log-command.ps1`) |
| `config/bench/CLAUDE.fr.md`, `config/bench/CLAUDE.en.md` | procédure du poste |
| `installer/src/Bench.cs` | installation de la compétence et du dossier depuis le dépôt |
| `installer/src/MainForm.cs`, `Program.cs` | bouton, autotest |
| supprimés : `windows/`, `config/windows/` ; modifiés : `scripts/firstboot.sh`, README | retrait du mode Windows |

---

### Task 1 : `bench/ctrlz.ps1` et `bench/setup-wsl.sh`

**Files :**
- Create : `bench/ctrlz.ps1`, `bench/setup-wsl.sh`, `bench/ctrlz.tests.ps1`

**Interfaces :**
- Produces :
  - `powershell -NoProfile -ExecutionPolicy Bypass -File bench\ctrlz.ps1 <commande> [-BusId <id>] [-Lang fr|en]`, une ligne JSON sur la sortie standard, code 0 si la commande a réussi, 1 sinon (le JSON dit pourquoi : champ `error`, texte dans la langue).
  - `check` → `{"automount_off": bool, "wsl": bool, "distro": bool, "usbipd": bool, "settings_version": "<installé>", "repo_settings_version": "<dépôt>", "settings_outdated": bool}`. `automount_off` = `HKLM:\SYSTEM\CurrentControlSet\Services\mountmgr` valeur `NoAutoMount` = 1. `repo_settings_version` lu dans `\\wsl.localhost\CtrlZ\opt\ctrl-z\repo\bench\workspace\settings-version` s'il existe.
  - `setup` → crée la distribution si elle manque (`wsl --install Debian --name CtrlZ --no-launch`, puis toutes les commandes en `wsl -d CtrlZ -u root --`), lance `bench/setup-wsl.sh` dedans ; `{"ok": true}`.
  - `devices` → `{"devices": [{"busid": "2-4", "description": "...", "shared": bool, "attached": bool}]}` depuis `usbipd state` (JSON natif d'usbipd-win 4+).
  - `attach -BusId <id>` → si l'appareil n'est pas partagé : code 1, `{"error": "...", "admin_command": "usbipd bind --busid <id>"}` ; sinon `usbipd attach --wsl CtrlZ --busid <id>` et `{"ok": true}`.
  - `detach -BusId <id>` → `usbipd detach --busid <id>`.
  - `drives` → `{"drives": [{"letter": "D", "label": "...", "fs": "NTFS", "size": n, "free": n, "wsl_path": "/mnt/d"}]}` depuis `Get-Volume` (lettre présente, disque non amovible ou amovible).
  - Les fonctions pures `Test-AutoMountOff([object]$value) -> bool`, `ConvertFrom-UsbipdState([string]$json) -> object[]`, `Test-SettingsOutdated([string]$installed, [string]$repo) -> bool` sont définies en haut du script et testables en le chargeant par dot-source avec `-NoRun`.
  - `bench/setup-wsl.sh` (root, dans `CtrlZ`) : `apt-get install -y` des paquets de Global Constraints, clone de `https://github.com/Miinja/ctrl-z.git` dans `/opt/ctrl-z/repo` s'il manque, sinon `git pull --ff-only` ; idempotent ; lien `/usr/local/bin/ctrlz` vers `scripts/session.sh` pour `ctrlz plan`.

- [ ] **Step 1 : écrire `bench/ctrlz.tests.ps1`** (sans Pester : assertions `if (-not ...) { throw }`, sortie `ok` par test) :
  - `Test-AutoMountOff 1` vrai ; `Test-AutoMountOff 0`, `$null` faux.
  - `ConvertFrom-UsbipdState` sur `{"Devices":[{"BusId":"2-4","Description":"JMicron USB","PersistedGuid":null,"ClientIPAddress":null},{"BusId":"3-1","Description":"Realtek RTL9210","PersistedGuid":"aaaa-bbbb","ClientIPAddress":"172.20.0.2"}]}` → deux appareils ; le premier `shared` faux, `attached` faux ; le second `shared` vrai, `attached` vrai.
  - `Test-SettingsOutdated "3" "4"` vrai ; `"4" "4"` faux ; `"4" ""` faux (dépôt absent : rien à signaler).
- [ ] **Step 2 : lancer** `powershell -NoProfile -File bench\ctrlz.tests.ps1` → échec (script absent).
- [ ] **Step 3 : écrire `bench/ctrlz.ps1` et `bench/setup-wsl.sh`** selon les interfaces.
- [ ] **Step 4 : relancer les tests** → tous `ok` ; `bash -n bench/setup-wsl.sh` sans sortie ; analyse PowerShell sans erreur : `powershell -NoProfile -Command "[void][System.Management.Automation.Language.Parser]::ParseFile('bench\ctrlz.ps1',[ref]$null,[ref]$e); $e.Count"` → `0`.
- [ ] **Step 5 : commit** `git add bench && git commit -m "Poste : script Windows (contrôles, WSL, docks, lecteurs) et préparation de WSL"`

---

### Task 2 : procédure du poste

**Files :**
- Create : `config/bench/CLAUDE.fr.md`, `config/bench/CLAUDE.en.md`

**Interfaces :**
- Consumes : les commandes et JSON de `bench/ctrlz.ps1` (Task 1) ; `ctrlz plan` (dans `CtrlZ` : `wsl -d CtrlZ -u root -- ctrlz plan …`), ses codes de sortie et fichiers ; `bitlocker-open.sh`.

- [ ] **Step 1 : écrire la procédure** en reprenant de `config/personal/CLAUDE.<langue>.md` les règles absolues, le classement SMART, les méthodes de récupération, le tri, les empreintes, le rapport et la réorientation, et en remplaçant ce qui est propre à la clé par le déroulé du poste (spec, section « Déroulé d'une séance ») :
  1. `check` ; montage automatique pas coupé → arrêt, en donnant `mountvol /N` à lancer en administrateur ; distribution absente → `setup` ; réglages dépassés → le dire et conseiller de relancer le bouton de l'installeur ; mise à jour (`setup` fait le `git pull`).
  2. `devices` → présenter la liste en clair, faire choisir ; `attach` ; appareil non partagé → donner `admin_command` à lancer et attendre ; puis dans WSL `lsblk -o NAME,SIZE,MODEL,SERIAL,TRAN` pour identifier le disque, faire confirmer par le numéro de série, `blockdev --setro`, et le vérifier.
  3. Destinations : les `drives` (copie directe : rapide assez ; image `ddrescue` : lent, le dire) et les disques d'un autre dock transmis à WSL (jamais le disque source, comparer les numéros de série) ; faire choisir, demander le nom de la récupération, créer `<destination>/Ctrl-Z/<AAAA-MM-JJ>_<nom>/` avec `image/`, `recovered/`, `notes.md` ; nom existant → reprise.
  4. Objectif (récupérer ou diagnostiquer), SMART, puis la méthode type (spec, section « Les méthodes types ») : 1 copie directe (montage `ntfs-3g -o ro`, `rsync` du profil sans les caches avec `--exclude-from` construit depuis `scripts/rescue/profile-exclude.txt`, puis autres données, `hashdeep`) ; 2 sauvetage ciblé (déroulé `ctrlz plan` de la procédure de la clé : `init`, `truncate`, `metadata`, cible, `used`, passes complètes) ; 3 `ddrescue` complet puis TestDisk, Sleuth Kit, PhotoRec.
  5. BitLocker : donner à l'utilisateur la commande à lancer dans une autre fenêtre (`wsl -d CtrlZ -u root -- /opt/ctrl-z/repo/scripts/bitlocker-open.sh /dev/sdX`), ne jamais demander la clé.
  6. Fin : `detach` quand l'utilisateur le demande.
- [ ] **Step 2 : vérifier** que les deux fichiers ont le même nombre de sections : `grep -c "^#" config/bench/CLAUDE.fr.md config/bench/CLAUDE.en.md` → même nombre.
- [ ] **Step 3 : commit** `git commit -m "Poste : procédure de Claude (déroulé, trois méthodes types)"`

---

### Task 3 : compétence, dossier de travail, garde-fous, journal

**Files :**
- Create : `bench/skill/SKILL.md`, `bench/workspace/CLAUDE.md`, `bench/workspace/.claude/settings.json`, `bench/workspace/settings-version` (contenu `1`)
- Move : `windows/log-command.ps1` → `bench/log-command.ps1` (journal : `RECOVERY_JOURNAL`, sinon `notes/commands.jsonl` du dossier de travail)

**Interfaces :**
- Produces : les fichiers que l'installeur copie (Task 4), sous ces mêmes chemins relatifs au dépôt.
- `SKILL.md` : en-tête `name: ctrlz`, `description` bilingue courte (« Récupération de données à l'atelier : disque client sur dock… ») ; corps : lancer `check`/`setup`, puis lire `\\wsl.localhost\CtrlZ\opt\ctrl-z\repo\config\bench\CLAUDE.<langue>.md` (langue dans `%USERPROFILE%\Ctrl-Z\lang.txt`) et la suivre ; si ce fichier est absent, `setup` d'abord.
- `settings.json` : `deny` = les refus de `config/personal/settings.json` réécrits avec `*` en tête (pour attraper `wsl … <commande>` et `powershell …`), plus `Bash(*usbipd bind --force*)`, `Bash(*mountvol*)`, `Bash(*NoAutoMount*)` (la compétence ne change pas ces réglages) ; `ask` = `*ddrescue*`, `*testdisk*`, `*photorec*`, `*mount *`, `*ntfsfix*`, `*fsck*`, `*usbipd attach*`, `*usbipd detach*`, `*rsync *`, `*ext4magic*` ; hook PostToolUse `powershell -NoProfile -ExecutionPolicy Bypass -File "%USERPROFILE%\Ctrl-Z\log-command.ps1"`.

- [ ] **Step 1 : écrire les fichiers.**
- [ ] **Step 2 : vérifier** `python -m json.tool bench/workspace/.claude/settings.json` sans erreur, et qu'aucun motif de refus de `config/personal/settings.json` ne manque : script Python ad hoc qui compare les deux listes (chaque refus de la clé a son équivalent `*…*`).
- [ ] **Step 3 : commit** `git commit -m "Poste : compétence /ctrlz, dossier de travail et garde-fous"`

---

### Task 4 : bouton de l'installeur

**Files :**
- Create : `installer/src/Bench.cs`
- Modify : `installer/src/MainForm.cs` (lien « Installer /ctrlz sur ce PC » sous l'étape 3), `installer/src/Program.cs` (autotest)

**Interfaces :**
- Consumes : `Releases.Repo` ; fichiers des Tasks 1 et 3.
- Produces :
  - `Bench.Files` : tableau des chemins du dépôt à installer et de leur destination : `bench/skill/SKILL.md` → `<skills>\ctrlz\SKILL.md` ; `bench/workspace/CLAUDE.md`, `bench/workspace/.claude/settings.json`, `bench/workspace/settings-version`, `bench/log-command.ps1`, `bench/ctrlz.ps1` → `<work>\…` (même nom ; `ctrlz.ps1` aussi dans `<work>`).
  - `Bench.Install(string skillsDir, string workDir, string lang, Func<string, byte[]> fetch)` : écrit chaque fichier (en remplaçant), écrit `<work>\lang.txt`, ne touche à rien d'autre dans `<work>`. `fetch(path)` télécharge `https://raw.githubusercontent.com/<Repo>/main/<path>` en production, lit un dossier local dans l'autotest.
- [ ] **Step 1 : autotest** dans `--selftest` : `Bench.Install` dans un dossier temporaire avec un `fetch` local sur le dépôt ; contrôler que tous les fichiers existent, que `lang.txt` vaut la langue, et qu'un fichier `<work>\2026-01-01_test\notes.md` créé avant est intact après une seconde installation. Lignes `bench_install: True`, `bench_keeps_jobs: True`.
- [ ] **Step 2 : compiler et lancer l'autotest** → échec (classe absente).
- [ ] **Step 3 : écrire `Bench.cs`, le lien dans `MainForm.cs`** (message de fin : « Ouvrez le dossier Ctrl-Z dans l'onglet Code de l'appli Claude, puis tapez /ctrlz ») et l'autotest.
- [ ] **Step 4 : compiler (`installer/build.ps1 -NoElevation`), lancer l'autotest** → les deux lignes `True` ; capture d'écran `--screenshot … fr start` pour vérifier le lien.
- [ ] **Step 5 : commit** `git commit -m "Installeur : installation de /ctrlz sur le poste"`

---

### Task 5 : retrait du mode Windows et documentation

**Files :**
- Delete : `windows/start-claude.ps1`, `config/windows/` (le `log-command.ps1` a été déplacé en Task 3)
- Modify : `scripts/firstboot.sh` (retirer l'écriture de `windows/edition.txt` et `lang.txt` et la mention « mode Windows » des messages ; la partition `CTRL-Z` reste), `README.md`, `README.fr.md` (section « Mode Windows » remplacée par « Au poste de l'atelier : /ctrlz », arborescence, statut : « testé sur fichiers, jamais sur le poste »)

- [ ] **Step 1 : supprimer, modifier.**
- [ ] **Step 2 : vérifier** `git grep -n "start-claude\|config/windows\|Mode Windows\|Windows mode"` → aucune ligne hors `docs/` ; `bash -n scripts/firstboot.sh` ; `python -m unittest discover -s tests` toujours vert.
- [ ] **Step 3 : commit** `git commit -m "Mode Windows retiré au profit de /ctrlz au poste"`
