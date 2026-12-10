#!/usr/bin/python3
"""Refresh only this installed Shoal machine's supported BLS kernel entries.

Called by pacman after supported kernel changes; never installs packages,
enrolls firmware keys or requests a reboot. Not an interrupted-write guarantee.
"""
import argparse
import hashlib
from importlib.machinery import SourceFileLoader
from importlib.util import module_from_spec, spec_from_loader
import json
import os
from pathlib import Path
import re
import stat
import subprocess

ENV = {'PATH': '/usr/bin', 'HOME': '/root', 'LC_ALL': 'C.UTF-8',
       'KERNEL_INSTALL_LAYOUT': 'bls', 'KERNEL_INSTALL_INITRD_GENERATOR': 'mkinitcpio'}
VERSION = re.compile(r'[0-9][A-Za-z0-9_.+\-]{0,99}\Z')
BASES = {'linux-cachyos', 'linux-cachyos-lts'}


def protected_directory(path):
    for parent in [*reversed(path.parents), path]:
        metadata = parent.lstat()
        if not stat.S_ISDIR(metadata.st_mode) or metadata.st_uid != 0 or metadata.st_mode & 0o022:
            raise ValueError('Unprotected kernel-maintenance parent')


def protected(path, maximum=65536):
    protected_directory(path.parent)
    metadata = path.lstat()
    if (not stat.S_ISREG(metadata.st_mode) or metadata.st_uid != 0 or metadata.st_mode & 0o022
            or not 0 < metadata.st_size <= maximum):
        raise ValueError('Unprotected or oversized kernel-maintenance input')
    return path


def valid_version(value):
    if not isinstance(value, str) or not VERSION.fullmatch(value) or '..' in value:
        raise ValueError('Unsafe kernel version')
    return value


def run(arguments):
    subprocess.run(arguments, check=True, timeout=900, env=ENV, cwd='/')


def kernel_command(action, version, image=None):
    if action not in ('add', 'remove'):
        raise ValueError('Unsupported native kernel operation')
    valid_version(version)
    # This installer mounts its ESP at /boot; it has no separate XBOOTLDR.
    # --boot-path would require the XBOOTLDR GPT type and reject this ESP.
    arguments = ['/usr/bin/kernel-install', '--esp-path=/boot',
                 '--entry-token=machine-id', '--entry-type=type1', action, version]
    if image is not None:
        arguments.append(image)
    return arguments


def installer():
    filename = protected(Path('/usr/lib/shoal-installer/finalize'), 1024 * 1024)
    loader = SourceFileLoader('shoal_installed_boot_validation', str(filename))
    module = module_from_spec(spec_from_loader(loader.name, loader))
    loader.exec_module(module)
    return module


def validate_entry(validator, boot, machine, version, command_line, expected_digest=None):
    valid_version(version)
    entry = protected(boot / 'loader/entries' / (machine + '-' + version + '.conf'))
    kernel, initrds = validator.boot_entry_references(entry.read_text(), command_line)
    prefix = '/' + machine + '/' + version + '/'
    if kernel != prefix + 'linux' or initrds != [prefix + 'initrd']:
        raise ValueError('Unsupported owned BLS entry; refusing maintenance')
    directory = boot / machine / version
    if {child.name for child in directory.iterdir()} != {'linux', 'initrd'}:
        raise ValueError('Unexpected owned boot payload; refusing cleanup')
    image = protected(directory / 'linux', 100 * 1024 * 1024)
    protected(directory / 'initrd', 512 * 1024 * 1024)
    if expected_digest is not None:
        with image.open('rb') as stream:
            if hashlib.file_digest(stream, 'sha256').hexdigest() != expected_digest:
                raise ValueError('BLS kernel differs from the installed package')


