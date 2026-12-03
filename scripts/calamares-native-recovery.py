#!/usr/bin/python3
"""Acceptance fixture only: restore a newly Calamares-installed private VM.

Never packaged. Uses the unchanged installed/live product recovery command.
"""
import hashlib
import importlib.machinery
import importlib.util
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys

ROOT_MARKER = Path('/etc/shoal-native-recovery-fixture')
HOME_RELATIVE = Path('shoal/.local/share/shoal-native-recovery-fixture')
FIXTURE_HOME = Path('/home') / HOME_RELATIVE
USER_RELATIVE = Path('shoal/.local/share/shoal-native-user-data')
USER_DATA = Path('/home') / USER_RELATIVE
ORIGINAL = b'Shoal generated native recovery baseline\n'
DAMAGED = b'Shoal generated root damage; restore the checkpoint\n'
POST_CHECKPOINT = b'Generated user data created after the root checkpoint\n'


def require_private_guest(uid, serial, size, live, action):
    if (uid != 0 or serial != 'SHOAL_CALAMARES_LAB' or size != 40 * 1024**3
            or action not in ('prepare', 'record', 'mutate', 'restore', 'verify')
            or live != (action == 'restore')):
        raise ValueError('Native recovery test requires its new private Calamares guest and correct boot phase')


def run(*args, timeout=180):
    return subprocess.check_output(args, text=True, timeout=timeout, env={**os.environ, 'LC_ALL': 'C'})


def product():
    loader = importlib.machinery.SourceFileLoader('native_recovery_product', '/usr/bin/shoal-recovery')
    spec = importlib.util.spec_from_loader(loader.name, loader)
    module = importlib.util.module_from_spec(spec)
    sys.dont_write_bytecode = True
    loader.exec_module(module)
    return module


def digest(path):
    path = Path(path)
    if path.resolve(strict=True) != path.absolute():
        raise ValueError('Linked fixture path refused')
    with path.open('rb') as stream:
        value = os.fstat(stream.fileno())
        if not stat.S_ISREG(value.st_mode) or not 0 < value.st_size <= 1024**3:
            raise ValueError('Expected a bounded regular fixture file')
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def write_new(path, data, mode=0o600):
    descriptor = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, mode)
    with os.fdopen(descriptor, 'wb') as stream:
        stream.write(data)
        stream.flush()
        os.fsync(stream.fileno())


def read_baseline(directory):
    path = directory / 'baseline.json'
    metadata = path.lstat()
    if (not stat.S_ISREG(metadata.st_mode) or metadata.st_uid != 0
            or metadata.st_mode & 0o077 or not 0 < metadata.st_size <= 128 * 1024):
        raise ValueError('Expected private root-owned generated baseline')
    value = json.loads(path.read_text())
    if (value.get('schemaVersion') != 1 or not re.fullmatch(r'[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}', value.get('checkpoint', ''))
            or not re.fullmatch(r'[a-f0-9]{32}', value.get('machineId', ''))
            or not isinstance(value.get('bootFiles'), dict) or not 1 <= len(value['bootFiles']) <= 100):
        raise ValueError('Invalid native fixture baseline')
    return value


def boot_hashes(recovery, root, machine):
    files, _ = recovery.tree_files(root, machine)
    return {name: digest(root / name) for name in files if name.casefold() not in recovery.MUTABLE_BOOT_FILES}


def package_digest():
    return hashlib.sha256(run('/usr/bin/pacman', '--query').encode()).hexdigest()


def prepare():
    import pwd
    if run('/usr/bin/findmnt', '-n', '-o', 'FSROOT', '/home').strip() != '/@home':
        raise ValueError('Expected separate private @home')
    FIXTURE_HOME.mkdir(mode=0o700)
    write_new(ROOT_MARKER, ORIGINAL)
    write_new(USER_DATA, b'Generated user data before checkpoint\n')
    account = pwd.getpwnam('shoal')
    if not 1000 <= account.pw_uid < 65534:
        raise ValueError('Expected generated normal user')
    # Leave the baseline receipt private; the independent user file is owned by
    # the normal account and will deliberately change after the root snapshot.
    os.chown(USER_DATA, account.pw_uid, account.pw_gid)


