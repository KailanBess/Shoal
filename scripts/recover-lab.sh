#!/usr/bin/env bash
# Recovery acceptance ONLY on the private disk created by install-lab.sh.
set -Eeuo pipefail
exec > >(tee /dev/ttyS0) 2>&1
trap 'echo "SHOAL_LAB_INSTALL_FAILED paired-recovery line=$LINENO"' ERR
[[ $EUID == 0 && $# == 0 && -d /run/archiso && -d /sys/firmware/efi ]]
[[ $(cat /sys/class/dmi/id/product_name) == *Q35* ]]
[[ $(cat /sys/block/vda/serial) == SHOAL_LAB_ONLY && $(blockdev --getsize64 /dev/vda) == 34359738368 ]]
[[ $(lsblk -nr -o TYPE /dev/vda | wc -l) == 3 ]]
[[ -z $(lsblk -nr -o MOUNTPOINTS /dev/vda | tr -d '[:space:]') ]]
[[ $(findmnt -n -o FSTYPE /mnt/shoal-fixture) == 9p ]]
[[ $(findmnt -n -o OPTIONS /mnt/shoal-fixture) == *ro* ]]
mkdir /mnt/shoal-pair-inspect
mount -o ro,rescue=nologreplay,subvol=@home /dev/vda2 /mnt/shoal-pair-inspect
checkpoint_id=$(python -c 'import json;print(json.load(open("/mnt/shoal-pair-inspect/shoal-lab-paired-checkpoint.json"))["checkpoint"]["id"])')
[[ $(cat /mnt/shoal-pair-inspect/shoal-lab-phase) == paired-restored ]]
umount /mnt/shoal-pair-inspect
rmdir /mnt/shoal-pair-inspect
[[ $checkpoint_id =~ ^[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}$ ]]
if [[ -e /usr/bin/shoal-recovery ]]; then cmp /mnt/shoal-fixture/shoal-recovery.py /usr/bin/shoal-recovery; fi
root_uuid=$(blkid -s UUID -o value /dev/vda2)
efi_uuid=$(blkid -s UUID -o value /dev/vda1)
# Wrong confirmation must refuse without mutating either root or EFI.
if python /mnt/shoal-fixture/shoal-recovery.py restore --root-device /dev/vda2 --efi-device /dev/vda1 --checkpoint "$checkpoint_id" --confirm intentionally-wrong; then exit 1; fi
python /mnt/shoal-fixture/shoal-recovery.py review --root-device /dev/vda2 --efi-device /dev/vda1 --checkpoint "$checkpoint_id"
python /mnt/shoal-fixture/shoal-recovery.py restore --root-device /dev/vda2 --efi-device /dev/vda1 --checkpoint "$checkpoint_id" --confirm "$checkpoint_id:$root_uuid:$efi_uuid"
sync
echo SHOAL_LAB_PAIRED_RECOVERY_READY
systemctl poweroff
