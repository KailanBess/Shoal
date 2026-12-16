#!/usr/bin/python3
"""Fixed offline-installer target hooks; refuses the running system's root."""
import argparse
import grp
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import pwd
import re
import stat
import subprocess
import uuid


def require_target(root, init_root):
    if root == init_root:
        raise ValueError("Installer hook refuses the running system root")


def require_target_layout(mountinfo):
    """Validate kernel-observed target mounts before mutation or a success receipt."""
    mounts = []
    for line in mountinfo.splitlines():
        fields = line.split()
        if '-' not in fields or len(fields) < 10:
            raise ValueError('Malformed installer target mount observation')
        separator = fields.index('-')
        if separator < 6 or len(fields) < separator + 4:
            raise ValueError('Malformed installer target mount observation')
        mounts.append({'target': fields[4], 'root': fields[3], 'options': fields[5].split(','),
                       'fstype': fields[separator + 1], 'source': fields[separator + 2]})

    def exact(target):
        selected = [item for item in mounts if item['target'] == target]
        if len(selected) != 1:
            raise ValueError('Expected one explicit installer target mount: ' + target)
        return selected[0]

    root, home, boot = (exact(name) for name in ('/', '/home', '/boot'))
    if (root['fstype'] != 'btrfs' or not re.fullmatch(r'/@[A-Za-z0-9_-]{0,47}', root['root']) or
            root['root'] in ('/@home', '/@shoal-recovery')):
        raise ValueError('Installation requires a named Btrfs root subvolume')
    if home['fstype'] != 'btrfs' or home['root'] != '/@home' or home['source'] != root['source']:
        raise ValueError('Installation requires separate top-level Btrfs @home on the root filesystem')
    if boot['fstype'] != 'vfat' or boot['root'] != '/' or boot['source'] == root['source']:
        raise ValueError('Installation requires a separately mounted FAT EFI /boot')
    for item in (root, home, boot):
        if ('rw' not in item['options'] or not re.fullmatch(r'/dev/[A-Za-z0-9_./+-]+', item['source']) or
                '..' in item['source'].split('/')):
            raise ValueError('Installer target mounts must be writable local filesystems')
    for path in ('/usr', '/etc', '/var/lib/pacman'):
        covering = [item for item in mounts if item['target'] == '/' or
                    path == item['target'] or path.startswith(item['target'].rstrip('/') + '/')]
        if max(covering, key=lambda item: len(item['target'])) is not root:
            raise ValueError('Installed programs, configuration and package database must belong to the root snapshot')
    return {'rootSubvolume': root['root'][1:], 'homeSubvolume': '@home', 'efiMount': '/boot'}


def read_target_mountinfo():
    with Path('/proc/self/mountinfo').open() as stream:
        text = stream.read(4 * 1024**2 + 1)
    if len(text) > 4 * 1024**2:
        raise ValueError('Oversized installer mount observation')
    return text


def validate_target_layout():
    return require_target_layout(read_target_mountinfo())


def require_persistent_layout(fstab, command_line, layout, root_uuid, boot_uuid):
    """Require the next boot to select the same named subvolumes and ESP."""
    if (len(fstab) > 1024**2 or len(command_line) > 65536 or
            '\x00' in fstab or '\x00' in command_line or
            not re.fullmatch(r'[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}', root_uuid) or
            not re.fullmatch(r'[0-9a-fA-F]{4}-[0-9a-fA-F]{4}', boot_uuid)):
        raise ValueError('Invalid persistent filesystem observation')
    entries = []
    for line in fstab.splitlines():
        fields = line.split('#', 1)[0].split()
        if not fields:
            continue
        if len(fields) != 6:
            raise ValueError('Malformed installed fstab')
        entries.append(fields)

    def entry(target, filesystem, uuid):
        selected = [item for item in entries if item[1] == target]
        if len(selected) != 1:
            raise ValueError('Missing or duplicate persistent mount: ' + target)
        item = selected[0]
        options = item[3].split(',')
        if (item[0].lower() != 'uuid=' + uuid.lower() or item[2] != filesystem or
                any(value in options for value in ('ro', 'noauto', 'nofail'))):
            raise ValueError('Persistent mount differs from installed target: ' + target)
        return options

    def subvolume(options, expected):
        selected = [value.split('=', 1)[1] for value in options if value.startswith('subvol=')]
        if (len(selected) != 1 or selected[0] not in (expected, '/' + expected) or
                any(value.startswith('subvolid=') for value in options)):
            raise ValueError('Persistent Btrfs mount must select the installed named subvolume')

    subvolume(entry('/', 'btrfs', root_uuid), layout['rootSubvolume'])
    subvolume(entry('/home', 'btrfs', root_uuid), layout['homeSubvolume'])
    entry('/boot', 'vfat', boot_uuid)
    tokens = command_line.split()
    roots = {value for value in tokens if value.startswith('root=')}
    flags = {value for value in tokens if value.startswith('rootflags=')}
    if (len(roots) != 1 or next(iter(roots)).lower() != 'root=uuid=' + root_uuid.lower() or
            len(flags) != 1):
        raise ValueError('Kernel command line must select the installed root UUID and subvolume')
    subvolume(next(iter(flags)).split('=', 1)[1].split(','), layout['rootSubvolume'])


