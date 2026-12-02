#!/usr/bin/env python3
"""Read-only inspection of this runner's newly created Calamares fixture disk.

Never exports the disk, credentials, random seed or private key material.
"""
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import time


def run(*arguments):
    return subprocess.run(arguments, check=True, capture_output=True, text=True, timeout=60).stdout


def record(path, text=False):
    value = path.lstat()
    result = {"mode": oct(stat.S_IMODE(value.st_mode)), "uid": value.st_uid,
              "gid": value.st_gid, "bytes": value.st_size}
    if stat.S_ISLNK(value.st_mode):
        result["symlink"] = os.readlink(path)
    elif stat.S_ISREG(value.st_mode) and text and value.st_size <= 512 * 1024:
        result["text"] = path.read_text(errors="replace")
    return result


def inspect(esp, top):
    result = {"scope": "read-only disposable 40GiB Calamares disk; public boot/configuration metadata only",
              "efi": {}, "configuration": {}, "logs": {}, "keyringMetadata": {}}
    # Enumerate only the boot tree. Do not read/hash systemd's random seed.
    for path in sorted(esp.rglob("*")):
        relative = path.relative_to(esp).as_posix()
        if path.is_symlink() or path.is_file():
            result["efi"][relative] = record(path, text=relative.startswith("loader/") and path.suffix in (".conf", ".entry"))
            if not path.is_symlink() and path.is_file() and path.suffix.lower() in (".efi",) and path.stat().st_size <= 32 * 1024 * 1024:
                with path.open("rb") as stream:
                    result["efi"][relative]["sha256"] = hashlib.file_digest(stream, "sha256").hexdigest()
    root = top / "@"
    for name in ("etc/fstab", "etc/machine-id", "etc/kernel/cmdline", "etc/kernel/install.conf", "etc/kernel/entry-token",
                 "usr/lib/kernel/install.conf", "var/lib/shoal-system/installation.json"):
        path = root / name
        if path.exists() or path.is_symlink():
            result["configuration"][name] = record(path, text=True)
    for name in ("etc/kernel/install.d", "usr/lib/kernel/install.d", "etc/mkinitcpio.d"):
        directory = root / name
        if directory.is_dir() and not directory.is_symlink():
            for path in sorted(directory.iterdir()):
                result["configuration"][name + "/" + path.name] = record(path, text=True)
    for name in ("@log/Calamares.log", "@log/calamares.log", "@/var/log/Calamares.log", "@/var/log/calamares.log"):
        path = top / name
        if path.is_file() and not path.is_symlink():
            # Fixed installer log only, never journal/accounts/home or keyring data.
            if path.stat().st_size <= 8 * 1024 * 1024:
                lines = path.read_text(errors="replace").splitlines()
                selected = [line for line in lines if re.search(r"bootctl|kernel-install|systemd-boot|loader/entries|efi/boot|efibootmgr|install-systemd-boot", line, re.I)
                            and not re.search(r"password|passwd|shadow|secret|credential", line, re.I)]
                result["logs"][name] = {"bootLinesOnly": selected[-500:]}
    for name in ("etc/pacman.d/gnupg", "etc/pacman.d/gnupg/pubring.gpg", "etc/pacman.d/gnupg/pubring.kbx",
                 "etc/pacman.d/gnupg/trustdb.gpg"):
        path = root / name
        result["keyringMetadata"][name] = record(path) if path.exists() else {"exists": False}
    return result


def main():
    project = Path(__file__).resolve().parent.parent
    disk = project / "reports/calamares/calamares.qcow2"
    output = project / "reports/calamares-disk-inspection.json"
    mounts = project / "reports/calamares-inspection-mounts"
    if os.geteuid() != 0 or os.environ.get("GITHUB_ACTIONS") != "true":
        raise ValueError("Requires the disposable Actions runner only")
    if disk.resolve() != disk or not stat.S_ISREG(disk.lstat().st_mode) or disk.stat().st_uid != int(os.environ["SUDO_UID"]):
        raise ValueError("Expected runner-owned, unlinked private fixture disk")
    info = json.loads(run("/usr/bin/qemu-img", "info", "--output=json", str(disk)))
    if info.get("format") != "qcow2" or info.get("virtual-size") != 40 * 1024 ** 3 or any(key in info for key in ("backing-filename", "full-backing-filename")) or info.get("format-specific", {}).get("data", {}).get("data-file"):
        raise ValueError("Unexpected virtual disk format/size or external backing")
    if mounts.exists() or mounts.is_symlink() or output.exists() or output.is_symlink():
        raise ValueError("Inspection output already exists")
    mounts.mkdir(mode=0o700)
    esp, top = mounts / "esp", mounts / "top"
    esp.mkdir(); top.mkdir()
    connected = False
    mounted = []
    try:
        run("/usr/sbin/modprobe", "nbd", "max_part=8")
        if Path("/sys/block/nbd0/pid").exists() or subprocess.run(["/usr/bin/findmnt", "--source", "/dev/nbd0"], capture_output=True).returncode == 0:
            raise ValueError("Reserved inspection NBD is already in use")
        run("/usr/bin/qemu-nbd", "--read-only", "--format=qcow2", "--connect=/dev/nbd0", str(disk))
        connected = True
        for _ in range(50):
            if Path("/dev/nbd0p2").exists():
                break
            time.sleep(.2)
        run("/usr/bin/mount", "-t", "vfat", "-o", "ro,nodev,nosuid,noexec", "/dev/nbd0p1", str(esp))
        mounted.append(esp)
        run("/usr/bin/mount", "-t", "btrfs", "-o", "ro,rescue=nologreplay,subvolid=5,nodev,nosuid,noexec", "/dev/nbd0p2", str(top))
        mounted.append(top)
        result = inspect(esp, top)
        with output.open("x") as stream:
            json.dump(result, stream, indent=2)
            stream.write("\n")
        os.chown(output, int(os.environ["SUDO_UID"]), int(os.environ["SUDO_GID"]))
    finally:
        # Stop on failed unmount: never recursively remove mounted trees.
        for path in reversed(mounted):
            run("/usr/bin/umount", str(path))
        if connected:
            run("/usr/bin/qemu-nbd", "--disconnect", "/dev/nbd0")
        esp.rmdir(); top.rmdir(); mounts.rmdir()


if __name__ == "__main__":
    main()
