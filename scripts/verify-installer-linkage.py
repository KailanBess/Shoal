#!/usr/bin/env python3
"""Fail a disposable builder on unresolved Calamares ELF/runtime libraries.

Does not install an OS or invoke installer actions. Version output and linked
libraries are bounded checks; actual wizard/install acceptance remains separate.
"""
import argparse
import json
import os
from pathlib import Path
import re
import stat
import subprocess


def missing_libraries(text):
    return sorted(set(re.findall(r'^\s*(\S+)\s+=>\s+not found\s*$', text, re.M)))


def targets(root):
    main = root / 'usr/bin/calamares'
    candidates = [main, *(root / 'usr/lib').glob('libcalamares*.so*'), *(root / 'usr/lib/calamares').rglob('*.so*')]
    selected = []
    for path in candidates:
        if path.is_symlink():
            continue  # Real versioned library files are examined, not aliases.
        metadata = path.lstat()
        if not stat.S_ISREG(metadata.st_mode) or metadata.st_mode & 0o022:
            raise ValueError('Unprotected installer ELF candidate')
        with path.open('rb') as stream:
            if stream.read(4) == b'\x7fELF':
                selected.append('/' + path.relative_to(root).as_posix())
    partition = '/usr/lib/calamares/modules/partition/libcalamares_viewmodule_partition.so'
    if '/usr/bin/calamares' not in selected or partition not in selected or len(selected) > 256:
        raise ValueError('Expected a complete bounded Calamares binary/module set')
    return sorted(set(selected))


def command(root, arguments, timeout=30):
    prefix = [] if root == Path('/') else ['/usr/bin/chroot', str(root)]
    result = subprocess.run(prefix + arguments, capture_output=True, text=True, timeout=timeout,
                            env={'PATH': '/usr/bin', 'HOME': '/root', 'LC_ALL': 'C', 'QT_QPA_PLATFORM': 'offscreen'})
    if len(result.stdout) + len(result.stderr) > 4 * 1024**2:
        raise ValueError('Oversized installer loader output')
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root')
    parser.add_argument('report')
    args = parser.parse_args()
    project = Path(__file__).resolve().parents[1]
    root = Path(args.root).absolute()
    if (os.geteuid() != 0 or os.environ.get('SHOAL_EPHEMERAL_BUILDER') != 'yes' or not Path('/.dockerenv').is_file() or
            project != Path('/work') or root not in (Path('/'), project / 'build/archiso-work/x86_64/airootfs') or root.is_symlink()):
        raise ValueError('Only the disposable builder or its exact generated image root is supported')
    report = Path(args.report).absolute()
    if not report.is_relative_to(project / 'build/reports') or report.is_symlink():
        raise ValueError('Use this builder report tree')
    observations, failures = [], []
    for filename in targets(root):
        result = command(root, ['/usr/bin/ldd', filename])
        missing = missing_libraries(result.stdout + '\n' + result.stderr)
        observations.append({'file': filename, 'exitCode': result.returncode, 'missing': missing,
                             'stdout': result.stdout, 'stderr': result.stderr})
        if result.returncode != 0 or missing:
            failures.append(filename)
    version = command(root, ['/usr/bin/calamares', '--version'])
    document = {'schemaVersion': 1, 'root': str(root), 'elf': observations, 'versionExitCode': version.returncode,
                'versionOutput': version.stdout, 'versionError': version.stderr,
                'linkagePassed': not failures and version.returncode == 0, 'installerUiQualified': False}
    report.parent.mkdir(parents=True, exist_ok=True)
    report.write_text(json.dumps(document, indent=2) + '\n')
    if failures or version.returncode != 0:
        raise ValueError('Installer runtime cannot load; inspect retained linkage report before any ISO acceptance')
    print('SHOAL_INSTALLER_LINKAGE_PASSED=' + str(len(observations)))


if __name__ == '__main__':
    main()
