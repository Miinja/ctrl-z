# Ctrl-Z — dossier de travail du poste / workshop PC working folder

Ce dossier sert à `/ctrlz` (récupération de données sur le disque d'un client). Lance
`/ctrlz` et suis la procédure qu'il fait lire. / This folder is for `/ctrlz` (data
recovery on a customer's disk). Run `/ctrlz` and follow the procedure it has you read.

Règles de ce poste, valables même hors de `/ctrlz` / Rules of this PC, even outside
`/ctrlz`:

- Ton outil Bash est Git Bash. Écris `$USERPROFILE`, jamais `%USERPROFILE%`. Chaque appel
  à `wsl` commence par `MSYS_NO_PATHCONV=1` (sinon `/dev/sdb` arrive déformé), ou passe
  les commandes par l'entrée standard : `wsl -d CtrlZ -u root -- bash -s <<'EOF'` …
  `EOF`. / Your Bash tool is Git Bash. Write `$USERPROFILE`, never `%USERPROFILE%`. Every
  `wsl` call starts with `MSYS_NO_PATHCONV=1` (otherwise `/dev/sdb` arrives mangled), or
  passes the commands on standard input: `wsl -d CtrlZ -u root -- bash -s <<'EOF'` …
  `EOF`.
- N'utilise que l'outil Bash : les garde-fous (`.claude/settings.json`) et le journal des
  commandes ne suivent que lui. / Use only the Bash tool: the guard-rails
  (`.claude/settings.json`) and the command log follow only that one.
- Ne modifie jamais `.claude/settings.json`, `log-command.ps1` ni `settings-version`, et
  ne contourne jamais un refus (script, encodage, autre outil). / Never edit
  `.claude/settings.json`, `log-command.ps1` or `settings-version`, and never get around
  a refusal (script, encoding, another tool).
- Le disque du client ne s'écrit jamais. / The customer's disk is never written to.
