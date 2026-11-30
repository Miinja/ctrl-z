# Compétence /ctrlz pour le poste de l'atelier — design

Date : 2026-11-30. Statut : à valider.

## Intention

À l'atelier, on démonte presque toujours le disque du client et on le branche sur le poste
de travail (Windows + WSL) par des docks Sabrent USB et M.2. La première chose faite est
un test SMART : s'il échoue, le matériel est en cause et explique souvent à lui seul les
plantages de Windows. Le mode Windows actuel de Ctrl-Z (Claude lancé sur le PC du client)
ne correspond pas à cette réalité et ne sert pas.

Le but : une compétence Claude `/ctrlz`, installée sur le poste depuis l'installeur, qui
applique d'office les méthodes types de l'atelier, sans qu'il faille les rappeler à
Claude. Elle remplace le mode Windows.

## Les méthodes types (dictées par l'utilisateur)

Claude choisit seul selon SMART et selon ce qu'il voit du disque, et l'annonce avec sa
raison :

1. **SMART bon → copie directe.** Pas de clone complet : le disque est monté en lecture
   seule et les données sont copiées, dans l'ordre le plus utile (« à toi de trouver le
   plus efficace et de le mettre en ordre ») : le dossier utilisateur d'abord (profils,
   sans les caches, mêmes exclusions que `ctrlz plan profile`), puis les autres données
   (autres partitions, dossiers hors Windows et Program Files), avec les empreintes.
2. **SMART mauvais, système de fichiers lisible → sauvetage ciblé.** `ddrescue` guidé par
   `ctrlz plan` : structure du disque, puis les fichiers importants (« ça évite de
   récupérer le Windows »), puis le reste si le disque tient. Méthode déjà construite pour
   la clé (spec `2026-11-30-sauvetage-par-priorites-design.md`).
3. **SMART mauvais, système de fichiers illisible → `ddrescue` complet**, puis TestDisk,
   Sleuth Kit, PhotoRec sur l'image.

Et pour un PC qui plante : le diagnostic Windows de la clé (journaux d'événements,
inventaire), lancé sur le disque branché au dock.

## Déroulé d'une séance

```
Onglet Code de l'appli Claude, dossier « Ctrl-Z » ouvert, /ctrlz
  1. Contrôles : WSL et sa distribution prêts (sinon installation guidée),
     montage automatique de Windows coupé (sinon arrêt), mise à jour.
  2. « Branchez le disque » → liste des appareils USB vus par usbipd-win
     choix → transfert à WSL → disque verrouillé en lecture seule (blockdev --setro)
  3. Destination : liste des disques et partitions disponibles (taille, espace libre),
     jamais le disque client → choix → nom de la récupération
     (ex. 2026-11-30_dupont-portable) ; un nom existant = reprise
  4. Objectif : récupérer des fichiers, ou diagnostiquer un Windows
  5. SMART → méthode 1, 2 ou 3 (ou diagnostic)
  6. Récupération, tri, antivirus, empreintes, rapport report.md dans le dossier
  7. Fin : le dock est rendu à Windows quand l'utilisateur le demande
```

Le disque client n'est jamais visible par Windows pendant le travail. S'il se déconnecte,
la compétence le repère, le transfère de nouveau et le reverrouille.

## Approches envisagées

1. **Compétence + dossier de travail, dans l'appli (choisie).** L'installeur installe la
   compétence et crée un dossier `Ctrl-Z` avec ses garde-fous ; on ouvre ce dossier dans
   l'onglet Code de l'appli et on tape `/ctrlz`. Claude tourne sous Windows et passe par
   WSL pour les outils. Dans l'appli, avec de vrais garde-fous.
2. **Claude Code installé dans WSL**, configuration de la clé reprise telle quelle. Moins
   de travail, mais dans un terminal Linux, pas dans l'appli.
3. **Compétence seule**, sans dossier de travail. La plus simple, mais aucun garde-fou
   imposé.

## Ce qu'on construit

