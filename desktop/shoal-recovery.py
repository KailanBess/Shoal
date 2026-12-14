#!/usr/bin/env python3
"""Explicit offline recovery of a Shoal Btrfs root and its dedicated EFI volume.

Run from a Shoal live session. Review first; restore requires the exact printed
confirmation. Does not format disks, change firmware, touch home or select disks.
"""
import argparse
from contextlib import contextmanager
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import stat
import subprocess
import tarfile
import tempfile
import uuid

MAX_BOOT = 4 * 1024**3
MAX_FILES = 12000
MUTABLE_BOOT_FILES = frozenset({"loader/random-seed"})
ID = re.compile(r"[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}")
UUID = re.compile(r"[A-Za-z0-9-]{4,64}")
ROOT = re.compile(r"@[A-Za-z0-9_-]{0,47}")


def command(arguments, timeout=180):
    result = subprocess.run(arguments, check=True, capture_output=True, text=True,
                            timeout=timeout, env={**os.environ, "LC_ALL": "C"})
    if len(result.stdout) > 4 * 1024**2 or len(result.stderr) > 1024**2:
        raise ValueError("Oversized recovery observation")
    return result.stdout


def regular(path, limit):
    descriptor = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    try:
        observed = os.fstat(descriptor)
        if not stat.S_ISREG(observed.st_mode) or observed.st_size > limit:
            raise ValueError("Expected a bounded regular recovery file")
        return os.fdopen(descriptor, "rb")
    except BaseException:
        os.close(descriptor)
        raise


def private(path):
    value = path.lstat()
    if not stat.S_ISDIR(value.st_mode) or value.st_uid != 0 or value.st_mode & 0o077:
        raise ValueError("Recovery storage must be a private root-owned directory")


def record(path):
    with regular(path, 128 * 1024) as stream:
        return json.load(stream)


def write_record(path, value):
    temporary = path.with_name(path.name + ".new-" + uuid.uuid4().hex)
    descriptor = os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600)
    with os.fdopen(descriptor, "w", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2)
        stream.write("\n")
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, path)
    command(["/usr/bin/sync", "-f", str(path.parent)])


def device(path, filesystem):
    if not re.fullmatch(r"/dev/[A-Za-z0-9_./+-]+", path) or ".." in path.split("/"):
        raise ValueError("Select an explicit local block device")
    resolved = Path(path).resolve(strict=True)
    if not stat.S_ISBLK(resolved.stat().st_mode):
        raise ValueError("Selected path is not a block device")
    rows = json.loads(command(["/usr/bin/lsblk", "--json", "--nodeps", "--output",
                              "PATH,TYPE,FSTYPE,UUID,MOUNTPOINTS", str(resolved)]))["blockdevices"]
    if len(rows) != 1:
        raise ValueError("Ambiguous block-device observation")
    value = rows[0]
    if value.get("path") != str(resolved) or value.get("type") != "part" or value.get("fstype") != filesystem:
        raise ValueError("This recovery edition supports explicit unencrypted Btrfs and FAT partitions")
    if any(value.get("mountpoints") or []):
        raise ValueError("Recovery partitions must be unmounted before review and restore")
    if not UUID.fullmatch(value.get("uuid") or ""):
        raise ValueError("A stable filesystem UUID is required")
    return value


@contextmanager
def mounted(source, options):
    # Failed unmount must never cause recursive cleanup of a mounted filesystem.
    target = Path(tempfile.mkdtemp(prefix="shoal-offline-", dir="/run"))
    active = False
    try:
        command(["/usr/bin/mount", "--source", source, "--target", str(target), "--options", options])
        active = True
        yield target
    finally:
        if active or target.is_mount():
            command(["/usr/bin/umount", str(target)])
        target.rmdir()


