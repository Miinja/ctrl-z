# Réparer Windows — plan d'implémentation

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** un troisième but de la clé, où Claude répare Windows en écrivant sur le disque désigné.

**Architecture:** le lanceur garde tout verrouillé jusqu'à l'accord, puis `scripts/windows-repair.sh` (root) contrôle, sauvegarde, déverrouille et monte. Claude travaille sur les montages, sans root. La seule écriture de registre passe par `ctrlz service`.

**Tech Stack:** Bash, Python 3 et python3-hivex (déjà dans l'image), ntfs-3g.

**Spec:** `docs/superpowers/specs/2026-12-02-reparer-windows-design.md`

## Global Constraints

- Les buts « récupérer » et « diagnostiquer » restent en lecture seule.
- Aucune écriture avant une sauvegarde complète et relue.
- Claude ne lève jamais un verrou. **Écart avec la conception, plus strict** : la liste des interdits ne change dans aucun but, donc pas de variante de `managed-settings.json`.
- Pas de nouveau paquet : l'essai du WinRE (`ovmf`, `wimtools`) et l'écriture BitLocker demandent un disque de test ; d'ici là, outils Microsoft proposés et BitLocker refusé, comme la conception le prévoit.
- Textes en français et en anglais ; code et commentaires en anglais.

## Review Focus

1. Sauvegarde impossible (destination pleine) : le disque reste verrouillé et monté en lecture seule.
2. NTFS qui retombe en lecture seule sans erreur : refus, verrou remis.
3. Ruche « sale » (journaux pas rejoués) : `ctrlz service` refuse, rien n'est écrit.
4. Session coupée puis relancée : les montages en écriture sont fermés avant de reverrouiller.
5. `repair.tsv` modifié dans le dossier de travail : un périphérique d'un autre disque est refusé.

## Tâche 1 — `ctrlz service <ruche SYSTEM> <service> <0-4>`

- Créer `scripts/windows-service.py`, `tests/test_service.py` ; aiguillage dans `scripts/session.sh`.
- [ ] Tests : ruche sale refusée ; nom de service avec `\` refusé ; valeur hors 0-4 refusée ; l'ancienne valeur est affichée, le fichier n'est pas remplacé mais réécrit (même inode).

## Tâche 2 — `windows-repair.sh check|open|close`

- Créer `scripts/windows-repair.sh`, `tests/test-repair.sh` (root, boucle, dans `tests/run.sh`) ; `windows-detect.sh` écrit `repair.tsv` ; `ci_path` passe dans `lib.sh`.
- Codes de `check` : 0 oui, 3 SMART en échec, 4 Windows endormi, 5 BitLocker, 6 pas de Windows.
- [ ] Tests : points 1, 2 et 5 ci-dessus ; partition hors Windows toujours verrouillée ; sauvegarde identique à l'original ; `close` reverrouille tout.

## Tâche 3 — Lanceur et permissions

- `scripts/session.sh` (but `repair`), `config/repair.json`, `scripts/update.sh` (`CR_REPAIR=1`).
- [ ] Un refus ou un échec ramène au diagnostic en lecture seule, avec la raison.
- [ ] À la sortie de Claude : démontage, verrou, permissions habituelles.

## Tâche 4 — Procédures et README

- `config/{personal,business}/CLAUDE.{fr,en}.md`, `README*.md`.
- [ ] « Réparé » seulement après un vrai démarrage ; « pas encore essayé » dans le README.