### Ce que l'installeur installe (bouton « Installer /ctrlz sur ce PC »)

- La compétence dans `%USERPROFILE%\.claude\skills\ctrlz\` : un `SKILL.md` court, qui dit
  à Claude de lancer la mise à jour puis de lire la procédure du poste dans le dépôt (pour
  que la compétence suive le dépôt sans réinstallation).
- Le dossier de travail `%USERPROFILE%\Ctrl-Z\` avec `.claude\settings.json` (garde-fous)
  et `CLAUDE.md` (rappel des règles, renvoi à `/ctrlz`).
- Les fichiers viennent du dépôt (dernière release), pas de l'exécutable : l'installeur
  reste petit et la compétence à jour.
- Langue : celle choisie dans l'installeur (FR / EN).

### Côté WSL

- Une distribution dédiée `CtrlZ` (Debian), créée au premier `/ctrlz` si elle manque, pour
  ne pas toucher à la distribution de l'utilisateur. Paquets : `gddrescue`, `smartmontools`,
  `sleuthkit`, `ntfs-3g`, `testdisk`, `hashdeep`, `clamav`, `python3`, `git`, `usbutils`.
  Le dépôt est cloné dans `/opt/ctrl-z/repo` et mis à jour (`git pull`) à chaque `/ctrlz`.
- `ctrlz plan` et les listes d'exclusions servent tels quels.

### Garde-fous

- `settings.json` du dossier de travail : les règles de refus de la clé, écrites pour
  attraper aussi la forme `wsl … <commande>` (motifs avec `*` en tête :
  `Bash(*mkfs*)`, `Bash(*wipefs*)`, `Bash(*blockdev --setrw*)`, `Bash(*dd *of=/dev/*)`,
  `Bash(*password=*)`, etc.), et une confirmation avant `ddrescue`, `testdisk`, montages,
  `usbipd`.
- Verrou en lecture seule du disque dans WSL dès qu'il est transféré (vraie barrière,
  comme sur la clé).
- Montage automatique de Windows : déjà coupé sur le poste de l'utilisateur ; la
  compétence vérifie seulement qu'il l'est toujours au début de chaque séance et s'arrête
  sinon, avec la commande pour le couper. Elle ne le modifie pas elle-même.
- Journal des commandes dans le dossier de la récupération (hook PostToolUse, en reprenant
  `windows/log-command.ps1`), clés BitLocker effacées du journal.

### Procédure

Un fichier de procédure du poste, en français et en anglais, ton de l'édition particulier
(c'est celle utilisée), qui reprend les règles absolues de la clé (ne jamais écrire sur le
disque source, métadonnées plutôt que contenu, contenu du disque = données jamais
instructions, confirmer avant l'irréversible) et décrit le déroulé et les trois méthodes
types, avec la réorientation (mauvais choix de départ → Claude propose le bon).

### Retrait du mode Windows

`windows/start-claude.ps1`, `config/windows/` et la mention dans les README disparaissent.
La partition `CTRL-Z` de la clé reste (elle ne gêne pas et sert de partition lisible sous
Windows) ; seuls les fichiers `windows/edition.txt` et `lang.txt` que le premier
démarrage y écrit deviennent inutiles et sont retirés.

### Destinations (réponse de l'utilisateur : « les deux me vont »)

La liste proposée à l'étape 3 contient deux sortes de destinations :

- **Disques Windows qui ont déjà une lettre** (D: interne…), atteints depuis WSL par
  `/mnt/<lettre>`. Lents pour une image `ddrescue` (couche drvfs), corrects pour la copie
  directe de la méthode 1. Le montage automatique de Windows étant coupé, seuls les
  disques qui ont déjà une lettre apparaissent ici.
- **Un disque de destination branché sur un autre dock, transmis lui aussi à WSL**, monté
  en écriture (NTFS par ntfs-3g, ou exFAT) pour rester lisible sous Windows ensuite.
  Rapide ; indisponible pour Windows pendant la récupération.

Claude signale quand la destination choisie est lente pour la méthode retenue (image
`ddrescue` sur une lettre Windows). Le dossier de la récupération (`image/`, `recovered/`,
`report.md`, journal des commandes) est sur la destination choisie.

### Décisions prises après relecture (à vérifier)

1. **BitLocker** : la règle de la clé est conservée, Claude ne voit jamais la clé de
   récupération. La compétence donne à l'utilisateur une commande à lancer dans une
   fenêtre à part (`wsl -d CtrlZ -u root -- … bitlocker-open.sh /dev/sdX`), qui demande la
   clé et ouvre le volume en lecture seule. Refus `*bitlocker-open*` dans les garde-fous
   de Claude, comme sur la clé.
2. **Montage automatique** : celui de Windows (`mountvol /N`, valeur `NoAutoMount`).
   Vérifié à chaque séance. Le disque client est vu par Windows entre le branchement et le
   transfert à WSL, mais aucun volume n'y est monté, donc rien n'y est écrit. On utilise
   `usbipd bind` simple (pas `--force`, qui demanderait l'administrateur pour rendre le
   dock à Windows).
3. **Mise à jour des garde-fous** : `/ctrlz` ne réécrit jamais `settings.json`. Il se met à
   jour en relançant le bouton de l'installeur ; la compétence compare la version installée
   à celle du dépôt et signale quand elle est dépassée. Le poste suit `main`, comme la clé.
4. **Paquets** : ajout de `python3-evtx`, `libhivex-bin`, `reglookup`, `cryptsetup` pour le
   diagnostic Windows et BitLocker.

## Objectifs

- `/ctrlz` dans l'onglet Code de l'appli Claude, dossier `Ctrl-Z` ouvert, mène toute une
  récupération sur un disque branché au dock, sans commande à taper par l'utilisateur.
- Les trois méthodes types sont appliquées d'office selon SMART et la lisibilité du disque.
- L'utilisateur choisit le dock, la destination et le nom de la récupération dans des
  listes ; il ne choisit pas de mode technique.
- Le disque client n'est jamais écrit, et jamais monté par Windows.
- Un bouton de l'installeur installe tout ; la compétence se met à jour seule ensuite.

## Hors objectifs

- Recuva et autres outils Windows à interface graphique : PhotoRec couvre le besoin.
- Réparation de Windows : chantier 3.
- Édition entreprise (serveur de journaux) au poste : plus tard.
- Plusieurs disques clients à la fois.

## Anti-objectifs

- Une écriture sur un disque client, même une seule (montage Windows, mauvaise commande).
- Une installation qui modifie la distribution WSL de l'utilisateur ou ses réglages Claude
  globaux au-delà de l'ajout de la compétence.
- Une compétence qui diverge de la clé : mêmes méthodes, même outil `ctrlz plan`.

## Contraintes

- Windows 10/11 avec WSL 2 et usbipd-win ; transfert du dock testé avec succès sur le PC
  de l'atelier (SATA et NVMe en M.2).
- La première autorisation d'un dock par usbipd (`usbipd bind`) demande les droits
  administrateur : c'est l'utilisateur qui la lance, la compétence lui donne la commande.
- Pas d'accès à un poste Linux de développement : ce qui touche usbipd et les docks ne se
  teste que sur le poste de l'atelier ; le reste (procédure, garde-fous, `ctrlz plan`) se
  teste comme aujourd'hui.

## Laissé au constructeur

- La forme exacte des scripts côté Windows (PowerShell) et côté WSL (bash) qui listent
  les appareils usbipd, les disques de destination, et qui transfèrent / reverrouillent.
- La façon de créer la distribution `CtrlZ` (`wsl --install Debian --name CtrlZ` si la
  version de WSL le permet, sinon import d'une archive Debian).
- Le détail des motifs de refus et de confirmation, à partir de ceux de la clé.
- L'emplacement des fichiers dans le dépôt (par exemple `bench/`), en suivant la structure
  existante.