def boot_name(name, machine_id=None):
    while name.startswith("./"):
        name = name[2:]
    if name in ("", "."):
        return ""
    name = name.rstrip("/")
    if len(name) > 512 or not re.fullmatch(r"[A-Za-z0-9_./+ -]+", name):
        raise ValueError("Unexpected EFI filename")
    parts = PurePosixPath(name).parts
    if name.startswith("/") or any(p in ("", ".", "..") or len(p) > 240 for p in name.split("/")):
        raise ValueError("Unsafe EFI archive path")
    first = parts[0]
    if first == "EFI":
        if len(parts) > 1 and parts[1].lower() not in ("boot", "systemd", "linux"):
            raise ValueError("Shared or unsupported EFI vendor directory; automatic recovery refused")
        if len(parts) > 2 and parts[1].lower() == "linux":
            raise ValueError("Unified kernel image recovery is not qualified by this edition")
    elif re.fullmatch(r"[a-f0-9]{32}", first):
        if first != machine_id:
            raise ValueError("Kernel-install payload namespace does not match the checkpoint machine ID")
        if len(parts) > 3 or (len(parts) >= 2 and not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.+-]{0,239}", parts[1])) or (len(parts) == 3 and parts[2] not in ("linux", "initrd")):
            raise ValueError("Unsupported kernel-install payload path")
    elif first != "loader" and not re.fullmatch(r"(?:vmlinuz|initramfs|amd-ucode|intel-ucode)[A-Za-z0-9_.+-]*", first):
        raise ValueError("This EFI volume is not a dedicated supported Shoal boot volume")
    return name


def require_kernel_path_type(name, directory):
    parts = PurePosixPath(name).parts
    if parts and re.fullmatch(r"[a-f0-9]{32}", parts[0]) and directory != (len(parts) < 3):
        raise ValueError("Kernel-install payload directory/file type mismatch")


def checkpoint_machine_id(snapshot):
    path = snapshot / "etc/machine-id"
    if not path.exists() and not path.is_symlink():
        return None  # Legacy flat-kernel checkpoints need no token namespace.
    with regular(path, 128) as stream:
        value = stream.read().decode("ascii").strip()
    if not re.fullmatch(r"[a-f0-9]{32}", value):
        raise ValueError("Invalid checkpoint machine ID")
    return value


def tree_files(root, machine_id=None):
    files, directories, total, folded = {}, [], 0, set()
    def fail(error):
        raise error
    for parent, children, leaves in os.walk(root, followlinks=False, onerror=fail):
        for name in children + leaves:
            path = Path(parent) / name
            relative = boot_name(path.relative_to(root).as_posix(), machine_id)
            identity = path.lstat()
            key = relative.casefold()
            if key in folded or stat.S_ISLNK(identity.st_mode):
                raise ValueError("Linked or case-colliding EFI files are refused")
            require_kernel_path_type(relative, stat.S_ISDIR(identity.st_mode))
            folded.add(key)
            if stat.S_ISDIR(identity.st_mode):
                directories.append(relative)
            elif stat.S_ISREG(identity.st_mode):
                total += identity.st_size
                files[relative] = identity.st_size
            else:
                raise ValueError("Special files are refused on EFI volumes")
            if len(folded) > MAX_FILES or total > MAX_BOOT:
                raise ValueError("Oversized EFI tree")
    return files, directories


def archive_files(archive, machine_id=None):
    files, directories, folded, spellings, total = {}, [], set(), {}, 0
    members, root_seen = 0, False
    for item in archive:
        members += 1
        if members > MAX_FILES or (item.isdir() and item.size != 0):
            raise ValueError("Oversized EFI archive or directory payload")
        name = boot_name(item.name, machine_id)
        if not name:
            if not item.isdir() or root_seen:
                raise ValueError("Invalid or duplicate archive root")
            root_seen = True
            continue
        key = name.casefold()
        if key in folded or not (item.isfile() or item.isdir()) or item.size < 0:
            raise ValueError("Duplicate, linked or special EFI archive member")
        require_kernel_path_type(name, item.isdir())
        folded.add(key)
        for component in [PurePosixPath(name), *PurePosixPath(name).parents]:
            if str(component) == ".":
                continue
            spelling = str(component)
            previous = spellings.setdefault(spelling.casefold(), spelling)
            if previous != spelling:
                raise ValueError("Case-colliding EFI archive parent directories")
        if item.isdir():
            directories.append(name)
        else:
            total += item.size
            files[name] = item
        if len(folded) > MAX_FILES or total > MAX_BOOT:
            raise ValueError("Oversized EFI archive")
    for name in files:
        if any(str(parent) in files for parent in PurePosixPath(name).parents if str(parent) != "."):
            raise ValueError("EFI archive has a file in place of a parent directory")
    return files, directories, total


