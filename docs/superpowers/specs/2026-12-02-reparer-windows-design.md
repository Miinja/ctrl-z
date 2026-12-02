# Réparer Windows — design

Date : 2026-12-02. Statut : à valider.

## Intention

Aujourd'hui, l'option Windows de la clé diagnostique puis laisse la personne taper les
commandes. Le but : Claude répare lui-même, sans la bloquer à chaque étape.

Non-buts de cette version : le poste de l'atelier (`/ctrlz`), les mots de passe Windows, la
réinstallation de Windows, la réparation d'un disque mourant.

À éviter : abîmer un disque autre que celui désigné, perdre des fichiers sans l'avoir dit,
annoncer « réparé » sans preuve.

## Approches envisagées

1. **Copie de travail** (image qcow2 posée sur le disque, appliquée après accord) : le
   disque reste intact jusqu'au bout, mais plus lourd et plus lent.
2. **Écriture directe** : plus simple et plus rapide ; un mauvais essai touche tout de
   suite le disque.
3. **Actions scriptées seulement** : sûr, mais ne traite que les pannes prévues.

**Choix (validé) : 2, écriture directe.** Les sauvegardes ci-dessous sont mon ajout : elles
limitent le risque sans poser de question.

## Déroulé

1. Menu de départ : troisième choix « Réparer un Windows ». Les deux autres ne changent pas.
   Le disque reste verrouillé pendant le choix, la clé BitLocker et l'inventaire.
2. **Contrôles** par le lanceur. SMART en échec : réparation refusée, sauvegarde des
   fichiers proposée. Windows en veille prolongée ou démarrage rapide : la personne accepte
   de perdre la session endormie, ou la réparation reste refusée.
3. **Un seul accord**, dans le lanceur, avec le modèle, la taille et le numéro de série :
   « Claude va modifier ce disque ». Il dit aussi de sauvegarder les fichiers d'abord s'ils
   n'ont pas de copie.
4. **Sauvegarde automatique** dans le dossier de l'intervention : table de partitions,
   partition EFI entière, BCD, ruches du registre. Si elle échoue, le disque reste verrouillé.
5. Le lanceur lève le verrou de ce disque seulement et monte ses partitions Windows en
   écriture. Claude ne lève jamais un verrou lui-même.
6. Claude répare, de la moins risquée à la plus lourde. Avant de modifier ou d'enlever un
   fichier, il en garde une copie dans le dossier. Il note chaque changement et comment
   l'annuler dans `windows/reparations.md`.
7. À la fin : démontage propre, verrou remis. « Réparé » ne s'écrit qu'après un vrai
   démarrage de Windows ; avant, c'est « à vérifier ».

## Permissions

- Pendant une réparation, les commandes courantes de réparation passent sans accord.
- Accord demandé : modifier la table de partitions, supprimer des fichiers personnels,
  lancer un outil Microsoft qui écrit sur le disque.
- Toujours interdit : formater, effacer, `dd` vers un disque, `blockdev --setrw`, `chntpw`,
  ouvrir BitLocker. Ces interdits sont aussi des réglages gérés (`managed-settings.json`) :
  le lanceur installe la variante « réparation » pour ce but, et l'habituelle pour les autres.

## Réparations

- **Sous Linux** : démarrage (`bootmgfw.efi` recopié, BCD, entrées UEFI par `efibootmgr`),
  pilote ou service fautif désactivé dans le registre, fichier fautif mis de côté, mise à
  jour bloquée, `chkdsk` programmé au prochain démarrage.
- **Outils Microsoft** (`chkdsk`, `sfc`, `DISM`, `bcdboot`) : depuis le WinRE du client,
  dans une machine virtuelle qui ouvre le disque, partitions démontées. **Pas prouvé** :
  un essai sur un disque de test décide si on le garde. Sinon, ces commandes restent
  proposées à la personne.
- **BitLocker** : écriture dans un volume ouvert par `cryptsetup`, seulement si elle est
  confirmée sur un volume de test. Sinon, réparation refusée sur ces volumes.

## Vérification

Faux disque Windows dans les tests : refus SMART et veille prolongée, sauvegarde complète
avant tout déverrouillage, seul le disque désigné déverrouillé, les autres buts toujours en
lecture seule. Puis un vrai disque de test avant tout disque de client.

## Laissé à la réalisation

Noms des scripts, forme de la variante de réglages, texte des écrans. L'image doit être
refaite pour `ovmf` et `wimtools`, si l'essai du WinRE réussit.
