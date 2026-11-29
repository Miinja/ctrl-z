# Sauvetage par priorités — design

Date : 2026-11-30. Statut : à valider.

## Intention

Ctrl-Z sert dans l'atelier, pour l'instant en édition particulier. Sur un disque qui
lâche, ce qui a fait gagner le plus de temps en pratique : sauver d'abord les octets des
fichiers importants, puis seulement le reste du disque. Aujourd'hui Claude ne le fait que
si le technicien le lui demande, et calcule les plages d'octets à la main, lentement et
sans garantie. Le but : que ce soit la méthode normale, faite à chaque fois et de la même
façon.

Ce design couvre le premier des trois chantiers convenus :

1. **Sauvetage par priorités** (ce document).
2. Compétence `/ctrlz` pour le poste de l'atelier (Windows + WSL, disques branchés par
   des docks Sabrent USB et M.2, passés à WSL avec usbipd-win : essai concluant sur le PC
   de l'atelier). Design séparé, plus tard. Elle reprendra l'outil et les consignes
   décrits ici ; d'où la contrainte « doit tourner dans WSL » plus bas.
3. Réparation Windows de bout en bout. Design séparé, plus tard.

## Le déroulé voulu

1. **SMART d'abord.** L'état du disque décide : sain → clonage complet habituel ;
   dégradé ou mourant → sauvetage par priorités.
2. **Zones vitales du système de fichiers.** Pour NTFS : secteur de démarrage puis la
   table des fichiers ($MFT, qui peut être fragmentée) et son miroir. Sans elle, on ne
   sait pas où sont les fichiers.
