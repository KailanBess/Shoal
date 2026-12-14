#!/usr/bin/env python3
"""Disposable CI-only native filesystem fault lab; never selects a host disk.

Exercises generated Btrfs roots and FAT boot files, not an installed/bootable OS.
The test child bypasses only live-image identity checks. Device/layout/archive
validation, native mounts/snapshots, root renames and boot writes are real.
"""
from contextlib import contextmanager
import hashlib
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import tarfile
import tempfile
import time
from types import SimpleNamespace
from unittest.mock import patch

PROJECT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('fault_lab_recovery', PROJECT / 'desktop/shoal-recovery.py')
recovery = importlib.util.module_from_spec(spec)
spec.loader.exec_module(recovery)
IDENTIFIER = '20261214T120000Z-0123456789ab'
PHASES = ('previous-root-renamed', 'checkpoint-root-renamed', 'first-boot-file', 'completion-journal')
ENV = {'PATH': '/usr/sbin:/usr/bin:/sbin:/bin', 'LC_ALL': 'C', 'HOME': '/root'}


def require_lab():
    if os.name != 'posix' or os.geteuid() != 0 or os.environ.get('SHOAL_RECOVERY_FAULT_LAB') != '1' or os.environ.get('GITHUB_ACTIONS') != 'true':
        raise ValueError('Only an explicitly enabled disposable Linux CI runner is supported')


def run(arguments, *, input=None, check=True):
    result = subprocess.run(arguments, input=input, text=True, capture_output=True, check=False, timeout=90, env=ENV)
    if check and result.returncode:
        print(result.stdout + result.stderr, file=sys.stderr, flush=True)
        result.check_returncode()
    return result


def tool(name):
    executable = shutil.which(name, path=ENV['PATH'])
    if not executable:
        raise ValueError('Required native fixture tool is missing: ' + name)
    return executable


def check(value, detail):
    if not value:
        raise AssertionError(detail)


def unmount_owned(loop):
    # Abrupt child exit bypasses its context managers. Match only device numbers
    # of our newly allocated loop partitions, never a name-only mount search.
    devices = {os.stat(loop + 'p' + str(i)).st_rdev for i in (1, 2)}
    identities = {(os.major(value), os.minor(value)) for value in devices}
    targets = []
    for line in Path('/proc/self/mountinfo').read_text().splitlines():
        fields = line.split()
        major, minor = map(int, fields[2].split(':'))
        source = fields[fields.index('-') + 2]
        # Btrfs uses an anonymous superblock device number in mountinfo;
        # its recorded source still identifies our exact loop partition.
        if (major, minor) in identities or source in (loop + 'p1', loop + 'p2'):
            target = Path(fields[4])
            if target.parent != Path('/run') or not target.name.startswith('shoal-offline-'):
                raise ValueError('Refusing to unmount an unexpected fixture target')
            targets.append(target)
    for target in sorted(targets, key=lambda p: len(p.parts), reverse=True):
        run([tool('umount'), str(target)])
        target.rmdir()  # Never recursive cleanup of a possibly mounted tree.


