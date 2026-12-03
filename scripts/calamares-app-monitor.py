#!/usr/bin/python3
"""Acceptance-only root observer of normal-user app windows; never launches apps."""
import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import time

APPS = ('deviceinventory', 'aquarium', 'fileorganizer', 'workspacelauncher', 'fishnet', 'fishtank', 'fishbowl')


def require_completed_installation(document, version):
    expected = {'schemaVersion': 1, 'version': version,
                'installer': 'shoal-offline-calamares', 'bootPayloads': 'verified',
                'persistentKeyring': 'initialized-from-packaged-public-seeds'}
    if not isinstance(document, dict) or any(document.get(key) != value for key, value in expected.items()):
        raise ValueError('Native installer did not record successful finalization')


def read_completed_installation():
    path = Path('/var/lib/shoal-system/installation.json')
    metadata = path.lstat()
    if not stat.S_ISREG(metadata.st_mode) or metadata.st_uid != 0 or metadata.st_mode & 0o077 or not 0 < metadata.st_size <= 65536:
        raise ValueError('Expected the private root-owned installer completion receipt')
    document = json.loads(path.read_text())
    require_completed_installation(document, json.loads(Path('/etc/shoal-release').read_text())['version'])
    return document['version']


def fixture_uid():
    import pwd
    account = pwd.getpwnam('shoal')
    if not 1000 <= account.pw_uid < 65534 or account.pw_dir != '/home/shoal':
        raise ValueError('Expected the generated normal-user account and home')
    return account.pw_uid


def session_properties(session):
    properties = subprocess.run(['/usr/bin/loginctl', 'show-session', session,
                                 '--all', '--property=User', '--property=Type', '--property=VTNr'],
                                capture_output=True, text=True, check=True, timeout=10).stdout
    values = dict(line.split('=', 1) for line in properties.splitlines() if '=' in line)
    if not {'User', 'Type', 'VTNr'} <= values.keys():
        raise ValueError('loginctl omitted required session properties')
    return values


def main():
    if len(sys.argv) != 2 or sys.argv[1] not in ('first', 'reboot', 'online-reboot', 'native-restored') or os.geteuid() != 0:
        raise ValueError('Expected disposable installed root observer phase')
    if Path('/sys/block/vda/serial').read_text().strip() != 'SHOAL_CALAMARES_LAB' or Path('/run/archiso/bootmnt').exists():
        raise ValueError('Only the new Calamares fixture disk is supported')
    version = read_completed_installation()
    with open('/dev/ttyS0', 'w') as console:
        console.write('SHOAL_CALAMARES_INSTALLATION_RECEIPT_PASSED=' + version + '\n')
    boot = Path('/proc/sys/kernel/random/boot_id').read_text().strip()
    root = Path('/home/shoal/.local/share/shoal-lab')
    sessions = subprocess.run(['/usr/bin/loginctl', 'list-sessions', '--no-legend', '--no-pager'], capture_output=True, text=True, check=True, timeout=10).stdout
    expected_uid = fixture_uid()
    graphical = []
    observations = []
    for line in sessions.splitlines():
        session = line.split()[0]
        if not session.isalnum():
            continue
        values = session_properties(session)
        observations.append({'session': session, **values})
        if values.get('User') == str(expected_uid) and values.get('Type') in ('wayland','x11'):
            graphical.append(int(values['VTNr']))
    with open('/dev/ttyS0', 'w') as console:
        console.write('SHOAL_CALAMARES_SESSION_OBSERVATIONS=' + json.dumps({'expectedUid': expected_uid, 'sessions': observations}) + '\n')
    if len(graphical) != 1 or not 1 <= graphical[0] <= 12:
        raise ValueError('Expected one actual generated-user graphical session')
    applications = APPS if sys.argv[1] in ('first', 'online-reboot', 'native-restored') else APPS[:1]
    with open('/dev/ttyS0', 'w', buffering=1) as console:
        console.write('SHOAL_CALAMARES_GUI_VT=' + str(graphical[0]) + '\n')
        records = []
        for app in applications:
            path = root / ('app-' + app + '.json')
            deadline = time.monotonic() + 120
            while time.monotonic() < deadline:
                if path.exists():
                    value = path.lstat()
                    if not stat.S_ISREG(value.st_mode) or value.st_uid != expected_uid or value.st_size > 8192:
                        raise ValueError('Unowned application observation')
                    record = json.loads(path.read_text())
                    if record.get('bootId') == boot:
                        if record.get('state') == 'failed':
                            raise RuntimeError(record)
                        if record.get('state') == 'window-observed':
                            break
                time.sleep(.2)
            else:
                raise TimeoutError('Expected actual application window: ' + app)
            if record['app'] != app or record['uid'] != expected_uid or type(record['pid']) is not int or record['pid'] <= 1 or record['profileWritable'] is not True:
                raise ValueError('Invalid application observation')
            process = Path('/proc', str(record['pid']))
            if process.stat().st_uid != expected_uid or process.joinpath('stat').read_text().rsplit(') ',1)[1].split()[19] != record['startTicks']:
                raise ValueError('Application process identity changed')
            profile = root.parent / record['profile']
            if '/' in record['profile'] or record['profile'] in ('.','..') or profile.is_symlink() or not profile.is_dir() or profile.stat().st_uid != expected_uid:
                raise ValueError('Application profile ownership mismatch')
            records.append(record)
            console.write('SHOAL_CALAMARES_APP_WINDOW=' + json.dumps(record, ensure_ascii=True) + '\n')
            console.write('SHOAL_CALAMARES_APP_READY=' + app + '\n')
        receipt = Path('/var/lib/shoal-calamares-check/owned-windows-' + sys.argv[1] + '.json')
        with receipt.open('x') as stream:
            json.dump({'bootId': boot, 'applications': records}, stream)
        console.write('SHOAL_CALAMARES_OWNED_WINDOWS_PASSED=' + sys.argv[1] + '\n')


if __name__ == '__main__':
    try:
        main()
    except Exception:
        with open('/dev/ttyS0', 'w') as console:
            console.write('SHOAL_CALAMARES_CHECK_FAILED owned-window-observer\n')
        raise
