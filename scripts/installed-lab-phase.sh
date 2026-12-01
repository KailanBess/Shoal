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
[[ $(stat -c '%u' /home/shoal/.local) == 1000 && $(stat -c '%u' /home/shoal/.local/share) == 1000 ]]
runuser -u shoal -- test -w /home/shoal/.local/share
runuser -u shoal -- mkdir /home/shoal/.local/share/shoal-write-probe
runuser -u shoal -- rmdir /home/shoal/.local/share/shoal-write-probe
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
if [[ $phase == recovery || $phase == restored || $phase == paired-restored ]]; then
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
    # Exercise the actual reviewed helper and pacman without network or host
    # transactions. This unsigned repository contains only our generated CC0
    # fixture. The real signed repository policy is restored byte-for-byte before
    # subsequent checkpoints and is never weakened in the distributable profile.
    repo-add /home/shoal-lab-repository/shoal-lab.db.tar.gz /home/shoal-lab-repository/fixture-1.pkg.tar
    python - <<'PY'
import hashlib,json,pathlib,subprocess
configuration=pathlib.Path('/etc/pacman.conf')
original=configuration.read_bytes()
try:
    configuration.write_text('[options]\nArchitecture = auto\nSigLevel = PackageOptional DatabaseOptional\n[shoal-lab]\nServer = file:///home/shoal-lab-repository\n')
    subprocess.run(['/usr/bin/shoal-system','remove','--package','shoal-lab-fixture'],input='y\n',text=True,check=True)
    missing=subprocess.run(['/usr/bin/pacman','--config','/etc/aquarium/pacman-query.conf','--query','shoal-lab-fixture'],capture_output=True)
    assert missing.returncode!=0
    subprocess.run(['/usr/bin/shoal-system','install','--package','shoal-lab/shoal-lab-fixture'],input='y\n',text=True,check=True)
    assert pathlib.Path('/usr/share/shoal-lab/package-version').read_text().strip()=='1'
    records=[json.loads(p.read_text()) for p in pathlib.Path('/var/lib/shoal-system').glob('*.json')]
    for action,target in [('remove','shoal-lab-fixture'),('install','shoal-lab/shoal-lab-fixture')]:
        observed=[r for r in records if r.get('action')==action and r.get('package')==target]
        assert len(observed)==1 and observed[0]['state']=='completed' and observed[0]['exitCode']==0
finally:
    configuration.write_bytes(original)
assert hashlib.sha256(configuration.read_bytes()).digest()==hashlib.sha256(original).digest()
print('SHOAL_LAB_PACMAN_INSTALL_REMOVE_JOURNAL_PASSED')
PY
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
  paired-restored)
    [[ $(findmnt -n -o FSROOT /) == /@ ]]
    python - <<'PY'
import hashlib,json,pathlib,tarfile
top=pathlib.Path('/run/shoal-top')
checkpoint=json.load(open('/home/shoal-lab-paired-checkpoint.json'))['checkpoint']['id']
folder=top/'@shoal-recovery'/checkpoint
record=json.loads((folder/'checkpoint.json').read_text())
assert record['schemaVersion']==2 and record['state']=='complete'
with tarfile.open(folder/'boot.tar') as archive:
    for member in archive:
        if member.isfile():
            name=member.name.removeprefix('./')
            if name=='loader/random-seed':
                # Mutable entropy state is preserved by recovery and then
                # legitimately rotated again by systemd-boot on this boot.
                continue
            actual=pathlib.Path('/boot')/name
            with archive.extractfile(member) as expected, actual.open('rb') as restored:
                assert hashlib.file_digest(expected,'sha256').digest()==hashlib.file_digest(restored,'sha256').digest(),name
operations=[p for p in (top/'@shoal-recovery').glob('restore-*/restore.json') if json.loads(p.read_text()).get('checkpoint')==checkpoint]
assert len(operations)==1
operation=json.loads(operations[0].read_text())
assert operation['state']=='complete'
assert (top/operation['previousRoot']/'etc/shoal-lab-marker').read_text().strip()=='paired-root-damage'
assert (operations[0].parent/'previous-boot.tar').is_file()
assert not pathlib.Path('/boot/loader/obsolete.conf').exists()
print('SHOAL_LAB_PAIRED_ROOT_EFI_PAYLOAD_HASHES_PASSED')
PY
    echo SHOAL_LAB_PAIRED_RESTORED_BOOT_PASSED
    ;;
  *) exit 1 ;;
