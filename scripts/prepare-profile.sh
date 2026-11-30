#!/usr/bin/env bash
# Complete only a new, already validated staged profile. No host configuration.
set -Eeuo pipefail
[[ $# == 1 ]] || exit 1
project=$(pwd -P)
profile=$(realpath -e "$1")
[[ $profile == "$project"/build/* && -f $profile/profiledef.sh ]] || { echo 'Expected this checkout’s staged build profile.'; exit 1; }
display="$profile/airootfs/etc/systemd/system/display-manager.service"
[[ ! -e $display && ! -L $display ]] || { echo 'Staged display-manager target already exists; preserving it and refusing preparation.'; exit 1; }
grep -Fxq 'plasma-login-manager' "$profile/packages.x86_64"
declare -A file_permissions
source "$profile/profiledef.sh"
[[ $iso_name == shoal && $arch == x86_64 && $install_dir == arch && $pacman_conf == pacman.conf ]] || { echo 'Unexpected ISO layout.'; exit 1; }
ln -s /usr/lib/systemd/system/plasmalogin.service "$display"
[[ $(readlink "$display") == /usr/lib/systemd/system/plasmalogin.service ]]
mkdir -p "$profile/airootfs/etc/pacman.d"
printf 'Server = https://mirror.cachyos.org/repo/$arch/$repo\n' > "$profile/airootfs/etc/pacman.d/cachyos-mirrorlist"
ln -sf /dev/null "$profile/airootfs/etc/systemd/system/cachyos-rate-mirrors.timer"
printf 'desktop-package=plasma-login-manager\ndisplay-manager=/usr/lib/systemd/system/plasmalogin.service\npackage-list=iso/arch/pkglist.x86_64.txt\n' > "$profile/shoal-layout.txt"
echo 'Prepared the staged display-manager, mirror and declared archiso report layout.'