3. **Cible du job**, que Claude déduit du besoin du client exprimé en clair :
   - **Profil utilisateur** : tout `C:\Users\<nom>\` (tous les profils réels), données
     utiles comprises (profils de navigateur, favoris, mots de passe, Outlook,
     Thunderbird, sauvegardes de jeux, réglages des logiciels), **sans** ce qui ne sert
     à rien : caches de navigateurs et d'applications, fichiers temporaires, vignettes,
     vidages de plantage.
   - **Photos, vidéos, documents** : les fichiers de ces types partout sur le volume,
     repérés par leur extension.
   Les plages d'octets de ces fichiers sont lues par `ddrescue`, des plus petits fichiers
   aux plus gros, pour en sauver le plus grand nombre le plus vite.
4. **Le reste**, avec la méthode habituelle (passe rapide, puis reprise des zones
   difficiles), en ne lisant que l'espace occupé du volume quand c'est possible.

Tout passe par la même image et le même fichier de suivi (mapfile) de `ddrescue` : rien
n'est lu deux fois, et le technicien peut arrêter après l'étape 3 si le disque meurt.

## Approches envisagées

1. **Un outil complet `ctrlz rescue`** qui enchaîne tout le déroulé. Fiable et testable,
   mais le plus de travail.
2. **Seulement des consignes** dans la procédure : Claude tape tout lui-même. Rapide à
   écrire, mais c'est la situation actuelle mieux rédigée ; le calcul des plages, refait
   de tête sur un disque qui meurt, reste lent et faux sans que ça se voie.
3. **Outils existants** : `ddrutility` (ne lire que l'espace occupé d'un NTFS) ;
   HDDSuperClone (vise des fichiers, mais version complète payante, absent de Debian).
   Ne savent pas viser « le profil utilisateur » ni « les photos ».

**Choix (validé)** : une voie entre 1 et 2. **Un seul petit outil, `ctrlz plan`**, pour
la seule partie où une erreur ne se voit pas (calculer les plages) ; **tout le reste en
consignes** pour Claude (SMART, ordre des étapes, commandes `ddrescue`, décision
d'arrêter). L'idée de l'approche 3 est reprise pour l'étape 4.

## Ce qu'on construit

### `ctrlz plan`

Sous-commande du lanceur, comme `ctrlz events` (même aiguillage au début de
`scripts/session.sh`, code dans un script Python du dépôt, comme
`scripts/windows-inspect.py`).

Elle lit une **image partielle** (le fichier image de `ddrescue`, où les zones non encore
lues sont des zéros) et écrit un **fichier de domaine** au format mapfile de `ddrescue`,
à passer avec `ddrescue -m`.

Modes :

- **`mft`** : à partir du secteur de démarrage NTFS (lu en premier), donne les plages de
  la $MFT et de son miroir. Si la $MFT est fragmentée, ses plages se lisent dans son
  propre premier enregistrement : l'outil se rappelle après une première lecture, ou
  indique qu'il faut le relancer. Le nombre d'appels nécessaires est affiché.
- **`profile`** : profil utilisateur, avec la liste d'exclusions.
- **`media`** : photos, vidéos, documents, par extension.
- **`used`** : tout l'espace occupé du volume (bitmap NTFS), pour l'étape 4.

Entrées : l'image et son mapfile `ddrescue` (voir décisions 5 et 6 : les volumes se
trouvent dans la table de partitions de l'image).

Sorties :

- le fichier de domaine, plages triées comme demandé (petits fichiers d'abord pour
  `profile` et `media`) et fusionnées quand elles se touchent ;
- un résumé lisible : nombre de fichiers visés, taille totale à lire, nombre de fichiers
  dont l'enregistrement MFT est illisible (donc introuvables à ce stade) ;
- la liste des fichiers visés (chemin, taille), pour pouvoir dire au client ce qui a été
  visé et ce qui manque.

Les fichiers résidents (contenus dans leur enregistrement MFT) n'ont pas de plage à
lire : ils sont déjà sauvés avec la MFT. Les fichiers compressés ou fragmentés donnent
plusieurs plages ; c'est normal.

Comportement sur une image incomplète : un enregistrement MFT illisible (zéros) est
compté et ignoré, jamais une erreur fatale. Un dossier dont l'enregistrement manque fait
perdre son chemin à ses fichiers : ils restent visés par `media` (extension connue), et
comptés comme « chemin inconnu » pour `profile`.

### Les listes

Dans un fichier du dépôt, lisible et modifiable sans toucher au code :

- **Exclusions du profil** (motifs de chemin sous `Users\<nom>\`), au moins : caches et
  « Code Cache », « GPUCache », « Service Worker\CacheStorage » des navigateurs Chromium
  (Chrome, Edge, Brave, Opera), `cache2` de Firefox, `AppData\Local\Temp`,
  `INetCache`, `thumbcache_*`, `CrashDumps`, `AppData\Local\Microsoft\Windows\Explorer`
  (vignettes), caches de Teams, Discord, Spotify, Steam `htmlcache`, `npm-cache`,
  `pip\cache`. Les dossiers de profil absents (`Default`, `Public`, `All Users`) ne
  sont pas des profils.
- **Extensions des médias** : photos (dont RAW des appareils courants et HEIC), vidéos,
  documents (bureautique, PDF, texte, comptabilité courante).

### Consignes (procédure de la clé et future compétence)

Dans `config/personal/CLAUDE.fr.md` et `.en.md`, et pareil pour `config/business/`,
l'étape « Cloner » devient le déroulé ci-dessus.

**Le technicien ne tape aucune commande et ne choisit aucun mode.** Au démarrage, le
menu de l'assistant reste celui d'aujourd'hui : « Récupérer des fichiers » ou
« Diagnostiquer Windows ». Ce choix charge les consignes du cas. Dans la récupération,
Claude décide lui-même de la méthode :

- il lit SMART et classe le disque (déjà décrit) : sain → clonage complet ; dégradé ou
  mourant → sauvetage par priorités, qu'il annonce avec sa raison ;
- il demande en clair ce dont le client a besoin (« tout son profil », « ses photos »,
  « un fichier précis ») et en déduit la cible (`profile`, `media`, ou les deux à la
  suite) ;
- il lance lui-même `ctrlz plan` et `ddrescue` à chaque étape, toujours sur la même
  image et le même mapfile ;
- **si le choix du départ ne correspond pas au besoin** (récupération choisie alors que
  le PC ne démarre plus et que les fichiers ne sont pas en cause, ou l'inverse ; volume
  non NTFS ; disque bien plus sain ou bien plus mal en point que décrit), il le dit, avec
  sa raison, et propose la méthode ou le mode adapté. Il bascule sur accord du
  technicien, sans relancer la session quand c'est possible, et le note dans le journal
  du job ;
- après chaque étape : pourcentage lu (`ddrescuelog`), et décision du technicien de
  continuer ou d'arrêter si le disque se dégrade ;
- si le volume n'est pas NTFS (ext4, APFS, exFAT…), ou si le secteur de démarrage NTFS
  est illisible : pas de sauvetage par priorités, clonage habituel.

Les commandes `ddrescue` restent soumises à confirmation (permissions existantes).

### Décisions prises après relecture (à vérifier)

Points soulevés par la relecture, tranchés par Claude ; à corriger si besoin.

1. **« Petits fichiers d'abord » se fait par tranches.** `ddrescue` lit un domaine dans
   l'ordre du disque, pas dans l'ordre des lignes. `profile` et `media` écrivent donc
   plusieurs fichiers de domaine par tranche de taille (par exemple moins de 1 Mo, de
   1 à 50 Mo, au-delà), chacun lancé comme une passe `ddrescue -m` sur la même image et
   le même mapfile.
2. **Après le sauvetage, on extrait comme d'habitude : montage en lecture seule.** Le
   domaine `mft` contient donc, en plus de la $MFT et de son miroir, ce qu'il faut pour
   monter le volume et parcourir les dossiers : fichiers système ($LogFile, $Volume,
   $AttrDef, $Bitmap, $UpCase, $Secure, enregistrements $AttrList) et index des dossiers
   ($I30). Les dossiers d'abord pour `profile`, tous pour `media`.
3. **Fichiers supprimés exclus** de `profile` et `media` : on vise ce que le client
   utilise. Ils restent récupérables par les outils habituels une fois le reste lu.
4. **« Le reste » se fait en deux temps** : `used` (espace occupé de tous les volumes
   NTFS) puis tout le disque restant (espace libre, autres partitions comme EFI et
   récupération), sauf si le technicien arrête parce que le disque meurt. L'espace libre
   compte pour les fichiers supprimés et PhotoRec.
5. **Plusieurs volumes** : l'outil lit la table de partitions de l'image. `media` et
   `used` couvrent tous les volumes NTFS ; `profile` le ou les volumes qui ont un dossier
   `Users`. Un seul fichier de domaine par tranche, toutes partitions fusionnées.
6. **L'outil lit aussi le mapfile de `ddrescue`**, en plus de l'image : c'est la seule
   façon de distinguer « pas encore lu » de « vraiment vide » (des enregistrements MFT
   peuvent être à zéro). Une plage non lue est traitée comme illisible.

## Objectifs

- Le technicien ne tape aucune commande et ne choisit aucun mode technique : il choisit
  « Récupérer » ou « Diagnostiquer », puis répond en clair aux questions de Claude.
- Sur un disque dégradé en NTFS, la méthode par priorités est proposée d'office.
- Un mauvais choix de départ est repéré par Claude, qui oriente vers le mode adapté.
- Les plages calculées couvrent exactement les fichiers visés : après lecture du seul
  domaine `profile` (ou `media`), ces fichiers se relisent intacts depuis l'image.
- Les fichiers exclus (caches) ne sont pas lus à l'étape 3.
- Le même outil tourne sur la clé (Debian trixie) et dans WSL (Ubuntu ou Debian).

## Hors objectifs

- Autres systèmes de fichiers que NTFS (ext4, APFS, HFS+, exFAT, FAT) : clonage
  habituel.
- Volumes chiffrés BitLocker : la cible est déchiffrée seulement après le clonage ;
  pas de sauvetage par priorités sur un volume chiffré dans cette version.
- Liste après coup des fichiers visés qui ont des secteurs illisibles (ce que fait
  `ddru_ntfsfindbad`) : utile, mais plus tard.
- La compétence `/ctrlz` et son installation : chantier 2.
- Toute écriture sur le disque source : interdite, comme partout dans le projet.

## Anti-objectifs (échec même si « ça marche »)

- Un fichier annoncé comme sauvé alors qu'une de ses plages manque au domaine.
- Une erreur fatale de l'outil sur une image incomplète, au moment où le disque meurt.
- Un calcul si lent qu'il coûte plus de temps qu'il n'en fait gagner : sur un profil de
  plusieurs centaines de milliers de fichiers, le plan doit sortir en quelques minutes
  au plus.

## Contraintes

- Le disque source reste verrouillé en lecture seule ; l'outil ne lit que l'image.
- Paquets Debian trixie seulement, et disponibles aussi dans WSL. Pas de dépendance
  téléchargée à l'exécution.
- Messages en français et en anglais (`CR_LANG`), comme les autres outils du lanceur.

## Laissé au constructeur

- La façon de lire la MFT : Sleuth Kit en ligne de commande (`fls`, `istat`, trop lent
  s'il faut un appel par fichier), sa bibliothèque Python si le paquet existe dans
  trixie, ou une lecture directe des enregistrements MFT en Python. Choisir d'après la
  contrainte de vitesse.
- `used` : réutiliser `ddru_ntfsbitmap` (paquet `ddrutility`) s'il est dans trixie, ou
  lire le bitmap NTFS soi-même.
- Le nom et l'emplacement exacts des fichiers de listes et du script.
- Le jeu de tests : une image NTFS fabriquée (dans un conteneur `debian:trixie`, avec
  `mkntfs` et `ntfs-3g`) contenant un faux profil (documents, profil de navigateur,
  caches), des médias, des fichiers fragmentés et résidents. Vérifier qu'après lecture
  du seul domaine `mft` puis `profile` dans une image vierge, les fichiers visés se
  relisent avec la bonne empreinte et que les caches sont absents ; et qu'une image où
  des enregistrements MFT sont mis à zéro ne fait pas planter l'outil. Les tests vivent
  dans le dépôt (les essais passés étaient dans des dossiers temporaires et se sont
  perdus).
