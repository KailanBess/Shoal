#!/usr/bin/python3
"""Read-only acceptance of the actual disposable Calamares checkpoint.

Uses the installed product's parser; never repairs files or restores a root.
"""
import hashlib
import importlib.machinery
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile


def require_private_guest(uid, serial, size, live):
    if uid != 0 or serial != 'SHOAL_CALAMARES_LAB' or size != 40 * 1024**3 or live:
        raise ValueError('Native checkpoint review requires the private installed Calamares guest')


def main():
    require_private_guest(os.geteuid(), Path('/sys/block/vda/serial').read_text().strip(),
                          int(subprocess.check_output(['/usr/bin/blockdev', '--getsize64', '/dev/vda'], text=True)),
                          Path('/run/archiso/bootmnt').exists())
    loader = importlib.machinery.SourceFileLoader('installed_recovery', '/usr/bin/shoal-recovery')
    spec = importlib.util.spec_from_loader(loader.name, loader)
    recovery = importlib.util.module_from_spec(spec)
    previous_cache_policy = sys.dont_write_bytecode
    try:
        sys.dont_write_bytecode = True
        loader.exec_module(recovery)
    finally:
        sys.dont_write_bytecode = previous_cache_policy
    produced = json.loads(Path('/var/lib/shoal-calamares-check/native-checkpoint.json').read_text())['checkpoint']
    if produced.get('state') != 'complete' or produced.get('device') != '/dev/vda2' or not recovery.ID.fullmatch(produced.get('id', '')):
        raise ValueError('Actual checkpoint helper did not return the private completed checkpoint')
    root_uuid = subprocess.check_output(['/usr/bin/blkid', '-s', 'UUID', '-o', 'value', '/dev/vda2'], text=True).strip()
    efi_uuid = subprocess.check_output(['/usr/bin/blkid', '-s', 'UUID', '-o', 'value', '/dev/vda1'], text=True).strip()
    top = Path(tempfile.mkdtemp(prefix='shoal-native-checkpoint-review-', dir='/run'))
    mounted = False
    try:
        subprocess.run(['/usr/bin/mount', '-t', 'btrfs', '-o', 'ro,subvolid=5,nodev,nosuid,noexec', '/dev/vda2', str(top)], check=True, timeout=30)
        mounted = True
        options = subprocess.check_output(['/usr/bin/findmnt', '-n', '-o', 'OPTIONS', '--target', str(top)], text=True).strip().split(',')
        if 'ro' not in options:
            raise ValueError('Checkpoint inspection mount must remain read-only')
        directory = top / '@shoal-recovery' / produced['id']
        record, subvolume = recovery.checkpoint_record(directory, produced['id'], root_uuid, efi_uuid)
        snapshot = directory / 'root'
        if subprocess.check_output(['/usr/bin/btrfs', 'property', 'get', '-t', 's', str(snapshot), 'ro'], text=True).strip() != 'ro=true':
            raise ValueError('Actual checkpoint snapshot is not read-only')
        recovery.validate_fstab(snapshot, root_uuid, efi_uuid, subvolume, record['mounts']['home']['uuid'])
        machine_id = recovery.checkpoint_machine_id(snapshot)
        with recovery.regular(directory / 'boot.tar', recovery.MAX_BOOT) as stream:
            if hashlib.file_digest(stream, 'sha256').hexdigest() != record['bootSha256'] or record['bootSha256'] != produced['bootSha256']:
                raise ValueError('Actual checkpoint boot archive checksum differs')
            stream.seek(0)
            with tarfile.open(fileobj=stream, mode='r:') as archive:
                files, _, _ = recovery.archive_files(archive, machine_id)
                recovery.validate_boot_entries(archive, files, root_uuid, subvolume, machine_id)
        current, _ = recovery.tree_files(Path('/boot'), machine_id)
        print('SHOAL_CALAMARES_NATIVE_CHECKPOINT_REVIEW_PASSED=' + json.dumps({'machineId': machine_id, 'archivedFiles': len(files), 'currentFiles': len(current), 'scope': 'actual checkpoint structure verified read-only; no restore performed'}))
    finally:
        if mounted:
            subprocess.run(['/usr/bin/umount', str(top)], check=True, timeout=30)
        top.rmdir()


if __name__ == '__main__':
    main()
