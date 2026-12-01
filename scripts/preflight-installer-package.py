#!/usr/bin/env python3
"""Check hash-locked Calamares package inputs before compiling the app suite.

The package is downloaded with pacman's normal signature checks by the isolated
builder. Only the nine fixed configuration members are read; nothing executes.
"""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import shutil
import subprocess


def extract_locked(archive, target, lock):
    if target.exists() or target.is_symlink():
        raise ValueError("Requires a new installer preflight root")
    if lock.get('schemaVersion') != 1 or len(lock.get('files', {})) != 9:
        raise ValueError("Invalid installer input lock")
    members = {}
    for name, expected in lock['files'].items():
        if name.startswith('/') or '..' in Path(name).parts or not name.startswith(('etc/calamares/', 'usr/share/calamares/')):
            raise ValueError("Unrecognized locked installer member")
        content = subprocess.run(['/usr/bin/bsdtar', '-xOf', str(archive), name], capture_output=True,
                                 check=True, timeout=30).stdout
        if len(content) > 256 * 1024 or hashlib.sha256(content).hexdigest() != expected:
            raise ValueError("Downloaded installer template differs; review before an ISO build: " + name)
        members[name] = content
    target.mkdir(parents=True)
    for name, content in members.items():
        path = target / name
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open('xb') as output:
            output.write(content)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive')
    parser.add_argument('source')
    parser.add_argument('target')
    arguments = parser.parse_args()
    project = Path(__file__).resolve().parents[1]
    archive, source, target = map(lambda p: Path(p).absolute(), (arguments.archive, arguments.source, arguments.target))
    if not archive.resolve().is_relative_to(project / 'build/installer-preflight-packages') or not archive.is_file() or archive.is_symlink():
        raise ValueError('Expected a downloaded installer package in this isolated builder')
    if archive.stat().st_size > 256 * 1024**2 or source.resolve() != project / 'build/installer-preflight-root' or not target.resolve().is_relative_to(project / 'build/reports'):
        raise ValueError('Unexpected installer preflight paths or archive size')
    for path in [source, target, *source.parents, *target.parents]:
        if path.is_symlink():
            raise ValueError('Linked installer preflight output')
    lock = json.loads((project / 'config/installer-upstream.json').read_text())
    extract_locked(archive, source, lock)
    icon = source / 'usr/share/pixmaps/aquarium.ico'
    icon.parent.mkdir(parents=True)
    shutil.copyfile(project / 'src/Aquarium.Linux/Assets/Aquarium.ico', icon)
    spec = importlib.util.spec_from_file_location('installer', project / 'desktop/shoal-installer.py')
    installer = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(installer)
    version = json.loads((project / 'config/preview.json').read_text())['version']
    installer.prepare_configuration(source, target, lock, version)
    print('Downloaded installer templates and Shoal transformations passed before suite compilation; UI acceptance remains separate.')


if __name__ == '__main__':
    main()