@contextmanager
def native_disk(directory):
    image = directory / 'generated.img'
    with image.open('xb') as stream:
        stream.truncate(512 * 1024**2)
    run([tool('sfdisk'), str(image)], input='label: gpt\nunit: sectors\n\nstart=2048,size=196608,type=C12A7328-F81F-11D2-BA4B-00A0C93EC93B\nstart=198656,type=0FC63DAF-8483-4772-8E79-3D69D8477DE4\n')
    loop = run([tool('losetup'), '--find', '--show', '--partscan', str(image)]).stdout.strip()
    if not re.fullmatch(r'/dev/loop[0-9]+', loop):
        raise ValueError('Unexpected loop allocation result')
    try:
        observation = json.loads(run([tool('losetup'), '--json', '--list', '--output', 'NAME,BACK-FILE', loop]).stdout)['loopdevices']
        check(len(observation) == 1 and observation[0]['name'] == loop and Path(observation[0]['back-file']).resolve() == image.resolve(), 'Loop mapping must match the exact new private file')
        for _ in range(50):
            if all(Path(loop + 'p' + str(i)).exists() for i in (1, 2)):
                break
            time.sleep(0.1)
        for number in (1, 2):
            check(stat.S_ISBLK(os.stat(loop + 'p' + str(number)).st_mode), 'Expected newly allocated loop partition')
        run([tool('mkfs.vfat'), '-F', '32', loop + 'p1'])
        run([tool('mkfs.btrfs'), '-f', loop + 'p2'])
        # Rapidly reusing loop device numbers can leave udev's lsblk database
        # briefly empty/stale after mkfs. Refresh only our two new partitions,
        # then demand the same exact identity the product will observe.
        for number in (1, 2):
            run([tool('udevadm'), 'trigger', '--action=change', '--subsystem-match=block',
                 '--sysname-match=' + Path(loop + 'p' + str(number)).name])
        run([tool('udevadm'), 'settle', '--timeout=15'])
        for _ in range(100):
            try:
                for number, filesystem in ((1, 'vfat'), (2, 'btrfs')):
                    observed = recovery.device(loop + 'p' + str(number), filesystem)
                    check(observed['uuid'] == uuid(loop + 'p' + str(number)), 'Udev and raw filesystem UUID must agree')
                break
            except (ValueError, AssertionError):
                time.sleep(0.1)
        else:
            print(run([tool('lsblk'), '--json', '--output', 'PATH,TYPE,FSTYPE,UUID,MOUNTPOINTS', loop]).stdout, file=sys.stderr)
            raise ValueError('Fresh loop partitions did not reach their formatted identities')
        yield loop
    finally:
        # Refuse detach/unlink if any fixture mount cannot be safely removed.
        unmount_owned(loop)
        run([tool('losetup'), '--detach', loop])
        image.unlink()


def uuid(device):
    return run([tool('blkid'), '-p', '-s', 'UUID', '-o', 'value', device]).stdout.strip()


def seed(loop):
    root_uuid, efi_uuid = uuid(loop + 'p2'), uuid(loop + 'p1')
    with recovery.mounted(loop + 'p2', recovery.root_mount_options(True)) as top:
        run([tool('btrfs'), 'subvolume', 'create', str(top / '@')])
        run([tool('btrfs'), 'subvolume', 'create', str(top / '@home')])
        (top / '@/etc').mkdir()
        (top / '@/etc/shoal-release').write_text(json.dumps({'name': 'Shoal OS'}))
        (top / '@/etc/fstab').write_text('UUID=' + root_uuid + ' / btrfs defaults,subvol=@ 0 0\nUUID=' + efi_uuid + ' /boot vfat defaults 0 2\nUUID=' + root_uuid + ' /home btrfs defaults,subvol=@home 0 0\n')
        (top / '@/generated-root').write_bytes(b'checkpoint root bytes')
        (top / '@home/generated-home').write_bytes(b'post-checkpoint user bytes')
        storage = top / '@shoal-recovery'
        storage.mkdir(mode=0o700)
        checkpoint = storage / IDENTIFIER
        checkpoint.mkdir(mode=0o700)
        run([tool('btrfs'), 'subvolume', 'snapshot', '-r', str(top / '@'), str(checkpoint / 'root')])
        (top / '@/generated-root').write_bytes(b'previous damaged root bytes')
        archived = {
            'vmlinuz-generated': b'checkpoint kernel bytes',
            'initramfs-generated': b'checkpoint initrd bytes',
            'loader/entries/generated.conf': ('title Generated fixture\nlinux /vmlinuz-generated\ninitrd /initramfs-generated\noptions root=UUID=' + root_uuid + ' rootflags=subvol=@\n').encode(),
            'loader/random-seed': b'checkpoint seed must never be rewound',
        }
        with tarfile.open(checkpoint / 'boot.tar', 'x:') as archive:
            for name, content in archived.items():
                member = tarfile.TarInfo(name)
                member.size = len(content)
                archive.addfile(member, io.BytesIO(content))
        metadata = {'schemaVersion': 2, 'id': IDENTIFIER, 'state': 'complete', 'rootSnapshot': 'root', 'bootArchive': 'boot.tar',
                    'bootSha256': hashlib.sha256((checkpoint / 'boot.tar').read_bytes()).hexdigest(),
                    'mounts': {'root': {'fstype': 'btrfs', 'target': '/', 'uuid': root_uuid, 'fsroot': '/@'},
                               'boot': {'fstype': 'vfat', 'target': '/boot', 'uuid': efi_uuid},
                               'home': {'fstype': 'btrfs', 'target': '/home', 'fsroot': '/@home', 'uuid': root_uuid}}}
        (checkpoint / 'checkpoint.json').write_text(json.dumps(metadata))
        with recovery.mounted(loop + 'p1', 'rw,nodev,nosuid,noexec') as boot:
            (boot / 'loader/entries').mkdir(parents=True)
            for name, content in archived.items():
                (boot / name).write_bytes(content)
            (boot / 'vmlinuz-generated').write_bytes(b'previous damaged kernel bytes')
            (boot / 'initramfs-generated').write_bytes(b'previous damaged initrd bytes')
            (boot / 'loader/random-seed').write_bytes(b'current seed must be preserved')
            run([tool('sync'), '-f', str(boot)])
        run([tool('sync'), '-f', str(top)])
    return SimpleNamespace(action='restore', root_device=loop + 'p2', efi_device=loop + 'p1', checkpoint=IDENTIFIER,
                           confirm=IDENTIFIER + ':' + root_uuid + ':' + efi_uuid)