def validate_boot_entries(archive, files, root_uuid, subvolume, machine_id=None):
    entries = [name for name in files if name.startswith("loader/entries/") and name.endswith(".conf")]
    if not entries:
        raise ValueError("A systemd-boot entry is required")
    for name in entries:
        item = files[name]
        if item.size > 64 * 1024:
            raise ValueError("Oversized boot entry")
        text = archive.extractfile(item).read().decode("utf-8")
        directives = []
        for line in text.splitlines():
            if line.lstrip().startswith("#"):
                continue
            match = re.fullmatch(r"\s*([A-Za-z][A-Za-z0-9-]*)\s+(.+?)\s*", line)
            if match:
                directives.append((match[1], match[2]))
        options = [value for key, value in directives if key == "options"]
        if len(options) != 1:
            raise ValueError("Unsupported boot entry options")
        tokens = options[0].split()
        expected = "root=UUID=" + root_uuid
        roots = {t for t in tokens if t.startswith("root=")}
        flags = {t.split("=", 1)[1] for t in tokens if t.startswith("rootflags=")}
        if roots != {expected} or len(flags) != 1:
            raise ValueError("Boot entry does not target the checkpoint root UUID")
        flags = next(iter(flags)).split(",")
        subvols = [p for p in flags if p.startswith("subvol=")]
        if subvols not in (["subvol=" + subvolume], ["subvol=/" + subvolume]) or any(p.startswith("subvolid=") for p in flags):
            raise ValueError("Boot entry does not use the supported root subvolume name")
        kernels = [value for key, value in directives if key == "linux"]
        initial_ramdisks = [value for key, value in directives if key == "initrd"]
        if len(kernels) != 1 or not initial_ramdisks or any(key in ("efi", "devicetree", "devicetree-overlay") for key, _ in directives):
            raise ValueError("Require one supported plain kernel plus initramfs; EFI/UKI and device-tree entries are unqualified")
        identities = [value for key, value in directives if key == "machine-id"]
        if identities and identities != [machine_id]:
            raise ValueError("Boot entry machine ID differs from its checkpoint root")
        for key, value in directives:
            if key in ("linux", "initrd"):
                referenced = value.lstrip("/")
                if referenced not in files:
                    raise ValueError("Boot entry references a missing archived kernel/initramfs")


def validate_fstab(snapshot, root_uuid, efi_uuid, subvolume, home_uuid):
    for component in (snapshot / "etc", snapshot / "etc/fstab", snapshot / "etc/shoal-release"):
        if component.is_symlink():
            raise ValueError("Linked checkpoint configuration is refused")
    if record(snapshot / "etc/shoal-release").get("name") != "Shoal OS":
        raise ValueError("Checkpoint is not a Shoal root")
    with regular(snapshot / "etc/fstab", 128 * 1024) as stream:
        lines = [line.split() for line in stream.read().decode().splitlines() if line.strip() and not line.lstrip().startswith("#")]
    roots = [line for line in lines if len(line) >= 4 and line[1] == "/"]
    boots = [line for line in lines if len(line) >= 4 and line[1] == "/boot"]
    homes = [line for line in lines if len(line) >= 4 and line[1] == "/home"]
    if len(roots) != 1 or roots[0][:3] != ["UUID=" + root_uuid, "/", "btrfs"]:
        raise ValueError("Checkpoint fstab does not match the selected root")
    flags = roots[0][3].split(",")
    subvols = [p for p in flags if p.startswith("subvol=")]
    if subvols not in (["subvol=" + subvolume], ["subvol=/" + subvolume]) or any(p.startswith("subvolid=") for p in flags):
        raise ValueError("Checkpoint fstab requires an unsupported root layout")
    if len(boots) != 1 or boots[0][:3] != ["UUID=" + efi_uuid, "/boot", "vfat"]:
        raise ValueError("Checkpoint fstab does not match the selected EFI volume")
    if subvolume in ("@home", "@shoal-recovery") or home_uuid != root_uuid or len(homes) != 1 or homes[0][:3] != ["UUID=" + home_uuid, "/home", "btrfs"]:
        raise ValueError("Checkpoint fstab does not preserve the supported separate home subvolume")
    flags = homes[0][3].split(",")
    subvols = [p for p in flags if p.startswith("subvol=")]
    if subvols not in (["subvol=@home"], ["subvol=/@home"]) or any(p.startswith("subvolid=") for p in flags):
        raise ValueError("Checkpoint home must be top-level @home, disjoint from the renamed root")


