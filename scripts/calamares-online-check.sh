#!/usr/bin/env bash
# Acceptance-only online transaction on the newly created disposable guest.
set -Eeuo pipefail
exec > >(tee /dev/ttyS0) 2>&1
trap 'echo "SHOAL_CALAMARES_CHECK_FAILED online-upgrade line=$LINENO"' ERR
[[ $EUID == 0 && $(cat /sys/block/vda/serial) == SHOAL_CALAMARES_LAB ]]
[[ $(blockdev --getsize64 /dev/vda) == 42949672960 ]]
[[ ! -e /run/archiso/bootmnt && $(findmnt -n -o FSTYPE /) == btrfs ]]
[[ -f /var/lib/shoal-system/installation.json && ! -e /var/lib/pacman/db.lck ]]
policy=$(pacman-conf SigLevel)
[[ $policy == *PackageRequired* && $policy != *TrustAll* ]]
directory=/var/lib/shoal-calamares-check
[[ -d $directory && ! -L $directory && $(stat -c '%U' "$directory") == root ]]
pacman --query > "$directory/packages-before-online.txt"
shoal-system checkpoint
# No repository, trust or package-policy overrides. This unattended fixture
# supplies the transaction confirmation only within its new private VM.
timeout 1800 pacman --sync --refresh --sysupgrade --noconfirm
pacman --database --check
pacman --query > "$directory/packages-after-online.txt"
python - <<'PY'
import json, os, pathlib
root=pathlib.Path('/var/lib/shoal-calamares-check')
before=set((root/'packages-before-online.txt').read_text().splitlines())
after=set((root/'packages-after-online.txt').read_text().splitlines())
kernels=[p.parent.name for p in pathlib.Path('/usr/lib/modules').glob('*/pkgbase')
         if p.is_file() and p.read_text().strip()=='linux-cachyos']
assert len(kernels)==1
record={'schemaVersion':1,'transaction':'native pacman full upgrade',
        'beforeRunningKernel':os.uname().release,'expectedKernel':kernels[0],
        'changedPackages':sorted(after-before),'removedOrReplacedPackages':sorted(before-after),
        'kernelTransitionAvailable':os.uname().release!=kernels[0],
        'scope':'private NAT-connected VM; unchanged production signature policy'}
with (root/'online-upgrade.json').open('x') as target:
    json.dump(record,target)
print('SHOAL_CALAMARES_ONLINE_UPGRADE_RESULT='+json.dumps(record),flush=True)
PY
echo SHOAL_CALAMARES_ONLINE_UPGRADE_PASSED
