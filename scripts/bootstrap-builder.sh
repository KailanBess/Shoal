#!/usr/bin/env bash
# Executed in the pinned disposable Arch container, never on the host.
set -Eeuo pipefail
[[ ${SHOAL_EPHEMERAL_BUILDER:-} == yes && -f /.dockerenv && $EUID == 0 && $(pwd -P) == /work ]] || exit 1
export USER=root HOME=/root
mkdir -p reports
exec > >(tee reports/bootstrap.log) 2>&1
fingerprint=882DCFE48E2051D48E2562ABF3B607488DB35A47
pacman-key --init
pacman-key --populate archlinux
timeout 120 pacman-key --keyserver hkps://keyserver.ubuntu.com --recv-keys "$fingerprint"
observed=$(gpg --homedir /etc/pacman.d/gnupg --batch --with-colons --fingerprint "$fingerprint" | awk -F: '$1 == "fpr" {print $10; exit}')
[[ "$observed" == "$fingerprint" ]] || { echo 'CachyOS key fingerprint mismatch.' >&2; exit 1; }
pacman-key --lsign-key "$fingerprint"
printf '\n[cachyos]\nServer = https://mirror.cachyos.org/repo/$arch/$repo\n' >> /etc/pacman.conf
# Complete upgrade, retaining signature checks. No partial -Sy package upgrade.
pacman -Syu --noconfirm --needed archiso cachyos-keyring mkinitcpio-archiso squashfs-tools grub \
  nodejs git dotnet-sdk-10.0 fontconfig libx11 libice libsm libxcb zlib icu python tk pacman-contrib sudo \
  mpv ffmpeg imagemagick poppler qpdf clamav
git config --global --add safe.directory /work
git config --global --add safe.directory /work/.cache/cachyos-live-iso
git config --global --add safe.directory /work/.cache/fishbowl
exec bash scripts/build-preview.sh
