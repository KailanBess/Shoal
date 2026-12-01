#!/usr/bin/python3
"""Verify retained signed public input through the installed persistent truststore.

Acceptance-only, networkless: libalpm loads packages with Required signatures
against a temporary empty database. No installation or production-policy change.
"""
import ctypes
import ctypes.util
import hashlib
import json
import os
from pathlib import Path
import shutil
import stat
import subprocess
import tempfile


def main():
    if os.geteuid() != 0 or Path('/sys/block/vda/serial').read_text().strip() != 'SHOAL_CALAMARES_LAB' or Path('/run/archiso/bootmnt').exists():
        raise ValueError('Only the actual disposable Calamares-installed target is supported')
    directory = Path(__file__).resolve().parent
    contract = json.loads((directory / 'signed-input.json').read_text())
    for leaf, size, expected in ((contract['file'], contract['bytes'], contract['sha256']),
                                 (contract['signatureFile'], contract['signatureBytes'], contract['signatureSha256'])):
        if '/' in leaf or '\\' in leaf or leaf in ('.','..'):
            raise ValueError('Invalid retained input path')
        path = directory / leaf
        value = path.lstat()
        if not stat.S_ISREG(value.st_mode) or value.st_size != size or hashlib.sha256(path.read_bytes()).hexdigest() != expected:
            raise ValueError('Retained signed-input checksum mismatch')
    keyring = Path('/etc/pacman.d/gnupg')
    value = keyring.lstat()
    if not stat.S_ISDIR(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o077 or os.path.ismount(keyring):
        raise ValueError('Persistent root-owned private keyring required')
    failed = True
    try:
        verify_inputs(directory, contract, keyring)
        failed = False
    finally:
        try:
            cleanup = subprocess.run(['/usr/bin/gpgconf', '--homedir', str(keyring), '--kill', 'all'],
                                     capture_output=True, text=True, timeout=30)
            if cleanup.returncode != 0 and not failed:
                raise ValueError('Cannot stop target-scoped verification daemons')
        except (OSError, subprocess.SubprocessError):
            if not failed:
                raise


def verify_inputs(directory, contract, keyring):
    package = directory / contract['file']
    signature = directory / contract['signatureFile']
    verification = ['/usr/bin/gpg', '--no-options', '--batch',
                               '--homedir', str(keyring), '--no-auto-key-retrieve', '--no-auto-check-trustdb',
                               '--status-fd', '1', '--verify']
    verified = subprocess.run([*verification, str(signature), str(package)],
                              capture_output=True, text=True, timeout=30)
    statuses = [line.split() for line in verified.stdout.splitlines() if line.startswith('[GNUPG:] ')]
    fingerprints = [line[2] for line in statuses if len(line) > 2 and line[1] == 'VALIDSIG']
    trusted = any(line[1] in ('TRUST_FULLY','TRUST_ULTIMATE') for line in statuses if len(line)>1)
    print('SHOAL_CALAMARES_GPG_PUBLIC_STATUS=' + json.dumps({'returnCode': verified.returncode,
          'validFingerprints': fingerprints, 'statuses': [line[1] for line in statuses if len(line)>1]}), flush=True)
    if verified.returncode != 0 or contract['expectedSignerFingerprint'] not in fingerprints or not trusted:
        raise ValueError('Installed keyring did not fully trust the exact retained signature')
    library = ctypes.util.find_library('alpm')
    if not library:
        raise ValueError('Installed libalpm missing')
    alpm = ctypes.CDLL(library)
    pointer = ctypes.c_void_p
    alpm.alpm_initialize.argtypes = [ctypes.c_char_p, ctypes.c_char_p, ctypes.POINTER(ctypes.c_int)]
    alpm.alpm_initialize.restype = pointer
    alpm.alpm_option_set_gpgdir.argtypes = [pointer, ctypes.c_char_p]
    alpm.alpm_option_set_gpgdir.restype = ctypes.c_int
    alpm.alpm_pkg_load.argtypes = [pointer, ctypes.c_char_p, ctypes.c_int, ctypes.c_int, ctypes.POINTER(pointer)]
    alpm.alpm_pkg_load.restype = ctypes.c_int
    alpm.alpm_errno.argtypes = [pointer]
    alpm.alpm_errno.restype = ctypes.c_int
    alpm.alpm_strerror.argtypes = [ctypes.c_int]
    alpm.alpm_strerror.restype = ctypes.c_char_p
    alpm.alpm_pkg_free.argtypes = [pointer]
    alpm.alpm_release.argtypes = [pointer]
    # ALPM_SIG_PACKAGE = (1 << 0); optional/marginal/unknown-trust bits stay OFF.
    required_package_signature = 1
    with tempfile.TemporaryDirectory(prefix='signed-input-', dir='/var/lib/shoal-calamares-check') as temporary:
        root = Path(temporary)
        database = root / 'db'
        database.mkdir(mode=0o700)
        error = ctypes.c_int()
        handle = alpm.alpm_initialize(b'/', os.fsencode(database), ctypes.byref(error))
        if not handle:
            raise ValueError('Cannot initialize isolated libalpm acceptance database')
        try:
            if alpm.alpm_option_set_gpgdir(handle, os.fsencode(keyring)) != 0:
                raise ValueError('Cannot select persistent installed truststore')
            def load(path):
                value = pointer()
                result = alpm.alpm_pkg_load(handle, os.fsencode(path), 1, required_package_signature, ctypes.byref(value))
                if value:
                    alpm.alpm_pkg_free(value)
                error = alpm.alpm_errno(handle)
                message = (alpm.alpm_strerror(error) or b'').decode(errors='replace')[:256]
                return result, error, message
            result, error, message = load(package)
            print('SHOAL_CALAMARES_ALPM_SIGNED_POSITIVE=' + json.dumps({'result': result, 'errno': error, 'message': message}), flush=True)
            if result != 0:
                raise ValueError('libalpm Required-signature positive failed')
            altered = root / package.name
            # A valid empty Zstandard skippable frame preserves archive decoding
            # while changing the signed bytes: a parse failure cannot qualify it.
            payload = package.read_bytes() + bytes.fromhex('502a4d1800000000')
            altered.write_bytes(payload)
            shutil.copyfile(signature, root / (package.name + '.sig'))
            negative = subprocess.run([*verification, str(signature), str(altered)],
                                      capture_output=True, text=True, timeout=30)
            if negative.returncode == 0 or '[GNUPG:] BADSIG ' not in negative.stdout:
                raise ValueError('Tampered fixture did not produce actual bad-signature evidence')
            result, error, message = load(altered)
            print('SHOAL_CALAMARES_ALPM_TAMPER_NEGATIVE=' + json.dumps({'result': result, 'errno': error, 'message': message}))
            if result == 0 or not any(term in message.lower() for term in ('signature','pgp')):
                raise ValueError('libalpm did not reject the tampered input specifically for its signature')
            # A valid package lacking its detached signature must also fail
            # under this handle's Required policy; no system conf is rewritten.
            (root / (package.name + '.sig')).unlink()
            altered.write_bytes(package.read_bytes())
            result, error, message = load(altered)
            print('SHOAL_CALAMARES_ALPM_UNSIGNED_NEGATIVE=' + json.dumps({'result': result, 'errno': error, 'message': message}))
            if result == 0 or not any(term in message.lower() for term in ('signature','pgp')):
                raise ValueError('libalpm did not reject the unsigned input specifically for its missing signature')
        finally:
            alpm.alpm_release(handle)
    print('SHOAL_CALAMARES_PERSISTENT_SIGNED_TRUST_PASSED=' + contract['expectedSignerFingerprint'])


if __name__ == '__main__':
    main()
