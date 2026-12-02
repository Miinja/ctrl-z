# Ctrl-Z — dossier de travail du poste / workshop PC working folder

Ce dossier sert à `/ctrlz` (récupération de données sur le disque d'un client). Lance
`/ctrlz` et suis la procédure qu'il fait lire. / This folder is for `/ctrlz` (data
recovery on a customer's disk). Run `/ctrlz` and follow the procedure it has you read.

Règles de ce poste, valables même hors de `/ctrlz` / Rules of this PC, even outside
`/ctrlz`:

- Utilise l'outil Bash (Git Bash) si tu l'as, sinon l'outil PowerShell ; jamais cmd ni
  un autre moyen : les garde-fous (`.claude/settings.json`) et le journal des commandes
  suivent ces deux-là. C'est toi qui lances les commandes ; la personne n'en tape
  aucune, sauf celles que la procédure nomme. / Use the Bash tool (Git Bash) if you have it,
  otherwise the PowerShell tool; never cmd or any other way: the guard-rails
  (`.claude/settings.json`) and the command log follow those two. You run the commands;
  the person types none, except those the
  procedure names.
- Bash : `$USERPROFILE`, jamais `%USERPROFILE%`. Un seul outil Linux :
  `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e <outil> …` (sans shell ; sans
  `MSYS_NO_PATHCONV=1`, `/dev/sdb` arrive déformé). Tout le reste (tube, redirection,
  `cd`) par l'entrée standard : `wsl -d CtrlZ -u root -- bash -s <<'EOF'` … `EOF`. /
  Bash: `$USERPROFILE`, never `%USERPROFILE%`. A single Linux tool:
  `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e <tool> …` (no shell; without
  `MSYS_NO_PATHCONV=1`, `/dev/sdb` arrives mangled). Everything else (pipe, redirection,
  `cd`) on standard input: `wsl -d CtrlZ -u root -- bash -s <<'EOF'` … `EOF`.
- PowerShell : `$env:USERPROFILE`. Un seul outil Linux : `wsl.exe -d CtrlZ -u root -e
  <outil> …` (arguments avec `$ { } ( ) ; @ #` entre guillemets simples). Tout le reste :
  `$OutputEncoding = [Console]::InputEncoding = [Text.UTF8Encoding]::new($false)`, puis
  une chaîne `(@'` … `'@)` finie par une ligne `#`, envoyée par
  ``'@) -replace "`r" | wsl.exe -d CtrlZ -u root -- bash -s``. / PowerShell:
  `$env:USERPROFILE`. A single Linux tool: `wsl.exe -d CtrlZ -u root -e <tool> …`
  (arguments holding `$ { } ( ) ; @ #` in single quotes). Everything else: that
  `$OutputEncoding` line, then a here-string `(@'` … `'@)` ending with a `#` line, piped:
  ``'@) -replace "`r" | wsl.exe -d CtrlZ -u root -- bash -s``.
- Jamais `wsl … -- <commande>` autrement. / Never `wsl … -- <command>` otherwise.
- Ne modifie jamais `.claude/settings.json`, `log-command.ps1` ni `settings-version`, et
  ne contourne jamais un refus (script, encodage, autre outil). / Never edit
  `.claude/settings.json`, `log-command.ps1` or `settings-version`, and never get around
  a refusal (script, encoding, another tool).
- Le disque du client ne s'écrit jamais, et aucun outil Windows ne s'y lance (`chkdsk`,
  défragmentation, Explorateur, antivirus). / The customer's disk is never written to,
  and no Windows tool runs on it (`chkdsk`, defragmentation, Explorer, antivirus).
