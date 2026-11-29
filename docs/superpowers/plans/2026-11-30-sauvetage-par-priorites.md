# Sauvetage par priorités — plan d'implémentation

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal :** un outil `ctrlz plan` qui calcule, à partir d'une image `ddrescue` partielle et de son mapfile, les zones à lire en priorité (métadonnées NTFS, profil utilisateur, médias, espace occupé), et des consignes qui font que Claude mène seul le sauvetage par priorités.

**Architecture :** trois modules Python en bibliothèque standard seulement (`scripts/rescue/`) : mapfile et domaines `ddrescue`, partitions et secteur de démarrage NTFS, lecture de la MFT. Un script `scripts/ctrlz-plan.py` les assemble en quatre modes. `ctrlz plan` y aiguille depuis `scripts/session.sh`, comme `ctrlz events`. Les procédures de Claude décrivent le déroulé ; le technicien ne tape rien.

**Tech Stack :** Bash, Python 3 (bibliothèque standard), `unittest`, GNU ddrescue, ntfs-3g/mkntfs pour fabriquer l'image de test, conteneur `debian:trixie`.

**Spec :** `docs/superpowers/specs/2026-11-30-sauvetage-par-priorites-design.md`

## Global Constraints

- Le disque source n'est jamais lu ni écrit par l'outil : il ne lit que l'image et le mapfile.
- Bibliothèque standard Python seulement ; aucun paquet nouveau, rien de téléchargé à l'exécution. Doit tourner sur la clé (Debian trixie) et dans WSL (Ubuntu ou Debian).
- Code et commentaires en anglais (convention du dépôt) ; messages affichés en français et en anglais avec `t(fr, en)` selon `CR_LANG`, comme `scripts/windows-inspect.py`.
- NTFS seulement ; tout autre volume → pas de plan, clonage habituel.
- Une image incomplète n'est jamais une erreur fatale : enregistrement illisible = compté et ignoré.
- Fichiers supprimés exclus de `profile` et `media`.
- Plan d'un volume de plusieurs centaines de milliers de fichiers en quelques minutes au plus.
- Tranches de taille : moins de 1 Mo, de 1 à 50 Mo, au-delà (1 Mo = 1 000 000 octets, comme `UsbDisk.FormatSize`).

## Review Focus

1. **Région déjà tentée et en échec** (statut `-`, `*` ou `/` dans le mapfile) : `metadata` ne doit pas la redemander indéfiniment ; seules les zones encore `?` sont demandées, sinon l'appel suivant boucle. Test : `test_metadata_stops_on_bad_area` (Tâche 4).
2. **Disque sans table de partitions** (NTFS au secteur 0, « superfloppy », courant sur les disques externes) : doit être vu comme un volume. Test : `test_superfloppy` (Tâche 1).
3. **Image plus courte que le disque** (fichier image creux, fin jamais écrite) : lire au-delà de la fin du fichier rend des zéros, pas une exception. Test : `test_read_past_end` (Tâche 1).
4. **Fichier très fragmenté** dont les morceaux sont dans des enregistrements d'extension : toutes ses plages doivent être dans le domaine. Test : `test_extension_record_runs_merged` (Tâche 2).
5. **Noms DOS 8.3** (`PROGRA~1`) à côté du nom long : le chemin doit utiliser le nom Win32, sinon les exclusions du profil ne s'appliquent pas. Test : `test_prefers_win32_name` (Tâche 2).

---

## Structure des fichiers

| Fichier | Rôle |
|---|---|
| `scripts/rescue/__init__.py` | vide, fait du dossier un paquet |
| `scripts/rescue/ddmap.py` | lire un mapfile, interroger ses statuts, fusionner des plages, écrire un domaine |
| `scripts/rescue/disk.py` | lire l'image (zéros au-delà de la fin), trouver les volumes (MBR, GPT, sans table), géométrie NTFS |
| `scripts/rescue/ntfs.py` | correctifs de secteur, enregistrements MFT, listes de plages, arbre des fichiers |
| `scripts/ctrlz-plan.py` | les quatre modes, filtres, tranches, résumé, codes de sortie |
| `scripts/rescue/profile-exclude.txt` | motifs exclus du profil, un par ligne |
| `scripts/rescue/media-extensions.txt` | extensions visées par `media`, une par ligne |
| `scripts/session.sh` | aiguillage `ctrlz plan` |
| `tests/test_ddmap.py`, `tests/test_disk.py`, `tests/test_ntfs.py` | tests unitaires sur octets fabriqués |
| `tests/make-ntfs-fixture.sh`, `tests/test_plan_ntfs.py`, `tests/run.sh` | image NTFS de test et test de bout en bout avec le vrai `ddrescue` |
| `.github/workflows/tests.yml` | les tests à chaque push |
| `config/{personal,business}/CLAUDE.{fr,en}.md`, `README.md`, `README.fr.md` | consignes et documentation |