def child(request, phase, mode):
    require_lab()
    arguments = SimpleNamespace(**json.loads(Path(request).read_text()))
    original_record, original_is_dir = recovery.record, Path.is_dir
    original_rename, original_copy, original_write = os.rename, recovery.copy_member, recovery.write_record
    renamed = 0

    def fault(selected):
        if selected != phase:
            return
        if mode == 'exit':
            os._exit(91)  # Deliberately skips exception handlers/finally blocks.
        raise OSError('Generated interruption after ' + selected)

    def rename(source, destination):
        nonlocal renamed
        original_rename(source, destination)
        renamed += 1
        fault('previous-root-renamed' if renamed == 1 else 'checkpoint-root-renamed')

    def copy(source, destination, size):
        original_copy(source, destination, size)
        fault('first-boot-file')

    def write(path, value):
        if value.get('state') == 'complete':
            fault('completion-journal')
        original_write(path, value)

    # The fixture is intentionally not a Shoal live OS. Only these two identity
    # observations are substituted; native device, UUID and layout checks run.
    with patch.object(recovery, 'record', side_effect=lambda p: {'name': 'Shoal OS'} if p == Path('/etc/shoal-release') else original_record(p)), \
         patch.object(Path, 'is_dir', lambda p: True if p == Path('/run/archiso') else original_is_dir(p)), \
         patch.object(recovery.os, 'rename', side_effect=rename), \
         patch.object(recovery, 'copy_member', side_effect=copy), \
         patch.object(recovery, 'write_record', side_effect=write):
        recovery.recover(arguments)


