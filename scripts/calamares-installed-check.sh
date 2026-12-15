#!/usr/bin/env bash
# Acceptance fixture for the newly Calamares-installed, disposable VM only.
# Never packaged into the OS. Does not install/extract/replace application code.
set -Eeuo pipefail
umask 077
exec > >(tee /dev/ttyS0) 2>&1
trap 'echo "SHOAL_CALAMARES_CHECK_FAILED line=$LINENO"' ERR
[[ $# == 1 && ( $1 == first || $1 == reboot || $1 == online-reboot || $1 == native-restored ) ]]
[[ $EUID == 0 && $(cat /sys/block/vda/serial) == SHOAL_CALAMARES_LAB ]]
[[ $(blockdev --getsize64 /dev/vda) == 42949672960 ]]
[[ ! -e /run/archiso/bootmnt && -b /dev/vda2 ]]
[[ -s /var/lib/shoal-system/installation.json && ! -L /var/lib/shoal-system/installation.json ]]
# Retain the actual kernel-observed layout when a strict assertion below fails.
echo SHOAL_CALAMARES_TARGET_MOUNTS
for target in / /home /boot; do
    findmnt --json --target "$target" --output TARGET,SOURCE,FSTYPE,FSROOT
done
[[ $(findmnt -n -o FSTYPE /) == btrfs ]]
[[ $(findmnt -n -o FSROOT /home) == /@home ]]
[[ $(findmnt -n -o FSTYPE /boot) == vfat ]]
[[ $(passwd -S root | cut -d ' ' -f2) == L ]]
[[ $(cat /etc/hostname) == shoal ]]
! getent passwd liveuser
id -nG shoal | grep -w wheel
[[ ! -e /etc/sudoers.d/g_wheel && ! -e /var/lib/pacman/db.lck ]]
if [[ -x /usr/lib/shoal-installer/refresh-kernels ]]; then
    /usr/lib/shoal-installer/refresh-kernels --check
fi
if runuser -u shoal -- sudo -k -n true; then
    echo 'Unexpected passwordless administration'; exit 1
fi
packages=(aquarium-shoal fishbowl-shoal fishnet-shoal fishtank-shoal
          fileorganizer-shoal deviceinventory-shoal workspacelauncher-shoal
          aquarium-utilities-runtime-shoal shoal-system shoal-installer)
pacman --config /etc/aquarium/pacman-query.conf --color never --query "${packages[@]}"
pacman --config /etc/aquarium/pacman-query.conf --color never --query --check "${packages[@]}"
pacman --version
command -v konsole
python /var/lib/shoal-calamares-check/check-installed-signatures.py
shoal-system status
df -h /boot
find /boot -maxdepth 4 -type f -printf '%P %s bytes\n' | sort
for entry in /boot/loader/entries/*.conf; do
    [[ -f $entry ]]
    cat "$entry"
done
[[ $(stat -c '%U' /home/shoal) == shoal ]]
export SHOAL_ACCEPTANCE_PHASE=$1
python - <<'PY'
import json,pathlib,stat,os,pwd
phase=os.environ['SHOAL_ACCEPTANCE_PHASE']
receipt=pathlib.Path('/var/lib/shoal-calamares-check/owned-windows-'+phase+'.json')
metadata=receipt.lstat()
assert stat.S_ISREG(metadata.st_mode) and metadata.st_uid==0 and metadata.st_size<=65536
document=json.loads(receipt.read_text())
assert document['bootId']==pathlib.Path('/proc/sys/kernel/random/boot_id').read_text().strip()
expected=['deviceinventory','aquarium','fileorganizer','workspacelauncher','fishnet','fishtank','fishbowl'] if phase in ('first','online-reboot','native-restored') else ['deviceinventory']
assert [record['app'] for record in document['applications']]==expected
account=pwd.getpwnam('shoal')
assert 1000 <= account.pw_uid < 65534 and account.pw_dir=='/home/shoal'
assert all(record['uid']==account.pw_uid and record['state']=='window-observed' and record['profileWritable'] is True for record in document['applications'])
print('SHOAL_CALAMARES_REQUIRED_APP_WINDOWS_PASSED')
PY
runuser -u shoal --preserve-environment -- python - <<'PY'
import hashlib,json,os,pathlib
root=pathlib.Path('/home/shoal/.local/share')
inventory=root/'AquariumDeviceInventory/inventory-v1.json'
assert inventory.is_file() and not inventory.is_symlink()
assert inventory.stat().st_uid==os.getuid()
document=json.loads(inventory.read_text())
assert document['Version']==1
assert any(item.get('Name')=='calamares saved device' for item in document['Records'])
receipt=root/'shoal-calamares-persistence.json'
observed=hashlib.sha256(inventory.read_bytes()).hexdigest()
if os.environ['SHOAL_ACCEPTANCE_PHASE']=='first':
    with receipt.open('x') as output:
        json.dump({'inventorySha256':observed},output)
    receipt.chmod(0o600)
else:
    assert json.loads(receipt.read_text())['inventorySha256']==observed
print('SHOAL_CALAMARES_USER_INVENTORY_PERSISTED')
PY
if [[ $1 == online-reboot ]]; then
    python - <<'PY'
import json,os,pathlib,stat
path=pathlib.Path('/var/lib/shoal-calamares-check/online-upgrade.json')
metadata=path.lstat()
assert stat.S_ISREG(metadata.st_mode) and metadata.st_uid==0 and metadata.st_size<1024*1024
record=json.loads(path.read_text())
assert os.uname().release==record['expectedKernel']
print('SHOAL_CALAMARES_ONLINE_REBOOT_PASSED='+json.dumps({'kernel':os.uname().release,'kernelTransitionObserved':record['kernelTransitionAvailable'],'changedPackageCount':len(record['changedPackages'])}))
PY
fi
if [[ $1 == first ]]; then
    # Exercise the actual packaged helper on the layout produced by Calamares.
    if [[ -f /var/lib/shoal-calamares-check/native-recovery-enabled ]]; then
        python /var/lib/shoal-calamares-check/native-recovery.py prepare
    fi
    shoal-system checkpoint | tee /var/lib/shoal-calamares-check/native-checkpoint.json
    python /var/lib/shoal-calamares-check/checkpoint.py
    if [[ -f /var/lib/shoal-calamares-check/native-recovery-enabled ]]; then
        python /var/lib/shoal-calamares-check/native-recovery.py record
    fi
    [[ ! -e /var/lib/pacman/db.lck ]]
fi
if [[ $1 == native-restored ]]; then
    python /var/lib/shoal-calamares-check/native-recovery.py verify
fi
systemctl --failed --no-pager
echo "SHOAL_CALAMARES_INSTALLED_CHECK_PASSED=$1"