def maintain(kernels, stale, install, verify):
    if set(kernels) != BASES or len({item[0] for item in kernels.values()}) != 2:
        raise ValueError('Both distinct supported kernel packages are required')
    current = {valid_version(item[0]) for item in kernels.values()}
    if len(stale) > 16 or any(valid_version(value) in current for value in stale):
        raise ValueError('Unsafe stale-kernel cleanup request')
    for version, filename in kernels.values():
        install('add', version, filename)
    # Never remove an older entry before both new payloads have been validated.
    verify()
    for version in sorted(stale):
        install('remove', version, None)
    verify()


def main(check_only=False):
    if os.geteuid() != 0:
        raise ValueError('Kernel maintenance requires normal root authorization')
    receipt = Path('/var/lib/shoal-system/installation.json')
    if Path('/run/archiso').exists() or not receipt.exists():
        print('Shoal kernel maintenance: no installed target; skipped')
        return
    document = json.loads(protected(receipt, 1024 * 1024).read_text())
    if document.get('installer') != 'shoal-offline-calamares' or document.get('bootPayloads') != 'verified':
        raise ValueError('A completed supported Shoal installation is required')
    validator = installer()
    boot = Path('/boot')
    protected_directory(boot / 'loader/entries')
    validator.require_boot_mount(boot.stat().st_dev, Path('/proc/self/mountinfo').read_text())
    machine = protected(Path('/etc/machine-id')).read_text().strip()
    if not re.fullmatch(r'[0-9a-f]{32}', machine):
        raise ValueError('Invalid installed machine identity')
    command_line = protected(Path('/etc/kernel/cmdline')).read_text()
    roots = {value for value in command_line.split() if value.startswith('root=')}
    flags = {value for value in command_line.split() if value.startswith('rootflags=')}
    if '\x00' in command_line or len(roots) != 1 or len(flags) > 1:
        raise ValueError('Missing or conflicting installed kernel root options')
    modules = Path('/usr/lib/modules')
    protected_directory(modules)
    directories = list(modules.iterdir())
    if len(directories) > 128:
        raise ValueError('Too many installed module directories')
    kernels = {}
    for directory in directories:
        base = directory / 'pkgbase'
        if not base.exists():
            continue
        name = protected(base).read_text().strip()
        if name not in BASES:
            continue
        version = valid_version(directory.name)
        image = protected(directory / 'vmlinuz', 100 * 1024 * 1024)
        if name in kernels:
            raise ValueError('Ambiguous supported kernel versions')
        kernels[name] = (version, str(image))
    entries = list((boot / 'loader/entries').glob('*.conf'))
    if len(entries) > 32:
        raise ValueError('Too many boot entries')
    current = {item[0] for item in kernels.values()}
    stale = set()
    for entry in entries:
        match = re.fullmatch(re.escape(machine) + r'-(.+)\.conf', entry.name)
        if not match:
            continue  # Never remove another machine's or a custom entry.
        version = valid_version(match[1])
        if version not in current:
            validate_entry(validator, boot, machine, version, command_line)
            stale.add(version)

    def install(action, version, image):
        run(kernel_command(action, version, image))

    def verify():
        for version, filename in kernels.values():
            with Path(filename).open('rb') as stream:
                digest = hashlib.file_digest(stream, 'sha256').hexdigest()
            validate_entry(validator, boot, machine, version, command_line, digest)

    if check_only:
        if set(kernels) != BASES or stale or len(current) != 2:
            raise ValueError('Installed kernel boot entries need maintenance')
        verify()
    else:
        maintain(kernels, stale, install, verify)
    print('SHOAL_KERNEL_MAINTENANCE_PASSED=' + json.dumps({'kernels': sorted(current),
          'removedStaleOwnedEntries': sorted(stale), 'firmwareKeys': 'unchanged', 'reboot': 'not-requested'}))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true', help='Validate current entries without changes')
    args = parser.parse_args()
    try:
        main(args.check)
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        raise SystemExit('Shoal kernel maintenance failed; do not reboot until repaired: ' + str(error))
