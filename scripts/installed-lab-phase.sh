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
[[ ! -e /var/lib/pacman/db.lck ]]
[[ ! -e /etc/sudoers.d/g_wheel ]]
[[ $(passwd -S root | cut -d ' ' -f2) == L ]]
id -nG shoal | grep -w wheel
if runuser -u shoal -- sudo -n true; then echo 'Unexpected passwordless administration'; exit 1; fi
printf 'shoal-lab-only\n' | runuser -u shoal -- sudo -S -k true
! getent passwd liveuser
pacman --config /etc/aquarium/pacman-query.conf --color never --query aquarium-shoal fishbowl-shoal
pacman --config /etc/aquarium/pacman-query.conf --color never --query --check aquarium-shoal fishbowl-shoal
[[ $(cat /usr/share/shoal-lab/package-version) == 1 ]]
pacman --config /etc/aquarium/pacman-query.conf --color never --query shoal-lab-fixture | grep -Fx 'shoal-lab-fixture 1.0-1'
if [[ $phase == recovery || $phase == restored ]]; then
  # A restored database must support another actual transaction, not only queries.
  pacman --upgrade --noconfirm /home/shoal-lab-repository/fixture-1.pkg.tar
  echo SHOAL_LAB_RECOVERED_PACKAGE_TRANSACTION_PASSED
fi
for app in fileorganizer deviceinventory workspacelauncher fishnet fishtank; do
  if pacman --config /etc/aquarium/pacman-query.conf --query "$app-shoal" >/dev/null 2>&1; then
    pacman --config /etc/aquarium/pacman-query.conf --color never --query --check "$app-shoal"
    echo "SHOAL_LAB_APP_PRESENT=$app"
  fi
done
if [[ -e /home/shoal/.local/share/AquariumDeviceInventory/inventory-v1.json ]]; then
  python -c 'import json;d=json.load(open("/home/shoal/.local/share/AquariumDeviceInventory/inventory-v1.json"));assert d["Version"]==1;assert len(d["Records"])==1;assert d["Records"][0]["Name"]=="Generated installation fixture"'
  echo SHOAL_LAB_INVENTORY_RECORD_PERSISTED
fi
mkdir -p /run/shoal-top
mount -o subvolid=5 /dev/vda2 /run/shoal-top
case "$phase" in
  first)
    [[ $(findmnt -n -o FSROOT /) == /@ ]]
    shoal-system status
    shoal-system checkpoint | tee /home/shoal-lab-checkpoint.json
    checkpoint_id=$(python -c 'import json;print(json.load(open("/home/shoal-lab-checkpoint.json"))["checkpoint"]["id"])')
    [[ $checkpoint_id =~ ^[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}$ ]]
    checkpoint_path=/run/shoal-top/@shoal-recovery/$checkpoint_id
    python -c 'import hashlib,json,pathlib,sys;p=pathlib.Path(sys.argv[1]);r=json.loads((p/"checkpoint.json").read_text());assert r["state"]=="complete";assert hashlib.file_digest((p/"boot.tar").open("rb"),"sha256").hexdigest()==r["bootSha256"]' "$checkpoint_path"
    # Boot a writable fork of the actual helper-produced read-only checkpoint.
    btrfs subvolume snapshot "$checkpoint_path/root" /run/shoal-top/@recovery
    pacman --upgrade --noconfirm /home/shoal-lab-repository/fixture-2.pkg.tar
    [[ $(cat /usr/share/shoal-lab/package-version) == 2 ]]
    pacman --config /etc/aquarium/pacman-query.conf --color never --query shoal-lab-fixture | grep -Fx 'shoal-lab-fixture 2.0-1'
    printf 'simulated-config-corruption\n' > /etc/shoal-lab-marker
    printf 'recovery\n' > /home/shoal-lab-phase
    printf 'default shoal-recovery.conf\ntimeout 3\n' > /boot/loader/loader.conf
    echo SHOAL_LAB_FIRST_BOOT_PASSED
    ;;
  recovery)
    [[ $(findmnt -n -o FSROOT /) == /@recovery ]]
    [[ $(cat /run/shoal-top/@/etc/shoal-lab-marker) == simulated-config-corruption ]]
    [[ $(cat /run/shoal-top/@/usr/share/shoal-lab/package-version) == 2 ]]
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
if [[ $phase == restored ]]; then sleep 420; else sleep 180; fi
echo "SHOAL_LAB_PHASE_COMPLETE=$phase"
systemctl poweroff