def record(recovery):
    produced = json.loads(Path('/var/lib/shoal-calamares-check/native-checkpoint.json').read_text())['checkpoint']
    if produced['state'] != 'complete' or produced['device'] != '/dev/vda2':
        raise ValueError('Expected the actual completed product checkpoint')
    machine = Path('/etc/machine-id').read_text().strip()
    files = boot_hashes(recovery, Path('/boot'), machine)
    kernels = [name for name in files if re.fullmatch(machine + r'/[A-Za-z0-9._+-]+/linux', name)]
    if not kernels:
        raise ValueError('Actual native kernel-install payload required')
    value = {'schemaVersion': 1, 'checkpoint': produced['id'], 'machineId': machine,
             'rootUuid': run('/usr/bin/blkid', '-s', 'UUID', '-o', 'value', '/dev/vda2').strip(),
             'efiUuid': run('/usr/bin/blkid', '-s', 'UUID', '-o', 'value', '/dev/vda1').strip(),
             'bootFiles': files, 'damagedKernel': sorted(kernels)[0], 'packageDigest': package_digest(),
             'productSha256': digest('/usr/bin/shoal-recovery'),
             'inventorySha256': digest('/home/shoal/.local/share/AquariumDeviceInventory/inventory-v1.json')}
    write_new(FIXTURE_HOME / 'baseline.json', (json.dumps(value, indent=2) + '\n').encode())


def mutate(recovery):
    value = read_baseline(FIXTURE_HOME)
    if ROOT_MARKER.read_bytes() != ORIGINAL or digest('/usr/bin/shoal-recovery') != value['productSha256']:
        raise ValueError('Baseline root or product changed before mutation')
    kernel = Path('/boot') / value['damagedKernel']
    if digest(kernel) != value['bootFiles'][value['damagedKernel']]:
        raise ValueError('Kernel changed before the deliberate fixture mutation')
    # Damage only one byte of this disposable installed kernel. No boot file is
    # removed or replaced with a link, and the recovery ISO remains unchanged.
    descriptor = os.open(kernel, os.O_RDWR | os.O_NOFOLLOW)
    with os.fdopen(descriptor, 'r+b') as stream:
        if not stat.S_ISREG(os.fstat(stream.fileno()).st_mode):
            raise ValueError('Expected native regular kernel payload')
        first = stream.read(1)
        if len(first) != 1:
            raise ValueError('Empty fixture kernel')
        stream.seek(0)
        stream.write(bytes([first[0] ^ 0xff]))
        stream.flush()
        os.fsync(stream.fileno())
    with ROOT_MARKER.open('wb') as stream:
        stream.write(DAMAGED)
        stream.flush()
        os.fsync(stream.fileno())
    with USER_DATA.open('wb') as stream:
        stream.write(POST_CHECKPOINT)
        stream.flush()
        os.fsync(stream.fileno())
    if digest(kernel) == value['bootFiles'][value['damagedKernel']]:
        raise ValueError('Deliberate kernel damage was not observed')
    os.sync()
    print('SHOAL_CALAMARES_NATIVE_DAMAGE_PASSED', flush=True)


def offline_state(recovery, checkpoint=None):
    with recovery.mounted('/dev/vda2', 'ro,rescue=nologreplay,subvolid=5,nodev,nosuid,noexec') as top:
        value = read_baseline(top / '@home' / HOME_RELATIVE)
        if digest('/usr/bin/shoal-recovery') != value['productSha256']:
            raise ValueError('Live and installed product bytes differ')
        marker = (top / '@' / ROOT_MARKER.relative_to('/')).read_bytes()
        if (top / '@home' / USER_RELATIVE).read_bytes() != POST_CHECKPOINT:
            raise ValueError('Post-checkpoint user data changed')
        journal = None
        if checkpoint:
            if not re.fullmatch(r'@shoal-recovery/restore-[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}', checkpoint):
                raise ValueError('Unexpected product journal path')
            journal = json.loads((top / checkpoint / 'restore.json').read_text())
            if (journal['state'] != 'complete' or not re.fullmatch(r'@-before-restore-[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}', journal['previousRoot'])
                    or (top / journal['previousRoot'] / ROOT_MARKER.relative_to('/')).read_bytes() != DAMAGED):
                raise ValueError('Failed root was not preserved by the product')
    with recovery.mounted('/dev/vda1', 'ro,nodev,nosuid,noexec') as boot:
        files = boot_hashes(recovery, boot, value['machineId'])
    return value, marker, files, journal