def inspect(loop, phase, mode):
    with recovery.mounted(loop + 'p2', recovery.root_mount_options(False)) as top:
        operations = list((top / '@shoal-recovery').glob('restore-*'))
        check(len(operations) == 1, 'Exactly one recovery attempt must be retained')
        operation = operations[0]
        journal = json.loads((operation / 'restore.json').read_text())
        expected_state = 'interrupted-manual-live-recovery-required' if mode == 'raise' else {
            'previous-root-renamed': 'prepared', 'checkpoint-root-renamed': 'previous-root-preserved',
            'first-boot-file': 'checkpoint-root-activated', 'completion-journal': 'checkpoint-root-activated',
        }[phase]
        check(journal['state'] == expected_state, 'Journal must retain the exact durable/handled interruption state')
        previous = top / journal['previousRoot']
        check((previous / 'generated-root').read_bytes() == b'previous damaged root bytes', 'Previous root bytes must survive')
        restored = top / (journal['candidateRoot'] if phase == 'previous-root-renamed' else '@')
        check((restored / 'generated-root').read_bytes() == b'checkpoint root bytes', 'Checkpoint root bytes must survive')
        check((top / '@home/generated-home').read_bytes() == b'post-checkpoint user bytes', 'Post-checkpoint home must remain unchanged')
        check(hashlib.sha256((operation / 'previous-boot.tar').read_bytes()).hexdigest() == journal['previousBootSha256'], 'Retained previous boot archive must match the recorded digest')
        with tarfile.open(operation / 'previous-boot.tar') as backup:
            check(backup.extractfile('vmlinuz-generated').read() == b'previous damaged kernel bytes', 'Previous kernel bytes must be recoverable')
        checkpoint = top / '@shoal-recovery' / IDENTIFIER
        check((checkpoint / 'root/generated-root').read_bytes() == b'checkpoint root bytes', 'Original read-only checkpoint must remain intact')
        with recovery.mounted(loop + 'p1', 'ro,nodev,nosuid,noexec') as boot:
            check((boot / 'loader/random-seed').read_bytes() == b'current seed must be preserved', 'Current boot entropy must never be rewound')
            expected_kernel = b'checkpoint kernel bytes' if phase in ('first-boot-file', 'completion-journal') else b'previous damaged kernel bytes'
            check((boot / 'vmlinuz-generated').read_bytes() == expected_kernel, 'Actual EFI mutation must match the injected phase')
        return {'phase': phase, 'mode': mode, 'journalState': journal['state'], 'previousRootPreserved': True,
                'checkpointPreserved': True, 'previousBootVerified': True, 'homePreserved': True, 'currentSeedPreserved': True}


def main():
    require_lab()
    if len(sys.argv) == 5 and sys.argv[1] == '--child':
        child(sys.argv[2], sys.argv[3], sys.argv[4])
        return
    parent = Path(os.environ['RUNNER_TEMP']).resolve(strict=True)
    if not parent.is_absolute() or parent == Path('/') or parent.is_symlink():
        raise ValueError('An existing explicit CI scratch parent is required')
    work = Path(tempfile.mkdtemp(prefix='shoal-recovery-fault-', dir=parent))
    work.chmod(0o700)
    results = []
    output = PROJECT / 'reports/recovery-faults'
    output.mkdir(parents=True, exist_ok=True)
    for phase in PHASES:
        for mode in ('raise', 'exit'):
            directory = work / (phase + '-' + mode)
            directory.mkdir(mode=0o700)
            with native_disk(directory) as loop:
                arguments = seed(loop)
                request = directory / 'request.json'
                request.write_text(json.dumps(vars(arguments)))
                completed = subprocess.run([sys.executable, str(Path(__file__).resolve()), '--child', str(request), phase, mode],
                                           capture_output=True, text=True, timeout=90)
                (output / (phase + '-' + mode + '.log')).write_text(completed.stdout + completed.stderr)
                check(completed.returncode == (91 if mode == 'exit' else 1), 'Fault must actually interrupt the child: ' + completed.stderr)
                unmount_owned(loop)
                result = inspect(loop, phase, mode)
                results.append(result)
                (output / 'completed-cases.json').write_text(json.dumps(results, indent=2) + '\n')
                print(json.dumps(result), flush=True)
    report = {'schemaVersion': 1, 'scope': 'Generated native Btrfs/FAT loopback filesystems on disposable CI, no installed or bootable OS',
              'cases': results, 'liveImageIdentitySubstituted': True, 'nativeDeviceAndLayoutChecks': True,
              'powerLossQualified': False, 'physicalHardwareQualified': False, 'automaticRollbackClaimed': False}
    (output / 'review.json').write_text(json.dumps(report, indent=2) + '\n')
    print('SHOAL_NATIVE_RECOVERY_FAULT_LAB_PASSED=8', flush=True)


if __name__ == '__main__':
    main()