Les tests s'importent avec `sys.path.insert(0, <dépôt>/scripts)` puis `from rescue import ddmap`.

---

### Task 1 : mapfile, domaines, volumes et géométrie NTFS

**Files :**
- Create : `scripts/rescue/__init__.py`, `scripts/rescue/ddmap.py`, `scripts/rescue/disk.py`
- Test : `tests/test_ddmap.py`, `tests/test_disk.py`

**Interfaces :**
- Produces (`ddmap.py`) :
  - `Block = tuple[int, int, str]` (position, taille, statut parmi `?*/-+`)
  - `read_mapfile(path: str) -> list[Block]` : ignore les commentaires `#` et la ligne d'état (première ligne non commentée, 2 ou 3 champs) ; nombres hexadécimaux ou décimaux ; blocs triés.
  - `disk_size(blocks: list[Block]) -> int` : fin du dernier bloc.
  - `has_status(blocks, start: int, size: int, statuses: str) -> bool` : vrai si une partie de `[start, start+size)` a un des statuts.
  - `is_finished(blocks, start, size) -> bool` : tout `+`.
  - `merge_ranges(ranges: list[tuple[int, int]]) -> list[tuple[int, int]]` : trie et fusionne les plages qui se chevauchent ou se touchent ; ignore les tailles nulles.
  - `write_domain(path: str, ranges, size: int) -> None` : mapfile complet couvrant `[0, size)`, plages en `+`, trous en `?`, ligne d'état `0x00000000     ?`.
- Produces (`disk.py`) :
  - `class Image` : `Image(path: str)`, `read(offset: int, size: int) -> bytes` (zéros au-delà de la fin du fichier), `close()`.
  - `Volume = NamedTuple('Volume', start: int, size: int, ntfs: bool)`
  - `find_volumes(img: Image, size: int) -> list[Volume]` : GPT si une partition MBR est de type `0xEE` (en-tête au LBA 1, entrées lues d'après l'en-tête, secteurs de 512 octets) ; sinon les 4 entrées MBR primaires (partitions étendues ignorées) ; sinon, si le secteur 0 est un secteur de démarrage NTFS, un seul volume `Volume(0, size, True)`. `ntfs` = octets 3..11 du premier secteur du volume valent `b"NTFS    "`.
  - `NtfsGeometry = NamedTuple(bytes_per_sector: int, cluster_size: int, mft_lcn: int, mftmirr_lcn: int, record_size: int, total_sectors: int)`
  - `ntfs_geometry(boot: bytes) -> NtfsGeometry | None` : `None` si la signature manque ou que les valeurs sont absurdes. Taille d'enregistrement : octet signé à 0x40, positif = clusters, négatif = `2**(-v)` octets.

- [ ] **Step 1 : écrire les tests qui échouent**

`tests/test_ddmap.py` :
- `test_read_mapfile` : un mapfile avec commentaires, ligne d'état `0x00000000 + 1`, blocs `0x0 0x1000 +`, `0x1000 0x1000 ?`, `0x2000 0x200 -` → trois blocs, `disk_size == 0x2200`.
- `test_has_status_and_finished` : sur ces blocs, `is_finished(b, 0, 0x1000)` vrai, `is_finished(b, 0, 0x1001)` faux, `has_status(b, 0x1800, 0x1000, "?")` vrai, `has_status(b, 0, 0x1000, "?-")` faux.
- `test_merge_ranges` : `[(10,5),(0,10),(30,0),(14,6)]` → `[(0,20)]`.
- `test_write_domain_roundtrip` : `write_domain(p, [(512,512),(4096,1024)], 8192)` puis `read_mapfile(p)` → `[(0,512,'?'),(512,512,'+'),(1024,3072,'?'),(4096,1024,'+'),(5120,3072,'?')]`.