def mounted_uuid(target):
    return subprocess.run(['/usr/bin/findmnt', '--noheadings', '--output', 'UUID', '--mountpoint', target],
                          check=True, capture_output=True, text=True, timeout=30).stdout.strip()


def protected_parent(path):
    if not path.is_absolute() or ".." in path.parts:
        raise ValueError("Expected an absolute installer target path")
    current = Path("/")
    for part in path.parent.parts[1:]:
        current /= part
        if not current.exists() and not current.is_symlink():
            current.mkdir(mode=0o755)
        value = current.lstat()
        if not stat.S_ISDIR(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o022:
            raise ValueError("Unsafe installer target parent")


def write_target(name, text, mode=0o644):
    path = Path(name)
    protected_parent(path)
    if path.is_symlink():
        raise ValueError("Linked installer target file")
    temporary = path.with_name(path.name + ".shoal-" + uuid.uuid4().hex)
    descriptor = os.open(temporary, os.O_CREAT | os.O_EXCL | os.O_WRONLY | os.O_NOFOLLOW, mode)
    options = {"encoding": "utf-8"} if isinstance(text, str) else {}
    with os.fdopen(descriptor, "w" if isinstance(text, str) else "wb", **options) as stream:
        stream.write(text)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, path)


def drop(name):
    path = Path(name)
    if path.exists() or path.is_symlink():
        protected_parent(path)
        if path.is_dir() and not path.is_symlink():
            raise ValueError("Unexpected directory at live-only file path")
        path.unlink()


