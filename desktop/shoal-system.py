#!/usr/bin/env python3
"""Installed-system observations and reviewed full upgrades with recovery evidence.

Does not modify firmware, reboot, install an OS or back up home. Paired offline
recovery is a separate explicit shoal-recovery command from a live image.
"""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile
import uuid


def command(arguments, timeout=60):
    result = subprocess.run(arguments, capture_output=True, text=True, check=True,
                            timeout=timeout, env={**os.environ, "LC_ALL": "C"})
    if len(result.stdout) > 4 * 1024 * 1024 or len(result.stderr) > 1024 * 1024:
        raise ValueError("Oversized system observation")
    return result.stdout


def verify_transaction_boot():
    receipt = Path('/var/lib/shoal-system/installation.json')
    helper = Path('/usr/lib/shoal-installer/refresh-kernels')
    if not receipt.exists() and not receipt.is_symlink():
        return 'unavailable-no-completed-installer-receipt'
    if not helper.exists() and not helper.is_symlink():
        return 'unavailable-no-maintenance-helper'
    for parent in [*reversed(helper.parents)]:
        metadata = parent.lstat()
        if not stat.S_ISDIR(metadata.st_mode) or metadata.st_uid != 0 or metadata.st_mode & 0o022:
            raise ValueError('Unprotected boot-validation helper parent')
    metadata = helper.lstat()
    if not stat.S_ISREG(metadata.st_mode) or metadata.st_uid != 0 or metadata.st_mode & 0o022:
        raise ValueError('Unprotected boot-validation helper')
    subprocess.run([str(helper), '--check'], check=True, timeout=60,
                   env={'PATH': '/usr/bin', 'HOME': '/root', 'LC_ALL': 'C.UTF-8'})
    return 'verified-current-kernel-entries'


def finish_transaction(transaction, package_result, verify=verify_transaction_boot):
    transaction.update(state='failed-or-declined', exitCode=package_result)
    if package_result != 0:
        return package_result
    # Pacman can return zero after a failed post-transaction hook. Package
    # success must not hide boot validation failure in Shoal's result/journal.
    transaction['packageExitCode'] = 0
    try:
        transaction['bootValidation'] = verify()
    except (OSError, ValueError, subprocess.SubprocessError):
        transaction.update(state='boot-verification-failed', exitCode=74,
                           bootValidation='failed-do-not-reboot-until-repaired')
        print('Package changes completed, but boot validation failed. Do not reboot until repaired.', flush=True)
        return 74
    transaction.update(state='completed', exitCode=0)
    return 0


def mount_info(path):
    values = json.loads(command(["/usr/bin/findmnt", "--json", "--target", path,
                                 "--output", "SOURCE,FSTYPE,FSROOT,TARGET,UUID,PARTUUID"]))["filesystems"]
    if len(values) != 1:
        raise ValueError("Ambiguous mount observation")
    return values[0]


def installed_root(root, live):
    if live or root.get("fstype") != "btrfs" or root.get("target") != "/":
        raise ValueError("Requires an installed Btrfs system; live sessions are refused")
    source = root.get("source", "").split("[", 1)[0]
    if not re.fullmatch(r"/dev/[A-Za-z0-9_./+-]+", source) or ".." in source.split("/"):
        raise ValueError("Unrecognized root filesystem device")
    if not root.get("fsroot", "").startswith("/"):
        raise ValueError("Missing root subvolume observation")
    return source


def status():
    root = mount_info("/")
    boot = mount_info("/boot")
    home = mount_info("/home")
    return {"schemaVersion": 1, "root": root, "boot": boot, "home": home,
            "packageDatabase": mount_info("/var/lib/pacman"), "systemPrograms": mount_info("/usr"),
            "systemConfiguration": mount_info("/etc"),
            "liveSession": Path("/run/archiso").exists(),
            "packageDatabaseLocked": Path("/var/lib/pacman/db.lck").exists(),
            "systemUpgrades": "pacman-full-upgrade-with-pretransaction-checkpoint",
            "homeBackup": "not-included", "automaticRollback": False,
            "kernelRollback": "requires-matching-EFI-backup-and-root; not automatically applied"}