`tests/test_disk.py` (images fabriquées en mémoire et écrites dans un dossier temporaire) :
- `test_read_past_end` : fichier de 1000 octets, `read(900, 300)` → 100 octets du fichier puis 200 zéros.
- `test_mbr_ntfs` : MBR avec une partition de type `0x07` au LBA 2048, secteur de démarrage NTFS à `2048*512` → `[Volume(1048576, …, True)]`.
- `test_gpt` : MBR protecteur `0xEE`, en-tête GPT au LBA 1 et deux entrées (la seconde avec un secteur NTFS) → deux volumes, seul le second `ntfs`.
- `test_superfloppy` : pas de MBR valide, secteur NTFS au secteur 0 → `[Volume(0, size, True)]`.
- `test_geometry` : secteur de démarrage avec 512 octets/secteur, 8 secteurs/cluster, MFT LCN 786432, MFTMirr LCN 2, 0x40 = `0xF6` (-10) → `cluster_size == 4096`, `record_size == 1024`, `mft_lcn == 786432`.

- [ ] **Step 2 : lancer et vérifier l'échec**

Run : `python3 -m unittest discover -s tests -p 'test_d*.py' -v`
Expected : erreurs d'import (`No module named 'rescue'`).

- [ ] **Step 3 : implémenter `ddmap.py` et `disk.py`** selon les interfaces ci-dessus.

- [ ] **Step 4 : relancer**

Run : `python3 -m unittest discover -s tests -p 'test_d*.py' -v`
Expected : tous `ok`.

- [ ] **Step 5 : commit**

```bash
git add scripts/rescue tests/test_ddmap.py tests/test_disk.py
git commit -m "ctrlz plan : mapfile, domaines ddrescue, volumes et géométrie NTFS"
```

---

### Task 2 : lecture de la MFT

**Files :**
- Create : `scripts/rescue/ntfs.py`
- Test : `tests/test_ntfs.py`

**Interfaces :**
- Consumes : `Image`, `NtfsGeometry` (Task 1).
- Produces :
  - `Run = tuple[int | None, int]` (LCN, ou `None` pour une plage creuse ; longueur en clusters)
  - `parse_runlist(data: bytes) -> list[Run]` : LCN relatifs et signés, cumulés ; s'arrête à l'octet 0.
  - `apply_fixups(rec: bytearray, sector_size: int) -> bool` : faux si une signature de fin de secteur ne correspond pas.
  - `Record` (dataclass) : `index: int`, `base: int` (0 si enregistrement de base), `in_use: bool`, `is_dir: bool`, `names: list[tuple[int, str, int]]` (référence du parent sur 48 bits, nom, espace de noms 0 POSIX, 1 Win32, 2 DOS, 3 Win32&DOS), `data_size: int`, `data_runs: list[Run]` (attribut `$DATA` sans nom, non résident ; vide si résident), `index_runs: list[Run]` (`$INDEX_ALLOCATION` nommé `$I30`).
  - `parse_record(buf: bytes, index: int, sector_size: int) -> Record | None` : `None` si la signature n'est pas `FILE`, si les correctifs échouent ou si le tampon est à zéro. Les morceaux de `$DATA` ou `$INDEX_ALLOCATION` à VCN de départ non nul s'ajoutent à la suite.
  - `FileEntry` (dataclass) : `index: int`, `path: str | None` (séparateur `/`, depuis la racine du volume, `None` si un dossier parent manque), `is_dir: bool`, `size: int`, `runs: list[Run]`, `index_runs: list[Run]`.
  - `build_tree(records: dict[int, Record]) -> dict[int, FileEntry]` : rattache les enregistrements d'extension (`base != 0`) à leur base (plages ajoutées), ne garde que `in_use`, nom = Win32 ou Win32&DOS en priorité, puis POSIX, jamais DOS seul s'il y a mieux ; racine = enregistrement 5.
  - `read_mft(img: Image, vol_start: int, geo: NtfsGeometry, mft_runs: list[Run], readable: Callable[[int, int], bool]) -> tuple[dict[int, Record], int]` : lit la MFT par gros blocs (pas un `read` par enregistrement) ; un enregistrement dont l'emplacement n'est pas `readable` ou qui ne se décode pas est compté illisible. Retourne les enregistrements et le nombre d'illisibles.
  - `runs_to_ranges(runs: list[Run], vol_start: int, cluster_size: int, limit: int | None = None) -> list[tuple[int, int]]` : octets absolus dans le disque ; plages creuses ignorées ; `limit` coupe à la taille réelle du fichier.