def require_persistent_keyring(path, mountinfo):
    # A live tmpfs/bind mount must never receive an installed machine's keys.
    # The fixed path has no escaped characters in /proc/self/mountinfo.
    if any(len(fields := line.split()) >= 6 and fields[4] == str(path)
           for line in mountinfo.splitlines()):
        raise ValueError("Installer keyring must use persistent target storage")
    if path.is_symlink():
        raise ValueError("Linked installer keyring")
    if path.exists():
        value = path.lstat()
        if not stat.S_ISDIR(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o022:
            raise ValueError("Unprotected installer keyring")
        # Check metadata only; private key contents are never copied or logged.
        for child in path.iterdir():
            if child.is_symlink() or child.lstat().st_uid != 0:
                raise ValueError("Linked or unowned installer keyring entry")


def initialize_keyring_commands():
    directory = "/etc/pacman.d/gnupg"
    environment = {"PATH": "/usr/bin", "HOME": "/root", "LC_ALL": "C.UTF-8"}
    completed = False
    try:
        # --init generates a unique local key inside this installed target.
        # --populate imports/local-signs packaged public seeds without a network.
        subprocess.run(["/usr/bin/pacman-key", "--gpgdir", directory, "--init"],
                       check=True, timeout=180, env=environment)
        subprocess.run(["/usr/bin/pacman-key", "--gpgdir", directory, "--populate", "archlinux", "cachyos"],
                       check=True, timeout=180, env=environment)
        completed = True
    finally:
        # Restrict daemon cleanup to this target homedir. A cleanup failure must
        # not replace the original initialization/population error.
        try:
            subprocess.run(["/usr/bin/gpgconf", "--homedir", directory, "--kill", "all"],
                           check=True, timeout=30, env=environment)
        except (OSError, subprocess.SubprocessError):
            if completed:
                raise


def populate_persistent_keyring():
    path = Path("/etc/pacman.d/gnupg")
    protected_parent(path)
    require_persistent_keyring(path, Path("/proc/self/mountinfo").read_text())
    for vendor in ("archlinux", "cachyos"):
        for suffix in (".gpg", "-trusted", "-revoked"):
            seed = Path("/usr/share/pacman/keyrings") / (vendor + suffix)
            protected_parent(seed)
            value = seed.lstat()
            if (not stat.S_ISREG(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o022
                    or value.st_size > 8 * 1024 * 1024 or (suffix != "-revoked" and value.st_size == 0)):
                raise ValueError("Missing or unprotected packaged public keyring seed")
    path.mkdir(mode=0o700, exist_ok=True)
    path.chmod(0o700)
    initialize_keyring_commands()


def boot_entry_references(text, command_line):
    directives = []
    for line in text.splitlines():
        if not line.strip() or line.lstrip().startswith('#'):
            continue
        match = re.fullmatch(r'\s*([a-z][a-z0-9-]*)\s+(.+?)\s*', line)
        if not match:
            raise ValueError('Unrecognized generated boot entry')
        directives.append(match.groups())
    kernels = [value for key, value in directives if key == 'linux']
    initrds = [value for key, value in directives if key == 'initrd']
    options = [value.split() for key, value in directives if key == 'options']
    expected = command_line.split()
    # Calamares can append the same root/Btrfs options for each kernel. The
    # command line and earlier entry can therefore have different duplicate
    # counts. Require one distinct root target, preserving every parameter;
    # conflicting root targets must still fail.
    roots = {value for value in expected if value.startswith('root=')}
    root_flags = {value for value in expected if value.startswith('rootflags=')}
    if len(roots) != 1 or len(kernels) != 1 or not initrds or len(options) != 1 or any(key == 'efi' for key, _ in directives):
        raise ValueError('Generated plain-kernel boot entry is incomplete')
    if any(value not in options[0] for value in expected) or {value for value in options[0] if value.startswith('root=')} != roots:
        raise ValueError('Boot entry lost the installer-generated kernel parameters')
    if len(root_flags) > 1 or {value for value in options[0] if value.startswith('rootflags=')} != root_flags:
        raise ValueError('Boot entry has conflicting installer-generated root flags')
    for value in [*kernels, *initrds]:
        if not re.fullmatch(r'/[A-Za-z0-9_./+-]{1,512}', value) or any(part in ('', '.', '..') for part in value[1:].split('/')):
            raise ValueError('Invalid boot payload reference')
    return kernels[0], initrds


def require_boot_mount(device, mountinfo):
    identifier = str(os.major(device)) + ':' + str(os.minor(device))
    for line in mountinfo.splitlines():
        fields = line.split()
        if len(fields) >= 10 and '-' in fields:
            separator = fields.index('-')
            if fields[2] == identifier and fields[3] == '/' and fields[4].endswith('/boot') and fields[separator + 1] == 'vfat':
                return
    raise ValueError('Installed /boot must be the mounted FAT EFI filesystem')


def boot_regular(path, maximum):
    for parent in reversed(path.parents):
        value = parent.lstat()
        if not stat.S_ISDIR(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o022:
            raise ValueError('Unprotected generated boot parent')
    value = path.lstat()
    if not stat.S_ISREG(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o022 or not 0 < value.st_size <= maximum:
        raise ValueError('Missing or invalid installed boot payload')
    return path


def boot_digest(path, maximum=100 * 1024 * 1024):
    with boot_regular(path, maximum).open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


def verify_installed_boot():
    # Read-only postcondition on the real target. A silently skipped native
    # bootloader step must fail installation before the completion page.
    boot = Path('/boot')
    require_boot_mount(boot.stat().st_dev, Path('/proc/self/mountinfo').read_text())
    source = Path('/usr/lib/systemd/boot/efi/systemd-bootx64.efi')
    signed = source.with_name(source.name + '.signed')
    if signed.exists() or signed.is_symlink():
        source = signed  # bootctl prefers the packaged signed payload, if any.
    expected = boot_digest(source, 32 * 1024 * 1024)
    for name in ('EFI/BOOT/BOOTX64.EFI', 'EFI/systemd/systemd-bootx64.efi'):
        if boot_digest(boot / name, 32 * 1024 * 1024) != expected:
            raise ValueError('Installed EFI loader does not match the packaged systemd loader')
    boot_regular(boot / 'loader/loader.conf', 65536)
    command_line = boot_regular(Path('/etc/kernel/cmdline'), 65536).read_text()
    if not command_line.strip() or '\x00' in command_line:
        raise ValueError('Missing generated kernel command line')
    require_persistent_layout(boot_regular(Path('/etc/fstab'), 1024**2).read_text(), command_line,
                              validate_target_layout(), mounted_uuid('/'), mounted_uuid('/boot'))
    kernels = {}
    for directory in Path('/usr/lib/modules').iterdir():
        base = directory / 'pkgbase'
        if base.is_file() and base.read_text().strip() in ('linux-cachyos', 'linux-cachyos-lts'):
            name = base.read_text().strip()
            if name in kernels:
                raise ValueError('Ambiguous installed kernel package versions')
            kernels[name] = boot_digest(directory / 'vmlinuz')
    if set(kernels) != {'linux-cachyos', 'linux-cachyos-lts'}:
        raise ValueError('Both supported packaged kernels are required')
    entries = sorted((boot / 'loader/entries').glob('*.conf'))
    if not 2 <= len(entries) <= 16:
        raise ValueError('Both installed kernel boot entries are required')
    seen = set()
    for entry in entries:
        text = boot_regular(entry, 65536).read_text()
        kernel, initrds = boot_entry_references(text, command_line)
        seen.add(boot_digest(boot / PurePosixPath(kernel).relative_to('/')))
        for initrd in initrds:
            boot_regular(boot / PurePosixPath(initrd).relative_to('/'), 512 * 1024 * 1024)
    if seen != set(kernels.values()):
        raise ValueError('Boot entries do not cover the exact installed kernel payloads')


def prepare():
    validate_target_layout()
    for name in (
        "/etc/mkinitcpio.conf.d/archiso.conf", "/etc/mkinitcpio.d/linux.preset",
        "/etc/systemd/system/etc-pacman.d-gnupg.mount",
        "/etc/systemd/system/multi-user.target.wants/pacman-init.service",
        "/etc/systemd/system/multi-user.target.wants/livecd-talk.service",
        "/etc/systemd/system/sound.target.wants/livecd-alsa-unmuter.service",
        "/etc/systemd/system/getty@tty1.service.d/autologin.conf",
        "/etc/systemd/system/systemd-time-wait-sync.service.d/override.conf",
        "/etc/systemd/journald.conf.d/volatile-storage.conf", "/etc/sudoers.d/g_wheel",
    ):
        drop(name)
    hidden = "[Desktop Entry]\nType=Application\nName=CachyOS Hello\nHidden=true\n"
    # This runs after package extraction and before user creation, avoiding both
    # package-install collisions and root writes through user-controlled homes.
    write_target("/etc/skel/.config/autostart/cachyos-hello.desktop", hidden)
    write_target("/etc/xdg/autostart/cachyos-hello.desktop", hidden)
    write_target("/etc/sudoers.d/10-shoal-wheel", "%wheel ALL=(ALL:ALL) ALL\n", 0o440)
    subprocess.run(["/usr/bin/visudo", "--check"], check=True)
    subprocess.run(["/usr/bin/usermod", "--lock", "root"], check=True)
    # Offline images include both supported kernel packages, whose presets refer
    # to /boot. Copy their package-owned kernel payloads before initcpio runs.
    for modules in Path("/usr/lib/modules").iterdir():
        base = modules / "pkgbase"
        kernel = modules / "vmlinuz"
        if base.is_file() and kernel.is_file():
            name = base.read_text().strip()
            if name in ("linux-cachyos", "linux-cachyos-lts"):
                if kernel.is_symlink() or not 0 < kernel.stat().st_size <= 100 * 1024 * 1024:
                    raise ValueError("Invalid packaged kernel payload")
                write_target("/boot/vmlinuz-" + name, kernel.read_bytes())


def finish(info):
    validate_target_layout()
    entries = pwd.getpwall()
    if any(entry.pw_name == "liveuser" for entry in entries):
        raise ValueError("Live account survived installation")
    users = [entry for entry in entries if 1000 <= entry.pw_uid < 60000 and entry.pw_shell not in ("/usr/bin/nologin", "/bin/false")]
    if not users:
        raise ValueError("No installed user was created")
    shadows = dict((line.split(":", 2)[0], line.split(":", 2)[1]) for line in Path("/etc/shadow").read_text().splitlines() if ":" in line)
    if any(not shadows.get(name) for name in ["root", *[user.pw_name for user in users]]):
        raise ValueError("Installed accounts must not retain empty passwords")
    administrators = grp.getgrnam("wheel")
    if not any((user.pw_gid == administrators.gr_gid or user.pw_name in administrators.gr_mem)
               and shadows[user.pw_name][0] not in "!*" for user in users):
        raise ValueError("No authenticated installed administrator was created")
    packages = json.loads(Path("/usr/share/shoal-installer/required-packages.json").read_text())["packages"]
    if not isinstance(packages, list) or len(packages) != 9 or any(not isinstance(value, str) or not re.fullmatch(r"[a-z][a-z0-9-]{0,63}", value) for value in packages) or len(set(packages)) != 9:
        raise ValueError("Invalid required package inventory")
    observed = subprocess.run(["/usr/bin/pacman", "--config", "/etc/aquarium/pacman-query.conf", "--query", *packages],
                              check=True, capture_output=True, text=True, timeout=30).stdout
    subprocess.run(["/usr/bin/pacman", "--config", "/etc/aquarium/pacman-query.conf", "--query", "--check", *packages], check=True, timeout=60)
    prepare()
    # The live keyring is ephemeral and was deliberately not included in the
    # SquashFS. Populate a persistent, machine-local ring before installation
    # can report success. This also preserves normal pacman signature policy.
    populate_persistent_keyring()
    for name in ("/etc/plasmalogin.conf", "/etc/plasmalogin.conf.d/autologin.conf"):
        path = Path(name)
        if path.is_file() and re.search(r"^User\s*=\s*liveuser\s*$", path.read_text(), re.MULTILINE):
            write_target(name, re.sub(r"^User\s*=\s*liveuser\s*$", "User=", path.read_text(), flags=re.MULTILINE))
    service = Path("/usr/lib/systemd/system/plasmalogin.service")
    if not service.is_file():
        raise ValueError("Installed Plasma login manager is missing")
    manager = Path("/etc/systemd/system/display-manager.service")
    protected_parent(manager)
    if manager.is_symlink():
        manager.unlink()
    elif manager.exists():
        raise ValueError("Unexpected regular display-manager service")
    manager.symlink_to(service)
    journal = Path("/var/log/journal")
    protected_parent(journal / "placeholder")
    os.chown(journal, 0, grp.getgrnam("systemd-journal").gr_gid)
    os.chmod(journal, 0o2755)
    write_target("/etc/edition-tag", "shoal-desktop-installed\n")
    write_target("/etc/motd", "Shoal OS development installed environment. CachyOS/Arch derivative.\nAdministrator changes require normal authentication. Keep separate user-save backups.\nHardware, encryption, kernel rollback and Secure Boot remain separately qualified.\n")
    # Calamares generated the configured (including any selected encryption)
    # hooks earlier. Regenerate only the supported primary kernel after cleanup.
    subprocess.run(["/usr/bin/mkinitcpio", "-p", "linux-cachyos"], check=True, timeout=900)
    verify_installed_boot()
    layout = validate_target_layout()
    write_target("/var/lib/shoal-system/installation.json", json.dumps({"schemaVersion": 1, "version": info["version"],
                 "installer": "shoal-offline-calamares", "packages": observed.splitlines(),
                 "bootPayloads": "verified", "filesystemLayout": layout,
                 "persistentKeyring": "initialized-from-packaged-public-seeds",
                 "physicalHardware": "not-qualified", "secureBoot": "unsigned-not-qualified"}, indent=2) + "\n", 0o600)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("phase", choices=("prepare", "finish"))
    arguments = parser.parse_args()
    if os.geteuid() != 0:
        raise ValueError("Installer target hook requires root inside the target")
    current = os.stat("/")
    if current.st_uid != 0 or current.st_mode & 0o022:
        raise ValueError("Installer target root must be protected and root-owned")
    init = os.stat("/proc/1/root")
    require_target((current.st_dev, current.st_ino), (init.st_dev, init.st_ino))
    info = json.loads(Path("/etc/shoal-release").read_text())
    if info.get("name") != "Shoal OS" or not re.fullmatch(r"\d+\.\d+\.\d+-preview\.\d+", info.get("version", "")):
        raise ValueError("Target does not contain Shoal release metadata")
    prepare() if arguments.phase == "prepare" else finish(info)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        import sys
        print("Shoal installation hook failed: " + str(error), file=sys.stderr)
        raise SystemExit(1)
