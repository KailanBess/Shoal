#!/usr/bin/env python3
"""Preserve the target transaction's repository bytes before archiso cleanup."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess

REPOSITORIES = ('cachyos', 'core', 'extra', 'multilib', 'shoal-local')
TARGET = Path('/work/build/archiso-work/x86_64/airootfs')
OUTPUT = Path('/work/build/reports/image-repository-databases')
HOOK = '    python /work/scripts/retain-image-repositories.py capture "${pacstrap_dir}"\n'
ANCHOR = '_cleanup_pacstrap_dir() {\n'
DELETE = '    [[ -d "${pacstrap_dir}/var/lib/pacman/sync" ]] && _unshare find "${pacstrap_dir}/var/lib/pacman/sync" -delete'


def instrument(text):
    if text.count(ANCHOR) != 1 or text.count(DELETE) != 1 or HOOK in text:
        raise ValueError('Unreviewed archiso cleanup contract')
    if text.index(DELETE) < text.index(ANCHOR):
        raise ValueError('Unexpected archiso cleanup order')
    return text.replace(ANCHOR, ANCHOR + HOOK)


def regular(path, maximum):
    value = path.lstat()
    if not stat.S_ISREG(value.st_mode) or value.st_nlink != 1 or not 0 < value.st_size <= maximum:
        raise ValueError('Expected a bounded regular evidence input: ' + str(path))
    return value


def retain(root, output, inventory, source, configuration):
    if not re.fullmatch('[a-f0-9]{40}', source):
        raise ValueError('An exact build source is required')
    repositories = [line.strip()[1:-1] for line in configuration.splitlines()
                    if re.fullmatch(r'\[[a-z][a-z0-9_-]*\]', line.strip()) and line.strip() != '[options]']
    if repositories != list(REPOSITORIES):
        raise ValueError('Image repository order changed')
    sync = root / 'var/lib/pacman/sync'
    if sync.is_symlink() or not sync.is_dir() or output.exists() or output.is_symlink():
        raise ValueError('Fresh output and actual target sync directory required')
    regular(inventory, 1024**2)
    inventory_bytes = inventory.read_bytes()
    expected = {name + '.db' for name in REPOSITORIES}
    paths = list(sync.iterdir())
    if {p.name for p in paths if p.name.endswith('.db')} != expected:
        raise ValueError('Target transaction is missing configured repositories')
    total = 0
    for file in paths:
        if file.name not in expected and file.name not in {name + '.sig' for name in expected}:
            raise ValueError('Unexpected target repository metadata')
        total += regular(file, 128 * 1024**2 if file.name.endswith('.db') else 65536).st_size
    if total > 512 * 1024**2:
        raise ValueError('Repository evidence exceeds its bound')
    output.mkdir()
    records = []
    for file in sorted(paths):
        digest = hashlib.sha256()
        observed = regular(file, 128 * 1024**2 if file.name.endswith('.db') else 65536)
        descriptor = os.open(file, os.O_RDONLY | getattr(os, 'O_NOFOLLOW', 0))
        with os.fdopen(descriptor, 'rb') as reader, (output / file.name).open('xb') as writer:
            before = os.fstat(reader.fileno())
            if (before.st_ino, before.st_dev, before.st_size) != (observed.st_ino, observed.st_dev, observed.st_size):
                raise ValueError('Repository input changed before capture')
            count = 0
            while chunk := reader.read(1024**2):
                count += len(chunk)
                if count > observed.st_size:
                    raise ValueError('Repository input grew during capture')
                digest.update(chunk)
                writer.write(chunk)
            after = os.fstat(reader.fileno())
            if count != observed.st_size or after.st_mtime_ns != before.st_mtime_ns:
                raise ValueError('Repository input changed during capture')
        records.append({'file': file.name, 'bytes': count, 'sha256': digest.hexdigest()})
    manifest = {'schemaVersion': 1, 'kind': 'actual-image-transaction-before-cleanup',
                'sourceCommit': source, 'inventorySha256': hashlib.sha256(inventory_bytes).hexdigest(),
                'repositoryOrder': list(REPOSITORIES), 'files': records,
                'completeCorrespondingSourceAudit': False,
                'scope': 'Target transaction metadata, not frozen repositories or a completed source audit'}
    with (output / 'manifest.json').open('x') as stream:
        json.dump(manifest, stream, indent=2)
        stream.write('\n')
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('operation', choices=('stage', 'capture'))
    parser.add_argument('path')
    args = parser.parse_args()
    if (os.name != 'posix' or os.geteuid() != 0 or Path.cwd() != Path('/work') or
            os.environ.get('SHOAL_EPHEMERAL_BUILDER') != 'yes' or not Path('/.dockerenv').is_file()):
        raise ValueError('Only the disposable image builder is supported')
    if args.operation == 'stage':
        original = Path(args.path)
        if original != Path('/usr/bin/mkarchiso'):
            raise ValueError('Only the installed archiso entry point is supported')
        regular(original, 512 * 1024)
        raw = original.read_bytes()
        patched = instrument(raw.decode()).encode()
        target = Path('/work/build/mkarchiso-with-evidence')
        with target.open('xb') as stream:
            stream.write(patched)
        with Path('/work/build/reports/mkarchiso-transaction-source.sh').open('xb') as stream:
            stream.write(raw)
        package = subprocess.run(['pacman', '--color', 'never', '--query', 'archiso'], check=True,
                                 capture_output=True, text=True, timeout=30).stdout.strip()
        if len(package) > 256 or not re.fullmatch(r'archiso [A-Za-z0-9_.:+~-]+', package):
            raise ValueError('Unexpected installed archiso package identity')
        receipt = {'originalSha256': hashlib.sha256(raw).hexdigest(),
                   'instrumentedSha256': hashlib.sha256(patched).hexdigest(),
                   'archisoPackage': package,
                   'scope': 'Private build copy; installed archiso is unchanged'}
        with Path('/work/build/reports/mkarchiso-evidence-patch.json').open('x') as stream:
            json.dump(receipt, stream, indent=2)
    else:
        if Path(args.path) != TARGET or TARGET.resolve() != TARGET:
            raise ValueError('Only the actual Shoal image root is supported')
        source = subprocess.run(['git', 'rev-parse', 'HEAD'], check=True, capture_output=True,
                                text=True, timeout=30).stdout.strip()
        retain(TARGET, OUTPUT, Path('/work/build/archiso-work/iso/arch/pkglist.x86_64.txt'), source,
               Path('/work/build/profile/pacman.conf').read_text())


if __name__ == '__main__':
    main()