- [ ] **Step 1 : écrire les tests qui échouent** (`tests/test_ntfs.py`, enregistrements de 1024 octets fabriqués par un petit assistant du test : en-tête `FILE`, tableau de correctifs, attributs `$FILE_NAME` et `$DATA`)
- `test_parse_runlist` : `bytes([0x21,0x10,0x00,0x01, 0x11,0x08,0xF0, 0x01,0x04, 0x00])` (16 clusters à LCN 256, puis 8 clusters à LCN 256-16=240, puis 4 clusters creux) → `[(256,16),(240,8),(None,4)]`.
- `test_fixups_detect_torn_record` : un enregistrement correct passe ; le même avec les 2 derniers octets du premier secteur modifiés → `apply_fixups` faux, `parse_record` `None`.
- `test_resident_file_has_no_runs` : `$DATA` résident de 100 octets → `data_runs == []`, `data_size == 100`.
- `test_extension_record_runs_merged` : base 40 avec `$DATA` VCN 0-15, extension 41 (`base=40`) avec la suite VCN 16-31 → `build_tree` donne pour 40 les deux morceaux de plages.
- `test_prefers_win32_name` : enregistrement avec un nom DOS `PROGRA~1` et un nom Win32 `Program Files` → chemin `Program Files`.
- `test_paths_and_missing_parent` : racine 5, dossier 64 `Users` (parent 5), fichier 65 `a.txt` (parent 64), fichier 66 dont le parent 70 n'existe pas → chemins `Users/a.txt` et `None`.
- `test_deleted_excluded` : enregistrement non `in_use` absent de `build_tree`.
- `test_read_mft_speed` : 300 000 copies d'un enregistrement valide dans un fichier image temporaire, `readable` toujours vrai → `read_mft` en moins de 60 s et 300 000 enregistrements.

- [ ] **Step 2 : lancer et vérifier l'échec**

Run : `python3 -m unittest tests.test_ntfs -v`
Expected : `No module named 'rescue.ntfs'`.

- [ ] **Step 3 : implémenter `scripts/rescue/ntfs.py`** selon les interfaces.

- [ ] **Step 4 : relancer**

Run : `python3 -m unittest tests.test_ntfs -v`
Expected : tous `ok`, `test_read_mft_speed` sous 60 s.

- [ ] **Step 5 : commit**

```bash
git add scripts/rescue/ntfs.py tests/test_ntfs.py
git commit -m "ctrlz plan : lecture de la MFT NTFS"
```

---

### Task 3 : `ctrlz plan` et ses quatre modes

**Files :**
- Create : `scripts/ctrlz-plan.py`, `scripts/rescue/profile-exclude.txt`, `scripts/rescue/media-extensions.txt`
- Modify : `scripts/session.sh` (aiguillage, juste après le bloc `events`)
- Test : `tests/test_plan.py`