@contextmanager
def package_database_lock(path=Path("/var/lib/pacman/db.lck")):
    # Pacman's exclusive creation contract prevents a compliant transaction from
    # racing the root/EFI checkpoint. Never delete another process's lock.
    descriptor = os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY | os.O_NOFOLLOW, 0o600)
    identity = os.fstat(descriptor)
    try:
        os.write(descriptor, (str(os.getpid()) + "\n").encode())
        os.fsync(descriptor)
        yield
    finally:
        os.close(descriptor)
        try:
            current = path.lstat()
            if (current.st_dev, current.st_ino) == (identity.st_dev, identity.st_ino):
                path.unlink()
        except FileNotFoundError:
            pass


def protected_directory(path):
    if not path.exists():
        path.mkdir(mode=0o700)
    record = path.lstat()
    if not stat.S_ISDIR(record.st_mode) or record.st_uid != 0 or record.st_mode & 0o077:
        raise ValueError("Recovery storage must be a private root-owned directory")


def write_record(path, record):
    temporary = path.with_name(path.name + ".new")
    with temporary.open("x", encoding="utf-8") as stream:
        json.dump(record, stream, indent=2)
        stream.write("\n")
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, path)
    if hasattr(os, "O_DIRECTORY"):
        descriptor = os.open(path.parent, os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(descriptor)
        finally:
            os.close(descriptor)


def remove_captured_lock(snapshot):
    captured = snapshot / "var/lib/pacman/db.lck"
    identity = captured.lstat()
    if not stat.S_ISREG(identity.st_mode) or captured.read_text() != str(os.getpid()) + "\n":
        raise ValueError("Snapshot did not contain this checkpoint's exact database lock")
    captured.unlink()


@contextmanager
def mounted_top(source, parent="/run"):
    # Never use a recursively cleaned TemporaryDirectory for a mount point:
    # failed unmount must preserve the mount and its data for manual review.
    top = Path(tempfile.mkdtemp(prefix="shoal-checkpoint-", dir=parent))
    mounted = False
    try:
        command(["/usr/bin/mount", "--source", source, "--target", str(top), "--options", "subvolid=5"])
        mounted = True
        yield top
    finally:
        if mounted or top.is_mount():
            command(["/usr/bin/umount", str(top)])
        # Nonrecursive removal can never traverse an unexpected mounted tree.
        top.rmdir()


def checkpoint(observation):
    source = installed_root(observation["root"], observation["liveSession"])
    for key in ("packageDatabase", "systemPrograms", "systemConfiguration"):
        if observation[key].get("target") != "/" or observation[key].get("source") != observation["root"].get("source"):
            raise ValueError("Package database, system programs and configuration must be covered by the same root snapshot")
    # An EFI backup that silently includes the whole root is not meaningful.
    if observation["boot"].get("target") != "/boot" or observation["boot"].get("fstype") != "vfat":
        raise ValueError("This checkpoint edition requires a separately mounted FAT EFI /boot")
    if observation["home"].get("target") != "/home":
        raise ValueError("This checkpoint edition requires a separately mounted /home")
    for mount in (observation["root"], observation["boot"]):
        if not re.fullmatch(r"[A-Za-z0-9-]{4,64}", mount.get("uuid") or ""):
            raise ValueError("Stable root and EFI filesystem UUIDs are required")
    if not re.fullmatch(r"/@[A-Za-z0-9_-]{0,47}", observation["root"].get("fsroot") or ""):
        raise ValueError("This checkpoint edition requires a single named root subvolume")
    if observation["root"]["fsroot"] in ("/@home", "/@shoal-recovery") or observation["home"].get("fstype") != "btrfs" or observation["home"].get("fsroot") != "/@home" or observation["home"].get("uuid") != observation["root"]["uuid"]:
        raise ValueError("This checkpoint edition requires disjoint top-level root and @home subvolumes on the same Btrfs filesystem")
    identifier = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:12]
    with mounted_top(source) as top:
        observed = mount_info(str(top))
        if observed.get("fstype") != "btrfs" or observed.get("fsroot") != "/":
            raise ValueError("Cannot verify Btrfs top-level recovery mount")
        storage = top / "@shoal-recovery"
        protected_directory(storage)
        destination = storage / identifier
        destination.mkdir(mode=0o700)
        record = {"schemaVersion": 2, "id": identifier, "state": "incomplete",
                  "createdUtc": datetime.now(timezone.utc).isoformat(), "mounts": observation,
                  "rootSnapshot": "root", "bootArchive": "boot.tar", "userDataIncluded": False,
                  "restore": "explicit-shoal-recovery-review-and-restore-from-live-image"}
        record_path = destination / "checkpoint.json"
        write_record(record_path, record)
        with package_database_lock():
            snapshot = destination / "root"
            command(["/usr/bin/btrfs", "subvolume", "snapshot", "/", str(snapshot)], 180)
            # The live lock protects consistency, but a stale captured copy
            # must not block all future updates after recovery. Remove only
            # our exact checkpoint PID lock, then seal the snapshot read-only.
            remove_captured_lock(snapshot)
            command(["/usr/bin/btrfs", "property", "set", "-t", "s", str(snapshot), "ro", "true"])
            command(["/usr/bin/tar", "--create", "--file", str(destination / "boot.tar"),
                     "--one-file-system", "--directory", "/boot", "."], 180)
            packages = command(["/usr/bin/pacman", "--config", "/etc/aquarium/pacman-query.conf", "--color", "never", "--query"])
            (destination / "packages.txt").write_text(packages, encoding="utf-8")
        with (destination / "boot.tar").open("rb") as archive:
            digest = hashlib.file_digest(archive, "sha256").hexdigest()
        record.update(state="complete", bootSha256=digest, upgrade="not-started")
        write_record(record_path, record)
        command(["/usr/bin/sync", "-f", str(destination)])
        return {"id": identifier, "device": source, "pathFromBtrfsTop": "@shoal-recovery/" + identifier,
                "state": "complete", "bootSha256": digest}