def restore(recovery):
    mounts = json.loads(run('/usr/bin/lsblk', '--json', '--output', 'PATH,MOUNTPOINTS', '/dev/vda'))
    def require_unmounted(rows):
        for row in rows:
            if any(row.get('mountpoints') or []):
                raise ValueError('Private recovery disk is already mounted')
            require_unmounted(row.get('children', []))
    require_unmounted(mounts['blockdevices'])
    value, marker, before, _ = offline_state(recovery)
    if marker != DAMAGED or before[value['damagedKernel']] == value['bootFiles'][value['damagedKernel']]:
        raise ValueError('Both real root and native EFI damage must be observed')
    arguments = ['--root-device', '/dev/vda2', '--efi-device', '/dev/vda1', '--checkpoint', value['checkpoint']]
    refused = subprocess.run(['/usr/bin/shoal-recovery', 'restore', *arguments, '--confirm', 'intentionally-wrong'],
                             capture_output=True, text=True, timeout=60)
    if refused.returncode == 0 or 'Run review first, then provide its exact checkpoint/root/EFI confirmation' not in refused.stderr:
        raise ValueError('Wrong recovery confirmation was accepted')
    _, marker_after, after, _ = offline_state(recovery)
    if marker_after != marker or after != before:
        raise ValueError('Refused restore changed root or EFI')
    review = json.loads(run('/usr/bin/shoal-recovery', 'review', *arguments))
    confirmation = value['checkpoint'] + ':' + value['rootUuid'] + ':' + value['efiUuid']
    if review['confirmation'] != confirmation:
        raise ValueError('Review selected different filesystem identities')
    result = json.loads(run('/usr/bin/shoal-recovery', 'restore', *arguments, '--confirm', confirmation, timeout=600))
    if result['state'] != 'complete' or result['home'] != 'preserved':
        raise ValueError('Product did not report completed native restore')
    _, marker_after, restored, journal = offline_state(recovery, result['journalFromBtrfsTop'])
    if marker_after != ORIGINAL or restored != value['bootFiles']:
        raise ValueError('Restored actual root/native boot payload bytes differ')
    print('SHOAL_CALAMARES_NATIVE_RESTORE_PASSED=' + json.dumps({
        'checkpoint': value['checkpoint'], 'restoredBootFiles': len(restored),
        'wrongConfirmationUnchanged': True, 'previousRootPreserved': True,
        'journalState': journal['state'], 'postCheckpointHomePreserved': True}), flush=True)


def verify(recovery):
    value = read_baseline(FIXTURE_HOME)
    if (ROOT_MARKER.read_bytes() != ORIGINAL or USER_DATA.read_bytes() != POST_CHECKPOINT
            or boot_hashes(recovery, Path('/boot'), value['machineId']) != value['bootFiles']
            or package_digest() != value['packageDigest']
            or digest('/home/shoal/.local/share/AquariumDeviceInventory/inventory-v1.json') != value['inventorySha256']):
        raise ValueError('Disk-only restored root, EFI, package database or home bytes differ')
    print('SHOAL_CALAMARES_NATIVE_RESTORED_BOOT_PASSED=' + json.dumps({
        'bootId': Path('/proc/sys/kernel/random/boot_id').read_text().strip(),
        'kernel': os.uname().release, 'bootFiles': len(value['bootFiles']),
        'packageDatabase': 'unchanged', 'postCheckpointHome': 'preserved'}), flush=True)


def main():
    action = sys.argv[1] if len(sys.argv) == 2 else ''
    require_private_guest(os.geteuid(), Path('/sys/block/vda/serial').read_text().strip(),
                          int(run('/usr/bin/blockdev', '--getsize64', '/dev/vda')),
                          Path('/run/archiso/bootmnt').exists(), action)
    # Fixed private guest console only; no fixture output is a host command.
    if action in ('mutate', 'restore'):
        console = os.open('/dev/ttyS0', os.O_WRONLY)
        os.dup2(console, 1)
        os.dup2(console, 2)
        os.close(console)
    recovery = product()
    globals()[action](recovery) if action != 'prepare' else prepare()


if __name__ == '__main__':
    try:
        main()
    except BaseException:
        print('SHOAL_CALAMARES_CHECK_FAILED native-recovery-fixture', flush=True)
        raise