def checkpoint_record(directory, identifier, root_uuid, efi_uuid):
    private(directory.parent)
    private(directory)
    value = record(directory / "checkpoint.json")
    if value.get("schemaVersion") != 2 or value.get("id") != identifier or value.get("state") != "complete":
        raise ValueError("A completed UUID-paired version 2 checkpoint is required")
    if value.get("rootSnapshot") != "root" or value.get("bootArchive") != "boot.tar":
        raise ValueError("Unexpected checkpoint layout")
    mounts = value["mounts"]
    if mounts["root"].get("fstype") != "btrfs" or mounts["root"].get("target") != "/" or mounts["boot"].get("fstype") != "vfat" or mounts["boot"].get("target") != "/boot":
        raise ValueError("Checkpoint does not describe the supported paired layout")
    if mounts["root"].get("uuid") != root_uuid or mounts["boot"].get("uuid") != efi_uuid:
        raise ValueError("Checkpoint UUIDs do not match both selected volumes")
    subvolume = mounts["root"]["fsroot"].removeprefix("/")
    if not ROOT.fullmatch(subvolume):
        raise ValueError("Recovery requires a single named root subvolume")
    home = mounts["home"]
    if subvolume in ("@home", "@shoal-recovery") or home.get("target") != "/home" or home.get("fstype") != "btrfs" or home.get("fsroot") != "/@home" or home.get("uuid") != root_uuid:
        raise ValueError("Checkpoint home must remain a disjoint top-level @home subvolume")
    if not re.fullmatch(r"[a-f0-9]{64}", value.get("bootSha256") or ""):
        raise ValueError("Missing EFI integrity evidence")
    return value, subvolume


def copy_member(source, destination, size):
    temporary = destination.with_name(".shoal-new-" + uuid.uuid4().hex)
    with temporary.open("xb") as output:
        remaining = size
        while remaining:
            chunk = source.read(min(1024 * 1024, remaining))
            if not chunk:
                raise ValueError("Truncated EFI archive member")
            output.write(chunk)
            remaining -= len(chunk)
        output.flush()
        os.fsync(output.fileno())
    os.replace(temporary, destination)


def apply_efi(archive, files, boot, machine_id=None):
    existing, directories = tree_files(boot, machine_id)
    # systemd-boot rotates this state at each boot. Never rewind current entropy
    # state to a checkpoint, or restore an old seed when no current seed exists.
    preserved = {}
    for name in existing:
        if name.casefold() in MUTABLE_BOOT_FILES:
            with regular(boot / name, MAX_BOOT) as stream:
                preserved[name] = hashlib.file_digest(stream, "sha256").digest()
    payload = {name: item for name, item in files.items() if name.casefold() not in MUTABLE_BOOT_FILES}
    for name, item in payload.items():
        destination = boot / name
        destination.parent.mkdir(parents=True, exist_ok=True)
        with archive.extractfile(item) as source:
            copy_member(source, destination, item.size)
    restored = {name.casefold() for name in payload} | {name.casefold() for name in preserved}
    for name in existing:
        if name.casefold() not in restored:
            (boot / name).unlink()
    needed = {str(p).casefold() for name in [*payload, *preserved] for p in PurePosixPath(name).parents}
    for name in sorted(directories, key=lambda n: len(PurePosixPath(n).parts), reverse=True):
        if name.casefold() not in needed:
            (boot / name).rmdir()
    command(["/usr/bin/sync", "-f", str(boot)])
    observed, _ = tree_files(boot, machine_id)
    if {name.casefold() for name in observed} != restored:
        raise ValueError("Restored EFI file set differs from the checkpoint")
    for name, item in payload.items():
        with archive.extractfile(item) as expected, regular(boot / name, MAX_BOOT) as actual:
            if hashlib.file_digest(expected, "sha256").digest() != hashlib.file_digest(actual, "sha256").digest():
                raise ValueError("Restored EFI file integrity check failed")
    for name, expected in preserved.items():
        with regular(boot / name, MAX_BOOT) as actual:
            if hashlib.file_digest(actual, "sha256").digest() != expected:
                raise ValueError("Current mutable EFI state was not preserved")