def transaction_command(action, package=None):
    """Validate the complete request before any observation, mount or mutation."""
    package_name = r"[a-z0-9][a-z0-9@._+-]{0,199}"
    if action in ("status", "checkpoint"):
        if package is not None:
            raise ValueError("This action accepts no package operand")
        return None
    if action == "upgrade":
        if package is not None:
            raise ValueError("A full upgrade accepts no package operand")
        return ["/usr/bin/pacman", "--sync", "--refresh", "--sysupgrade"]
    if action == "install":
        if not isinstance(package, str) or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,63}/" + package_name, package):
            raise ValueError("Install requires one reviewed repository/package identifier")
        return ["/usr/bin/pacman", "--sync", "--refresh", "--sysupgrade", "--", package]
    if action == "remove":
        if not isinstance(package, str) or not re.fullmatch(package_name, package):
            raise ValueError("Remove requires one reviewed package identifier, without a repository")
        return ["/usr/bin/pacman", "--remove", "--", package]
    raise ValueError("Unsupported system transaction")


def main():
    import fcntl
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("status", "checkpoint", "upgrade", "install", "remove"))
    parser.add_argument("--package", action="append", default=[])
    arguments = parser.parse_args()
    if len(arguments.package) > 1:
        parser.error("Only one reviewed package target is accepted")
    package = arguments.package[0] if arguments.package else None
    transaction_arguments = transaction_command(arguments.action, package)
    observation = status()
    if arguments.action == "status":
        print(json.dumps(observation, indent=2))
        return 0
    if os.geteuid() != 0:
        raise ValueError("Use the normal administrator authorization path for this action")
    # This lock serializes Shoal operations. Pacman still obtains its own lock for
    # the interactive transaction after the separate checkpoint lock is released.
    descriptor = os.open("/run/lock/shoal-system.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    identity = os.fstat(descriptor)
    if not stat.S_ISREG(identity.st_mode) or identity.st_uid != 0:
        os.close(descriptor)
        raise ValueError("System-operation lock must be a root-owned regular file")
    with os.fdopen(descriptor, "w") as operation:
        fcntl.flock(operation, fcntl.LOCK_EX | fcntl.LOCK_NB)
        prepared = checkpoint(observation)
        print(json.dumps({"checkpoint": prepared}), flush=True)
        if transaction_arguments is not None:
            history = Path("/var/lib/shoal-system")
            protected_directory(history)
            record_path = history / (prepared["id"] + ".json")
            transaction = {"schemaVersion": 2, "action": arguments.action, "package": package,
                           "checkpoint": prepared, "state": "starting", "exitCode": None}
            write_record(record_path, transaction)
            print("Recovery checkpoint is complete. Review pacman's " + arguments.action + " transaction below. User data is not backed up.", flush=True)
            # Keep pacman's own interactive review/authentication semantics. No
            # partial package upgrades, unattended acceptance or reboot follows.
            try:
                result = subprocess.run(transaction_arguments, check=False).returncode
                return finish_transaction(transaction, result)
            finally:
                if transaction["state"] == "starting":
                    transaction["state"] = "interrupted"
                write_record(record_path, transaction)
    return 0


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
        import sys
        print("Shoal system operation failed: " + str(error), file=sys.stderr)
        raise SystemExit(1)
