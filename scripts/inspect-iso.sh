#!/usr/bin/env bash
# Read only this checkout's retained image; extract into a new reports tree.
set -Eeuo pipefail
[[ $# == 1 ]] || exit 1
project=$(pwd -P)
image=$(realpath -e "$1")
[[ -f $image && ! -L $1 && $image == "$project"/out/*.iso ]] || exit 1
work="$project/reports/iso-notices"
[[ ! -e $work && ! -L $work && ! -L "$project/reports" ]] || exit 1
mkdir -p "$work"
xorriso -osirrox on -indev "$image" -extract /arch/x86_64/airootfs.sfs "$work/airootfs.sfs"
unsquashfs -no-progress -d "$work/root" "$work/airootfs.sfs" \
    'var/lib/pacman/local/*/desc' 'usr/share/licenses/*' \
    'usr/lib/aquarium/*.txt' 'usr/lib/fishbowl/*.txt'
python3 scripts/collect-notices.py "$work/root" "$work/inventory.json"
# Keep the notices, metadata and provenance without uploading another multi-GiB filesystem.
rm -- "$work/airootfs.sfs"
tar -C "$work" -czf "$work/iso-notices.tar.gz" root inventory.json