def compatible_layout(existing, directories, files):
    # All type conflicts must be rejected before either root is renamed.
    existing = {name.casefold() for name in existing}
    directories = {name.casefold() for name in directories}
    for name in files:
        if name.casefold() in directories or any(str(parent).casefold() in existing for parent in PurePosixPath(name).parents):
            raise ValueError("EFI file/directory layout changed; manual recovery review required")


def root_mount_options(writable):
    # rescue=nologreplay is the current fine-grained Btrfs option. The old
    # standalone spelling is rejected by the actual preview kernel.
    return ("rw" if writable else "ro,rescue=nologreplay") + ",subvolid=5,nodev,nosuid,noexec"


def recover(arguments):
    if os.geteuid() != 0 or not Path("/run/archiso").is_dir():
        raise ValueError("Recovery requires administrator authorization in a Shoal live session")
    if record(Path("/etc/shoal-release")).get("name") != "Shoal OS":
        raise ValueError("Use a Shoal live recovery image")
    if not ID.fullmatch(arguments.checkpoint):
        raise ValueError("Select an explicit checkpoint identifier")
    root = device(arguments.root_device, "btrfs")
    efi = device(arguments.efi_device, "vfat")
    if root["path"] == efi["path"]:
        raise ValueError("Root and EFI volumes must be different")
    confirmation = arguments.checkpoint + ":" + root["uuid"] + ":" + efi["uuid"]
    writable = arguments.action == "restore"
    if writable and arguments.confirm != confirmation:
        raise ValueError("Run review first, then provide its exact checkpoint/root/EFI confirmation")
    with mounted(root["path"], root_mount_options(writable)) as top:
        directory = top / "@shoal-recovery" / arguments.checkpoint
        value, subvolume = checkpoint_record(directory, arguments.checkpoint, root["uuid"], efi["uuid"])
        snapshot = directory / "root"
        if snapshot.is_symlink() or command(["/usr/bin/btrfs", "property", "get", "-t", "s", str(snapshot), "ro"]).strip() != "ro=true":
            raise ValueError("Checkpoint root must remain a read-only Btrfs snapshot")
        validate_fstab(snapshot, root["uuid"], efi["uuid"], subvolume, value["mounts"]["home"]["uuid"])
        machine_id = checkpoint_machine_id(snapshot)
        home = top / "@home"
        if home.is_symlink() or not home.is_dir():
            raise ValueError("Expected a separate top-level home subvolume")
        command(["/usr/bin/btrfs", "subvolume", "show", str(home)])
        current = top / subvolume
        if current.is_symlink() or not current.is_dir():
            raise ValueError("Current root subvolume is missing; inspect an interrupted recovery manually")
        command(["/usr/bin/btrfs", "subvolume", "show", str(current)])
        with regular(directory / "boot.tar", MAX_BOOT) as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != value["bootSha256"]:
                raise ValueError("Archived EFI integrity check failed")
            stream.seek(0)
            with tarfile.open(fileobj=stream, mode="r:") as archive:
                files, _, total = archive_files(archive, machine_id)
                validate_boot_entries(archive, files, root["uuid"], subvolume, machine_id)
                with mounted(efi["path"], ("rw" if writable else "ro") + ",nodev,nosuid,noexec") as boot:
                    existing, existing_directories = tree_files(boot, machine_id)
                    compatible_layout(existing, existing_directories, files)
                    free = os.statvfs(boot)
                    if free.f_bavail * free.f_frsize < total + 32 * 1024**2:
                        raise ValueError("Insufficient spare EFI space for safe file replacement")
                    plan = {"schemaVersion": 1, "checkpoint": arguments.checkpoint, "rootUuid": root["uuid"],
                            "efiUuid": efi["uuid"], "rootSubvolume": subvolume, "bootFiles": len(files),
                            "bootBytes": total, "home": "preserved; not backed up", "confirmation": confirmation,
                            "mutableEfiState": "current loader/random-seed preserved, never rewound",
                            "interruption": "journal retained; manual live recovery may be required"}
                    if not writable:
                        print(json.dumps(plan, indent=2))
                        return
                    operation_id = "restore-" + datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:12]
                    operation = top / "@shoal-recovery" / operation_id
                    operation.mkdir(mode=0o700)
                    journal = operation / "restore.json"
                    failed = subvolume + "-before-" + operation_id
                    candidate = subvolume + "-candidate-" + operation_id
                    plan.update(state="preparing", previousRoot=failed, candidateRoot=candidate, previousBoot="previous-boot.tar")
                    write_record(journal, plan)
                    # Preserve every current EFI file before any root/boot mutation.
                    with tarfile.open(operation / "previous-boot.tar", "x:") as backup:
                        for name in sorted(existing):
                            backup.add(boot / name, arcname=name, recursive=False)
                    with regular(operation / "previous-boot.tar", MAX_BOOT) as previous:
                        plan["previousBootSha256"] = hashlib.file_digest(previous, "sha256").hexdigest()
                    command(["/usr/bin/btrfs", "subvolume", "snapshot", str(snapshot), str(top / candidate)])
                    plan.update(state="prepared")
                    write_record(journal, plan)
                    try:
                        os.rename(current, top / failed)
                        plan.update(state="previous-root-preserved")
                        write_record(journal, plan)
                        os.rename(top / candidate, current)
                        plan.update(state="checkpoint-root-activated")
                        write_record(journal, plan)
                        apply_efi(archive, files, boot, machine_id)
                        plan.update(state="complete")
                        write_record(journal, plan)
                        command(["/usr/bin/sync", "-f", str(top)])
                    except BaseException:
                        # Do not guess at rollback after potentially partial EFI
                        # writes. Preserve both roots, both boot sets and journal.
                        plan.update(state="interrupted-manual-live-recovery-required")
                        write_record(journal, plan)
                        raise
                    print(json.dumps({"state": "complete", "journalFromBtrfsTop": "@shoal-recovery/" + operation_id,
                                      "previousRoot": failed, "reboot": "not-requested", "home": "preserved"}, indent=2))


def main():
    import fcntl
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("review", "restore"))
    parser.add_argument("--root-device", required=True)
    parser.add_argument("--efi-device", required=True)
    parser.add_argument("--checkpoint", required=True)
    parser.add_argument("--confirm")
    arguments = parser.parse_args()
    if os.geteuid() != 0:
        raise ValueError("Use normal administrator authorization for offline recovery")
    descriptor = os.open("/run/lock/shoal-system.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    identity = os.fstat(descriptor)
    if not stat.S_ISREG(identity.st_mode) or identity.st_uid != 0:
        os.close(descriptor)
        raise ValueError("Unexpected recovery-operation lock")
    with os.fdopen(descriptor, "w") as operation:
        fcntl.flock(operation, fcntl.LOCK_EX | fcntl.LOCK_NB)
        recover(arguments)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, KeyError, tarfile.TarError, subprocess.SubprocessError) as error:
        import sys
        print("Shoal offline recovery failed: " + str(error), file=sys.stderr)
        raise SystemExit(1)