**Interfaces :**
- Consumes : Tasks 1 et 2.
- Produces :
  - Ligne de commande : `ctrlz plan <metadata|profile|media|used> <image> <mapfile> <dossier de sortie>`.
  - Codes de sortie : `0` plan écrit (ou rien de plus à lire pour `metadata`) ; `10` `metadata` a encore des zones à lire, domaine écrit ; `2` aucun volume NTFS lisible : pas de plan, clonage habituel ; `1` erreur d'usage.
  - Fichiers écrits : `metadata.domain` ; `profile-1.domain`, `profile-2.domain`, `profile-3.domain` (tranches < 1 Mo, 1 à 50 Mo, > 50 Mo ; une tranche vide n'est pas écrite) et `profile-files.tsv` (`chemin<TAB>taille<TAB>tranche`) ; pareil pour `media-*` ; `used.domain`.
  - Résumé sur la sortie standard, une ligne par élément, dans la langue de `CR_LANG` : volumes NTFS trouvés, fichiers visés, taille à lire par tranche, enregistrements illisibles, fichiers au chemin inconnu.
  - « Lisible » partout = `is_finished` dans le mapfile. « À demander » = `has_status(…, "?")` : une zone déjà tentée en échec n'est plus redemandée.

Comportement des modes :

- **`metadata`**, appelé en boucle jusqu'au code 0. À chaque appel, il ajoute au domaine tout ce qui est encore à demander, dans cet ordre de dépendance :
  1. le premier Mio du disque (MBR, GPT) ;
  2. le premier secteur de chaque volume trouvé ;
  3. pour chaque volume NTFS, les 16 premiers enregistrements de la MFT (à `mft_lcn`) et leur miroir (à `mftmirr_lcn`) ;
  4. l'enregistrement 0 lu : toute la MFT d'après ses plages ; puis les données des fichiers système nécessaires au montage, d'après leurs enregistrements : 2 `$LogFile`, 3 `$Volume`, 4 `$AttrDef`, 6 `$Bitmap`, 9 `$Secure`, 10 `$UpCase` (jamais 8 `$BadClus`, qui couvre tout le volume) ;
  5. la MFT lue : les `index_runs` de tous les dossiers.
  Code 10 si le domaine écrit n'est pas vide, sinon 0. Si une étape dépend d'une zone tentée et illisible (par exemple l'enregistrement 0), elle est sautée, comptée dans le résumé, et l'outil passe à la suite : il ne boucle jamais.
- **`profile`** : fichiers (pas dossiers) dont le chemin est `Users/<nom>/…`, `<nom>` différent de `Default`, `Default User`, `Public`, `All Users` (sans tenir compte de la casse), et dont le chemin relatif au profil ne correspond à aucun motif de `profile-exclude.txt`. Motifs : `fnmatch` sur le chemin en minuscules, relatif au dossier du profil, `/` comme séparateur.
- **`media`** : fichiers de tous les volumes NTFS dont l'extension (minuscules, sans le point) est dans `media-extensions.txt`, y compris les fichiers au chemin inconnu (le nom suffit).
- **`profile` et `media`** : domaine = plages des fichiers visés coupées à leur taille, sans les zones déjà `+`, réparties en tranches d'après la taille du fichier.
- **`used`** : pour chaque volume NTFS, clusters à 1 dans `$Bitmap` (bit de poids faible = premier cluster de chaque octet) convertis en plages absolues. Si le `$Bitmap` n'est pas lisible, tout le volume.

Contenu minimal des listes : celui de la spec (section « Les listes »). `profile-exclude.txt` : une ligne par motif, `#` pour les commentaires, par exemple `appdata/local/temp/*`, `*/cache/*`, `*/code cache/*`, `*/gpucache/*`, `*/service worker/cachestorage/*`, `*/cache2/*`, `appdata/local/microsoft/windows/inetcache/*`, `appdata/local/microsoft/windows/explorer/thumbcache_*`, `appdata/local/crashdumps/*`, `*/npm-cache/*`, `appdata/local/pip/cache/*`, `*/steam/htmlcache/*`. `media-extensions.txt` : photos (jpg jpeg png gif bmp tif tiff heic heif webp, RAW : cr2 cr3 nef arw orf rw2 raf dng), vidéos (mp4 mov avi mkv wmv m4v mts m2ts 3gp mpg mpeg), documents (pdf doc docx xls xlsx ppt pptx odt ods odp rtf txt csv, comptabilité : qbw qbb ebp).

- [ ] **Step 1 : écrire les tests qui échouent** (`tests/test_plan.py`, en appelant les fonctions du script importé avec `importlib` ; pas d'image NTFS ici)
- `test_profile_filter` : chemins `Users/Ana/Documents/a.docx` (gardé), `Users/Ana/AppData/Local/Temp/x.tmp` (exclu), `Users/Ana/AppData/Local/Google/Chrome/User Data/Default/Cache/Cache_Data/f_01` (exclu), `Users/Ana/AppData/Roaming/Mozilla/Firefox/Profiles/p/places.sqlite` (gardé), `Users/Public/Music/a.mp3` (exclu), `Windows/a.txt` (exclu).
- `test_media_filter` : `x/IMG_0001.JPG` gardé, `x/notes.TXT` gardé, `x/setup.exe` exclu, chemin inconnu nommé `DSC01.ARW` gardé.
- `test_bands` : tailles 999 999, 1 000 000, 50 000 000, 50 000 001 → tranches 1, 2, 2, 3.
- `test_bitmap_to_ranges` : bitmap `bytes([0b00000101, 0xFF])`, clusters de 4096, volume à 1 Mio → `[(1048576,4096),(1048576+8192,4096),(1048576+32768,32768)]`.

- [ ] **Step 2 : lancer et vérifier l'échec**

Run : `python3 -m unittest tests.test_plan -v`
Expected : `FileNotFoundError` ou attribut manquant sur `scripts/ctrlz-plan.py`.

- [ ] **Step 3 : implémenter `scripts/ctrlz-plan.py` et les deux listes**, puis l'aiguillage dans `scripts/session.sh` :

```bash
if [ "${1:-}" = "plan" ]; then
  shift
  CR_LANG="$(cr_lang)" exec python3 "$CR_REPO/scripts/ctrlz-plan.py" "$@"
fi
```

et la ligne d'usage dans l'en-tête de `session.sh` : `ctrlz plan <mode> <image> <mapfile> <dir>   rescue priorities (see ctrlz-plan.py)`.

- [ ] **Step 4 : relancer**

Run : `python3 -m unittest discover -s tests -v && bash -n scripts/session.sh`
Expected : tous `ok`, aucune sortie de `bash -n`.

- [ ] **Step 5 : commit**

```bash
git add scripts/ctrlz-plan.py scripts/rescue/*.txt scripts/session.sh tests/test_plan.py
git commit -m "ctrlz plan : modes metadata, profile, media et used"
```

---

### Task 4 : image NTFS de test, essai de bout en bout, tests en CI

**Files :**
- Create : `tests/make-ntfs-fixture.sh`, `tests/test_plan_ntfs.py`, `tests/run.sh`, `.github/workflows/tests.yml`
- Modify : `.gitignore` (ajouter `tests/fixtures/`)

**Interfaces :**
- Consumes : `ctrlz-plan.py` (Task 3) en ligne de commande, `ddrescue` réel.
- Produces :
  - `tests/make-ntfs-fixture.sh <dossier>` (root, dans `debian:trixie`) : écrit `<dossier>/disk.img` (disque de 256 Mo, table GPT, une partition NTFS faite avec `mkntfs -f`, montée avec `ntfs-3g`) et `<dossier>/manifest.tsv` (`chemin<TAB>sha256<TAB>catégorie`, catégories `profile`, `cache`, `media`, `other`). Contenu : profil `Users/Ana` avec documents, un faux profil Firefox (`places.sqlite`), des caches Chrome et `AppData/Local/Temp`, des photos et une vidéo hors profil (`Photos/`), un fichier résident (< 600 octets), un fichier rendu fragmenté (écrire 200 petits fichiers, supprimer un sur deux, écrire un fichier de 2 Mo), `Users/Public`, et 2 fichiers supprimés.
  - `tests/run.sh` : lance les tests unitaires, puis, si on est root avec `ddrescue`, `mkntfs` et `ntfs-3g`, fabrique l'image dans `tests/fixtures/` et lance `test_plan_ntfs.py` ; sinon l'indique et s'arrête là.

- [ ] **Step 1 : écrire `tests/test_plan_ntfs.py`** (sauté avec `unittest.skipUnless` si `tests/fixtures/disk.img` manque) :
- `test_metadata_then_profile` : image vierge de même taille + mapfile tout `?` ; boucle `ctrlz-plan.py metadata` puis `ddrescue -m metadata.domain disk.img copie.img copie.map` jusqu'au code 0 (au plus 8 tours) ; puis `profile` et un `ddrescue -m` par tranche ; montage de `copie.img` en lecture seule (`ntfs-3g -o ro` sur un périphérique boucle à l'offset de la partition) ; chaque fichier `profile` du manifeste a son sha256 ; chaque fichier `cache` n'a pas son sha256 (jamais lu).
- `test_media_only` : même début, puis `media` : fichiers `media` intacts, fichiers `profile` non médias non lus.
- `test_metadata_stops_on_bad_area` : mapfile où la zone des enregistrements 0 à 15 de la MFT est marquée `-` (copie non lue) → `metadata` finit par rendre 0 en au plus 8 tours, et le résumé signale l'illisible.
- `test_corrupt_mft_records` : dans une copie complète, 20 enregistrements du profil mis à zéro et marqués `-` dans le mapfile → `profile` rend 0, le résumé compte 20 illisibles, pas de trace d'exception.
- `test_used_covers_files` : le domaine `used` contient toutes les plages de tous les fichiers du manifeste.

- [ ] **Step 2 : écrire `tests/make-ntfs-fixture.sh` et `tests/run.sh`, puis lancer**

Run (dans WSL) : `docker run --rm --privileged -v "$PWD":/w -w /w debian:trixie bash -c 'apt-get update -qq && apt-get install -y -qq python3 gddrescue ntfs-3g gdisk >/dev/null && tests/run.sh'`
Expected : tous `ok`, aucun `skipped` pour `test_plan_ntfs`.

- [ ] **Step 3 : corriger `ctrlz-plan.py` ou `ntfs.py` si un test de bout en bout échoue**, en ajoutant d'abord le cas qui échoue aux tests unitaires de la tâche concernée.

- [ ] **Step 4 : ajouter `.github/workflows/tests.yml`** : sur `push` et `pull_request`, un job `ubuntu-latest` dans le conteneur `debian:trixie` avec `--privileged`, qui installe `python3 gddrescue ntfs-3g gdisk` et lance `tests/run.sh`.

- [ ] **Step 5 : commit**

```bash
git add tests .gitignore .github/workflows/tests.yml
git commit -m "ctrlz plan : image NTFS de test, essai de bout en bout et tests en CI"
```

---

### Task 5 : consignes de Claude et documentation

**Files :**
- Modify : `config/personal/CLAUDE.fr.md`, `config/personal/CLAUDE.en.md`, `config/business/CLAUDE.fr.md`, `config/business/CLAUDE.en.md` (étape de clonage, et règle de réorientation près du début du déroulé)
- Modify : `README.fr.md`, `README.md` (section « Utilisation » et « Statut »)

**Interfaces :**
- Consumes : la ligne de commande et les codes de sortie de la Task 3, les noms de fichiers produits.

- [ ] **Step 1 : réécrire l'étape de clonage** des quatre procédures (« 4. Copier le disque » en particulier, « 3. Cloner » en entreprise), pour que Claude :
  - classe le disque d'après SMART, puis annonce clonage complet (sain) ou sauvetage par priorités (dégradé, mourant) avec sa raison ;
  - demande en clair ce dont le client a besoin et en déduit `profile`, `media` ou les deux à la suite, sans jamais demander au technicien de choisir un mode ;
  - enchaîne lui-même, sur `image/image.img` et `image/image.map`, avec les domaines dans `image/plan/` : boucle `ctrlz plan metadata` + `sudo ddrescue -d -n -m image/plan/metadata.domain …` jusqu'au code 0 ; puis la cible, une passe `ddrescue -m` par tranche dans l'ordre 1, 2, 3 ; puis `used` ; puis la passe complète habituelle (`-n`, puis `-r3`) ;
  - après chaque étape donne le pourcentage lu (`ddrescuelog -t`) et demande s'il faut continuer quand le disque se dégrade ;
  - si `ctrlz plan` rend 2 (pas de NTFS) ou que le volume est BitLocker : clonage habituel, en le disant ;
  - **réoriente** : si le besoin décrit ne correspond pas au mode choisi au démarrage (récupération alors que seul Windows est en cause, diagnostic alors que ce sont les fichiers), ou si le disque est bien plus sain ou plus abîmé que décrit, il le dit avec sa raison et propose le mode ou la méthode adaptée ; il bascule sur accord et le note dans `notes.md`.
  Mettre le même contenu dans les quatre fichiers, adapté au ton de chaque édition (particulier : phrases simples ; entreprise : technicien).

- [ ] **Step 2 : vérifier la cohérence des quatre fichiers**

Run : `grep -c "ctrlz plan" config/personal/CLAUDE.*.md config/business/CLAUDE.*.md`
Expected : le même nombre, non nul, pour les quatre.

- [ ] **Step 3 : documenter** dans les deux README : une phrase dans « Utilisation » (sauvetage par priorités décidé par Claude), une ligne de statut (testé sur image fabriquée, jamais sur un vrai disque mourant).

- [ ] **Step 4 : commit**

```bash
git add config README.md README.fr.md
git commit -m "Procédures : sauvetage par priorités mené par Claude, réorientation"
```
