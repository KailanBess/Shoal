#!/usr/bin/python3
"""Observe a PID-owned XWayland app window in the private installed lab only."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time
import uuid

TITLES = {'aquarium': 'Aquarium — Home', 'fishbowl': 'FishBowl',
          'fileorganizer': 'File Organizer', 'deviceinventory': 'Device Inventory',
          'workspacelauncher': 'Workspace Launcher', 'fishnet': 'FishNet — Home', 'fishtank': 'FishTank'}
PROFILES = {'aquarium': 'AquariumLinux', 'fishbowl': 'FishBowl',
            'fileorganizer': 'AquariumFileOrganizer', 'deviceinventory': 'AquariumDeviceInventory',
            'workspacelauncher': 'AquariumWorkspaceLauncher', 'fishnet': 'FishNet', 'fishtank': 'FishTankLinux'}


def xprop(*arguments):
    result = subprocess.run(['/usr/bin/xprop', *arguments], capture_output=True, text=True, timeout=3)
    if result.returncode != 0 or len(result.stdout) > 65536:
        raise ValueError('XWayland property observation failed')
    return result.stdout


def owned_window(pid, expected):
    listing = xprop('-root', '_NET_CLIENT_LIST')
    windows = re.findall(r'0x[0-9a-fA-F]+', listing)
    if len(windows) > 128:
        raise ValueError('Unexpected window-list size')
    for window in windows:
        try:
            properties = xprop('-id', window, '_NET_WM_PID', '_NET_WM_NAME')
        except (ValueError, subprocess.TimeoutExpired):
            continue
        owner = re.search(r'^_NET_WM_PID[^=]*=\s*(\d+)\s*$', properties, re.MULTILINE)
        title = re.search(r'^_NET_WM_NAME[^=]*=\s*(".*")\s*$', properties, re.MULTILINE)
        if owner and int(owner[1]) == pid and title and json.loads(title[1]) == expected:
            return window
    return None


def fixture_uid():
    import pwd
    account = pwd.getpwnam('shoal')
    if not 1000 <= account.pw_uid < 65534 or account.pw_dir != '/home/shoal':
        raise ValueError('Expected the generated normal-user account and home')
    return account.pw_uid


def main():
    if len(sys.argv) != 2 or sys.argv[1] not in TITLES or os.getuid() != fixture_uid() or not os.environ.get('DISPLAY'):
        raise ValueError('Only the generated installed-lab user/session may launch this fixture')
    if Path('/sys/block/vda/serial').read_text().strip() not in ('SHOAL_LAB_ONLY', 'SHOAL_CALAMARES_LAB') or Path('/run/archiso/bootmnt').exists():
        raise ValueError('Only the private installed QCOW2 lab is supported')
    app = sys.argv[1]
    root = Path('/home/shoal/.local/share/shoal-lab')
    if root.is_symlink() or not root.is_dir() or root.stat().st_uid != os.getuid():
        raise ValueError('Unowned fixture record directory')
    record = {'app': app, 'uid': os.getuid(), 'bootId': Path('/proc/sys/kernel/random/boot_id').read_text().strip(), 'state': 'starting'}
    destination = root / ('app-' + app + '.json')
    def save():
        temporary = root / ('.app-' + uuid.uuid4().hex)
        descriptor = os.open(temporary, os.O_CREAT | os.O_EXCL | os.O_WRONLY | os.O_NOFOLLOW, 0o600)
        with os.fdopen(descriptor, 'w') as target:
            json.dump(record, target)
        os.replace(temporary, destination)
    log_path = root / ('app-' + app + '.log')
    descriptor = os.open(log_path, os.O_CREAT | os.O_TRUNC | os.O_WRONLY | os.O_NOFOLLOW, 0o600)
    with os.fdopen(descriptor, 'wb') as log:
        process = subprocess.Popen(['/usr/bin/' + app], stdout=log, stderr=subprocess.STDOUT, close_fds=True)
        record['pid'] = process.pid
        record['startTicks'] = Path('/proc', str(process.pid), 'stat').read_text().rsplit(') ', 1)[1].split()[19]
        save()
        try:
            deadline = time.monotonic() + 40
            while process.poll() is None and time.monotonic() < deadline:
                window = owned_window(process.pid, TITLES[app])
                if window:
                    profile = root.parent / PROFILES[app]
                    if profile.is_symlink() or not profile.is_dir() or profile.stat().st_uid != os.getuid() or not os.access(profile, os.W_OK):
                        raise RuntimeError('Expected user-owned writable application profile is unavailable')
                    record.update(state='window-observed', title=TITLES[app], windowId=window,
                                  profile=PROFILES[app], profileWritable=True)
                    save()
                    return process.wait()
                time.sleep(.3)
            raise RuntimeError('Expected PID-owned native window did not appear')
        except Exception as error:
            record.update(state='failed', error=str(error))
            save()
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=5)
            raise


if __name__ == '__main__':
    raise SystemExit(main())
