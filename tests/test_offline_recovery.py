import importlib.util
import io
import json
import os
from pathlib import Path
import tarfile
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("shoal_recovery", Path(__file__).resolve().parents[1] / "desktop/shoal-recovery.py")
recovery = importlib.util.module_from_spec(spec)
spec.loader.exec_module(recovery)


def archive_fixture(items):
    output = io.BytesIO()
    with tarfile.open(fileobj=output, mode="w:") as archive:
        for name, content, kind in items:
            item = tarfile.TarInfo(name)
            item.type = kind
            item.size = len(content) if kind == tarfile.REGTYPE else 0
            archive.addfile(item, io.BytesIO(content) if kind == tarfile.REGTYPE else None)
    output.seek(0)
    return tarfile.open(fileobj=output, mode="r:")


class OfflineRecoveryChecks(unittest.TestCase):
    def test_archive_rejects_traversal_absolute_shared_efi_and_specials(self):
        names = ["../etc/shadow", "/etc/passwd", "EFI/Microsoft/Boot/bootmgfw.efi", "EFI//BOOT/a", "loader/./a", "loader/../a"]
        for name in names:
            with self.subTest(name=name), archive_fixture([(name, b"generated", tarfile.REGTYPE)]) as archive:
                with self.assertRaises(ValueError):
                    recovery.archive_files(archive)
        for kind in [tarfile.SYMTYPE, tarfile.LNKTYPE, tarfile.FIFOTYPE, tarfile.CHRTYPE]:
            with self.subTest(kind=kind), archive_fixture([("loader/generated", b"", kind)]) as archive:
                with self.assertRaises(ValueError):
                    recovery.archive_files(archive)

    def test_archive_rejects_case_collision_and_file_parent(self):
        for names in [["EFI/BOOT/BOOTX64.EFI", "EFI/boot/bootx64.efi"], ["loader", "loader/entries/generated.conf"]]:
            with archive_fixture([(name, b"fixture", tarfile.REGTYPE) for name in names]) as archive:
                with self.assertRaises(ValueError):
                    recovery.archive_files(archive)

    def test_archive_rejects_limits_before_member_extraction(self):
        with archive_fixture([("vmlinuz-generated", b"12345", tarfile.REGTYPE)]) as archive:
            with patch.object(recovery, "MAX_BOOT", 4), self.assertRaises(ValueError):
                recovery.archive_files(archive)

    def test_boot_entry_requires_matching_uuid_subvolume_and_kernel(self):
        entry = "title Generated\nlinux /vmlinuz-generated\ninitrd /initramfs-generated.img\noptions root=UUID=aaaa-bbbb rw rootflags=subvol=@\n"
        def check(text, include_kernel=True):
            items = [("loader/entries/generated.conf", text.encode(), tarfile.REGTYPE),
                     ("initramfs-generated.img", b"generated ramdisk", tarfile.REGTYPE)]
            if include_kernel:
                items.append(("vmlinuz-generated", b"generated kernel", tarfile.REGTYPE))
            with archive_fixture(items) as archive:
                files, _, total = recovery.archive_files(archive)
                self.assertGreater(total, 0)
                recovery.validate_boot_entries(archive, files, "aaaa-bbbb", "@")
        check(entry)
        for changed in [entry.replace("aaaa-bbbb", "other-uuid"), entry.replace("subvol=@", "subvol=@other"),
                        entry.replace("subvol=@", "subvolid=256"), entry.replace("rootflags=subvol=@", "rootflags=subvol=@,subvol=@other")]:
            with self.subTest(entry=changed), self.assertRaises(ValueError):
                check(changed)
        with self.assertRaises(ValueError):
            check(entry, False)

    def test_configuration_requires_exact_root_efi_pair(self):
        if not hasattr(os, "O_NOFOLLOW"):
            self.enterContext(patch.object(recovery, "regular", lambda path, limit: path.open("rb")))
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "etc").mkdir()
            (root / "etc/shoal-release").write_text(json.dumps({"name": "Shoal OS"}))
            fstab = root / "etc/fstab"
            good = "UUID=aaaa-bbbb / btrfs defaults,subvol=@ 0 0\nUUID=EEEE-FFFF /boot vfat defaults 0 2\n"
            fstab.write_text(good)
            recovery.validate_fstab(root, "aaaa-bbbb", "EEEE-FFFF", "@")
            for changed in [good.replace("EEEE-FFFF", "another-efi"), good.replace("subvol=@", "subvolid=256"),
                            good + "UUID=other / btrfs subvol=@ 0 0\n"]:
                fstab.write_text(changed)
                with self.assertRaises(ValueError):
                    recovery.validate_fstab(root, "aaaa-bbbb", "EEEE-FFFF", "@")

    def test_layout_conflicts_are_refused_before_mutation(self):
        with self.assertRaises(ValueError):
            recovery.compatible_layout({"loader": 0}, [], {"loader/entries/a.conf": object()})
        with self.assertRaises(ValueError):
            recovery.compatible_layout({}, ["vmlinuz-generated"], {"vmlinuz-generated": object()})

    def test_efi_apply_restores_bytes_and_removes_only_observed_obsolete_files(self):
        if not hasattr(os, "O_NOFOLLOW"):
            self.enterContext(patch.object(recovery, "regular", lambda path, limit: path.open("rb")))
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / "loader/entries").mkdir(parents=True)
            (root / "loader/entries/old.conf").write_text("old")
            (root / "vmlinuz-generated").write_text("newer damaged kernel")
            with archive_fixture([("vmlinuz-generated", b"checkpoint kernel", tarfile.REGTYPE),
                                  ("loader/entries/new.conf", b"checkpoint entry", tarfile.REGTYPE)]) as archive:
                files, _, _ = recovery.archive_files(archive)
                with patch.object(recovery, "command"):
                    recovery.apply_efi(archive, files, root)
            self.assertEqual((root / "vmlinuz-generated").read_bytes(), b"checkpoint kernel")
            self.assertFalse((root / "loader/entries/old.conf").exists())
            self.assertEqual((root / "loader/entries/new.conf").read_bytes(), b"checkpoint entry")

    @unittest.skipUnless(hasattr(os, "O_NOFOLLOW"), "Linux descriptor boundaries")
    def test_regular_reader_refuses_symlink_and_fifo_without_blocking(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / "regular"
            source.write_bytes(b"generated")
            link = root / "link"
            link.symlink_to(source)
            fifo = root / "pipe"
            os.mkfifo(fifo)
            with self.assertRaises(OSError):
                recovery.regular(link, 100)
            with self.assertRaises(ValueError):
                recovery.regular(fifo, 100)


if __name__ == "__main__":
    unittest.main()
