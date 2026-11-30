#!/usr/bin/python3
"""Fixed offline-installer target hooks; refuses the running system's root."""
import argparse
import grp
import json
import os
from pathlib import Path
import pwd
import re
import stat
import subprocess
import uuid


def require_target(root, init_root):
    if root == init_root:
        raise ValueError("Installer hook refuses the running system root")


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


def prepare():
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
    write_target("/var/lib/shoal-system/installation.json", json.dumps({"schemaVersion": 1, "version": info["version"],
                 "installer": "shoal-offline-calamares", "packages": observed.splitlines(),
                 "physicalHardware": "not-qualified", "secureBoot": "unsigned-not-qualified"}, indent=2) + "\n", 0o600)
    # Calamares generated the configured (including any selected encryption)
    # hooks earlier. Regenerate only the supported primary kernel after cleanup.
    subprocess.run(["/usr/bin/mkinitcpio", "-p", "linux-cachyos"], check=True, timeout=900)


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
