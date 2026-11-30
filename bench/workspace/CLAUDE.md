# Ctrl-Z — dossier de travail du poste / workshop PC working folder

Ce dossier sert à `/ctrlz` (récupération de données sur le disque d'un client). Lance
`/ctrlz` et suis la procédure qu'il fait lire. / This folder is for `/ctrlz` (data
recovery on a customer's disk). Run `/ctrlz` and follow the procedure it has you read.

Règles de ce poste, valables même hors de `/ctrlz` / Rules of this PC, even outside
`/ctrlz`:

- Ton outil Bash est Git Bash. Écris `$USERPROFILE`, jamais `%USERPROFILE%`. Un seul
  outil Linux : `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e <outil> …` (sans shell ; sans
  `MSYS_NO_PATHCONV=1`, `/dev/sdb` arrive déformé). Tout le reste (tube, redirection,
  `cd`) par l'entrée standard : `wsl -d CtrlZ -u root -- bash -s <<'EOF'` … `EOF`. Jamais
  `wsl … -- <commande>` autrement. / Your Bash tool is Git Bash. Write `$USERPROFILE`,
  never `%USERPROFILE%`. A single Linux tool: `MSYS_NO_PATHCONV=1 wsl -d CtrlZ -u root -e
  <tool> …` (no shell; without `MSYS_NO_PATHCONV=1`, `/dev/sdb` arrives mangled).
  Everything else (pipe, redirection, `cd`) on standard input:
  `wsl -d CtrlZ -u root -- bash -s <<'EOF'` … `EOF`. Never `wsl … -- <command>`
  otherwise.
- N'utilise que l'outil Bash : les garde-fous (`.claude/settings.json`) et le journal des
  commandes ne suivent que lui. / Use only the Bash tool: the guard-rails
  (`.claude/settings.json`) and the command log follow only that one.
- Ne modifie jamais `.claude/settings.json`, `log-command.ps1` ni `settings-version`, et
  ne contourne jamais un refus (script, encodage, autre outil). / Never edit
  `.claude/settings.json`, `log-command.ps1` or `settings-version`, and never get around
  a refusal (script, encoding, another tool).
- Le disque du client ne s'écrit jamais. / The customer's disk is never written to.
