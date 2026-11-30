#!/usr/bin/env bash
# Present only in the disposable installed guest, never in the public live ISO.
set -Eeuo pipefail
exec > >(tee /dev/ttyS0) 2>&1
trap 'echo "SHOAL_LAB_BOOT_FAILED line=$LINENO"' ERR
[[ $EUID == 0 && $(cat /sys/block/vda/serial) == SHOAL_LAB_ONLY ]] || exit 1
[[ ! -e /run/archiso/bootmnt && -b /dev/vda2 ]] || exit 1
phase=$(cat /home/shoal-lab-phase)
echo "SHOAL_LAB_BOOT_PHASE=$phase"
[[ $(cat /home/shoal/.local/share/shoal-lab/save.txt) == persistent-user-data ]]
[[ $(cat /etc/shoal-lab-marker) == installed ]]
[[ $(findmnt -n -o FSTYPE /) == btrfs ]]
[[ $(findmnt -n -o FSROOT /home) == /@home ]]
[[ ! -e /etc/sudoers.d/g_wheel ]]
[[ $(passwd -S root | cut -d ' ' -f2) == L ]]
! getent passwd liveuser
pacman --config /etc/aquarium/pacman-query.conf --color never --query aquarium-shoal fishbowl-shoal
pacman --config /etc/aquarium/pacman-query.conf --color never --check aquarium-shoal fishbowl-shoal
mkdir -p /run/shoal-top
mount -o subvolid=5 /dev/vda2 /run/shoal-top
case "$phase" in
  first)
    [[ $(findmnt -n -o FSROOT /) == /@ ]]
    btrfs subvolume snapshot / /run/shoal-top/@recovery
    printf 'simulated-config-corruption\n' > /etc/shoal-lab-marker
    printf 'recovery\n' > /home/shoal-lab-phase
    printf 'default shoal-recovery.conf\ntimeout 3\n' > /boot/loader/loader.conf
    echo SHOAL_LAB_FIRST_BOOT_PASSED
    ;;
  recovery)
    [[ $(findmnt -n -o FSROOT /) == /@recovery ]]
    [[ $(cat /run/shoal-top/@/etc/shoal-lab-marker) == simulated-config-corruption ]]
    mv /run/shoal-top/@ /run/shoal-top/@failed
    btrfs subvolume snapshot / /run/shoal-top/@
    printf 'restored\n' > /home/shoal-lab-phase
    printf 'default shoal.conf\ntimeout 3\n' > /boot/loader/loader.conf
    echo SHOAL_LAB_RECOVERY_BOOT_PASSED
    ;;
  restored)
    [[ $(findmnt -n -o FSROOT /) == /@ ]]
    btrfs subvolume list /run/shoal-top
    systemctl --failed --no-pager
    echo SHOAL_LAB_RESTORED_BOOT_PASSED
    ;;
  *) exit 1 ;;
esac
umount /run/shoal-top
sync
# Keep the real display/apps available for manually reviewed QMP captures.
sleep 180
echo "SHOAL_LAB_PHASE_COMPLETE=$phase"
systemctl poweroff