esac
umount /run/shoal-top
sync
# Keep the real display/apps available for manually reviewed QMP captures.
if [[ $phase == restored || $phase == paired-restored ]]; then
  python - <<'PY'
import json,os,pathlib,stat,subprocess,time
root=pathlib.Path('/home/shoal/.local/share/shoal-lab')
boot=pathlib.Path('/proc/sys/kernel/random/boot_id').read_text().strip()
for app in ('aquarium','fishbowl','fileorganizer','deviceinventory','workspacelauncher','fishnet','fishtank'):
    present=subprocess.run(['/usr/bin/pacman','--config','/etc/aquarium/pacman-query.conf','--query',app+'-shoal'],capture_output=True).returncode==0
    if not present:
        continue
    path=root/('app-'+app+'.json')
    deadline=time.monotonic()+90
    record=None
    while time.monotonic()<deadline:
        try:
            value=path.lstat()
            assert stat.S_ISREG(value.st_mode) and value.st_uid==1000 and value.st_size<=8192,app
            candidate=json.loads(path.read_text())
            if candidate.get('bootId')==boot:
                if candidate.get('state')=='failed':
                    raise RuntimeError(candidate)
                if candidate.get('state')=='window-observed':
                    record=candidate
                    break
        except FileNotFoundError:
            pass
        time.sleep(.2)
    assert record is not None,('Owned application window deadline',app)
    assert record['state']=='window-observed' and record['bootId']==boot and record['app']==app,record
    assert record['uid']==1000 and type(record['pid']) is int and record['pid']>1
    assert record['profileWritable'] is True
    assert '/' not in record['profile'] and record['profile'] not in ('.','..')
    profile=root.parent/record['profile']
    assert profile.is_dir() and not profile.is_symlink() and profile.stat().st_uid==1000
    assert pathlib.Path('/proc',str(record['pid'])).stat().st_uid==1000,record
    assert pathlib.Path('/proc',str(record['pid']),'stat').read_text().rsplit(') ',1)[1].split()[19]==record['startTicks'],record
    os.kill(record['pid'],0)
    print('SHOAL_LAB_APP_WINDOW='+json.dumps(record,ensure_ascii=True),flush=True)
    log=root/('app-'+app+'.log')
    assert log.is_file() and not log.is_symlink() and log.stat().st_uid==1000 and log.stat().st_size<=65536,app
    if log.stat().st_size:
        print('SHOAL_LAB_APP_STDERR='+app+'\n'+log.read_text(errors='replace')[-16384:],flush=True)
    print('SHOAL_LAB_APP_READY='+app,flush=True)
print('SHOAL_LAB_OWNED_APP_WINDOWS_PASSED',flush=True)
PY
  # Keep all observed windows available for the host's final display captures.
  sleep 90
else
  sleep 180
fi
if [[ $phase == restored ]]; then
  # This additional scenario exercises actual paired EFI/root replacement from
  # a live image. The old recovery entry points at another root and is excluded
  # from the supported dedicated-root checkpoint before capture.
  rm -f /boot/loader/entries/shoal-recovery.conf
  # Earlier lab boots deliberately allow @recovery through the kernel command
  # line. The explicit paired edition accepts the ordinary named-root fstab.
  awk '$2 == "/" { $4="rw,relatime,compress=zstd,subvol=@" } $2 == "/home" { $4="rw,relatime,compress=zstd,subvol=@home" } { print }' /etc/fstab > /etc/fstab.shoal-lab-new
  mv /etc/fstab.shoal-lab-new /etc/fstab
  shoal-system checkpoint | tee /home/shoal-lab-paired-checkpoint.json
  pacman --upgrade --noconfirm /home/shoal-lab-repository/fixture-2.pkg.tar
  printf 'paired-root-damage\n' > /etc/shoal-lab-marker
  # Deliberately unbootable kernel bytes exist only on this private VM disk.
  printf 'generated corrupt kernel fixture\n' > /boot/vmlinuz-linux-cachyos
  printf 'obsolete generated EFI file\n' > /boot/loader/obsolete.conf
  printf 'paired-restored\n' > /home/shoal-lab-phase
fi
echo "SHOAL_LAB_PHASE_COMPLETE=$phase"
systemctl poweroff
