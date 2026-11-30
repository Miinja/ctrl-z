#!/bin/bash
# Builds the NTFS test disk for test_plan_ntfs.py (root; run in debian:trixie):
#   tests/make-ntfs-fixture.sh <folder>
# Writes <folder>/disk.img (256 MB, GPT, one NTFS partition made by mkntfs, filled through
# ntfs-3g) and <folder>/manifest.tsv: path<TAB>sha256<TAB>category, paths relative to the
# volume root, categories profile, cache, media (media extension outside a profile), other.
# Works only on files under <folder> and one loop device, detached on exit.
set -euo pipefail

out=${1:?usage: make-ntfs-fixture.sh <folder>}
mkdir -p "$out"
img=$out/disk.img.tmp
list=$out/list.tmp
mnt=$(mktemp -d)
loop=

cleanup() {
    mountpoint -q "$mnt" && umount "$mnt"
    [ -n "$loop" ] && losetup -d "$loop"
    rmdir "$mnt"
    rm -f "$img" "$list" "$out/manifest.tsv.tmp"
}
trap cleanup EXIT

rm -f "$img" "$list" "$out/disk.img" "$out/manifest.tsv"
truncate -s 256M "$img"
sgdisk -o -n 1:2048:0 -t 1:0700 -c 1:Data "$img" >/dev/null
first=$(sgdisk -i 1 "$img" | awk '/^First sector/ {print $3}')
last=$(sgdisk -i 1 "$img" | awk '/^Last sector/ {print $3}')
loop=$(losetup --find --show --offset $((first * 512)) --sizelimit $(((last - first + 1) * 512)) "$img")
mkntfs -f -q -L CTRLZTEST -p "$first" -H 255 -S 63 "$loop"
ntfs-3g "$loop" "$mnt"

# put <category|-> <path> <bytes>: random content; "-" leaves the file out of the manifest
put() {
    mkdir -p "$(dirname "$mnt/$2")"
    head -c "$3" /dev/urandom > "$mnt/$2"
    [ "$1" = - ] || printf '%s\t%s\n' "$1" "$2" >> "$list"
}

ana=Users/Ana
chrome="$ana/AppData/Local/Google/Chrome/User Data/Default/Cache/Cache_Data"

# Fragmented file: ntfs-3g's allocator moves forward and does not refill holes left by
# deleted files, so two files grown in turn interleave their clusters (2 MB each).
frag="$ana/Documents/fragmente.dat"
other_frag=Windows/System32/fragmente.dll
put profile "$frag" 0
put other "$other_frag" 0
for i in $(seq 64); do
    head -c 32768 /dev/urandom >> "$mnt/$frag"
    head -c 32768 /dev/urandom >> "$mnt/$other_frag"
done

put profile "$ana/Documents/rapport.docx" 307200
put profile "$ana/Documents/compta.qbw" 150000
put profile "$ana/Documents/court.txt" 200            # resident: stays in its MFT record
put profile "$ana/Desktop/todo.md" 20000
put profile "$ana/AppData/Roaming/Mozilla/Firefox/Profiles/abcd.default-release/places.sqlite" 5242880
put profile "$ana/Videos/vacances.mp4" 62914560        # band 3 (> 50 MB)
for i in $(seq -w 1 24); do put profile "$ana/Documents/Notes/note-$i.md" 8192; done

put cache "$chrome/f_000001" 16384
put cache "$chrome/f_000002" 65536
put cache "$chrome/data_1" 270336
put cache "$ana/AppData/Local/Temp/setup123.tmp" 102400

put media Photos/2024/IMG_0001.JPG 2097152
put media Photos/2024/IMG_0002.jpg 512000
put media Photos/video.mp4 12582912
put media Users/Public/Documents/partage.txt 40000
put other Users/Public/Desktop/raccourci.lnk 3000
put other Windows/System32/fake.dll 300000

# 2 deleted files: their records are freed, their clusters released
put - "$ana/Documents/supprime1.docx" 100000
put - Photos/supprime2.jpg 200000
sync
rm "$mnt/$ana/Documents/supprime1.docx" "$mnt/Photos/supprime2.jpg"

while IFS=$'\t' read -r cat path; do
    printf '%s\t%s\t%s\n' "$path" "$(sha256sum < "$mnt/$path" | cut -d' ' -f1)" "$cat"
done < "$list" > "$out/manifest.tsv.tmp"

umount "$mnt"
losetup -d "$loop"
loop=
mv "$out/manifest.tsv.tmp" "$out/manifest.tsv"
mv "$img" "$out/disk.img"
echo "NTFS fixture: $out/disk.img ($(wc -l < "$out/manifest.tsv") files)"
