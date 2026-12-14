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
    machine_id = '0123456789abcdef0123456789abcdef'
    kernel_version = '7.3.5-2-cachyos'

    def test_archive_root_is_counted_once_and_cannot_hide_unbounded_members(self):
        with archive_fixture([('.', b'', tarfile.DIRTYPE), ('./', b'', tarfile.DIRTYPE)]) as archive:
            with self.assertRaises(ValueError):
                recovery.archive_files(archive)
        with patch.object(recovery, 'MAX_FILES', 3):
            items = [('.', b'', tarfile.DIRTYPE), ('loader', b'', tarfile.DIRTYPE), ('loader/entries', b'', tarfile.DIRTYPE)]
            with archive_fixture(items) as archive:
                self.assertEqual(recovery.archive_files(archive)[1], ['loader', 'loader/entries'])
            with archive_fixture(items + [('loader/extra', b'', tarfile.DIRTYPE)]) as archive:
                with self.assertRaises(ValueError):
                    recovery.archive_files(archive)

    def test_directory_payloads_are_refused_including_the_archive_root(self):
        for name in ('.', 'loader'):
            member = tarfile.TarInfo(name)
            member.type, member.size = tarfile.DIRTYPE, 1
            with self.subTest(name=name), self.assertRaises(ValueError):
                recovery.archive_files([member])

    def native_items(self, options=None, identity=None):
        identity = identity or self.machine_id
        prefix = self.machine_id + '/' + self.kernel_version
        arguments = 'root=UUID=aaaa-bbbb rw rootflags=subvol=/@'
        entry = ('title Native Shoal\nmachine-id ' + identity + '\nlinux /' + prefix + '/linux\ninitrd /' + prefix + '/initrd\noptions ' +
                 (options or (arguments + ' ' + arguments)) + '\n')
        return [('loader/entries/native.conf', entry.encode(), tarfile.REGTYPE),
                (prefix + '/linux', b'checkpoint native kernel', tarfile.REGTYPE),
                (prefix + '/initrd', b'checkpoint native initrd', tarfile.REGTYPE)]

    def test_native_paths_require_the_exact_checkpoint_machine_id(self):
        prefix = self.machine_id + '/' + self.kernel_version
        for name in (self.machine_id, prefix, prefix + '/linux', prefix + '/initrd'):
            self.assertEqual(recovery.boot_name(name, self.machine_id), name)
            with self.assertRaises(ValueError):
                recovery.boot_name(name)
            with self.assertRaises(ValueError):
                recovery.boot_name(name, 'f' * 32)
        for tail in ('/unexpected', '/linux/child', '/../linux'):
            with self.assertRaises(ValueError):
                recovery.boot_name(prefix + tail, self.machine_id)

    def test_native_archive_accepts_identical_options_but_rejects_conflicts(self):
        with archive_fixture(self.native_items()) as archive:
            files, _, _ = recovery.archive_files(archive, self.machine_id)
            recovery.validate_boot_entries(archive, files, 'aaaa-bbbb', '@', self.machine_id)
        for options in ('root=UUID=aaaa-bbbb root=UUID=other rootflags=subvol=/@',
                        'root=UUID=aaaa-bbbb rootflags=subvol=/@ rootflags=subvol=@other'):
            with archive_fixture(self.native_items(options=options)) as archive, self.assertRaises(ValueError):
                files, _, _ = recovery.archive_files(archive, self.machine_id)
                recovery.validate_boot_entries(archive, files, 'aaaa-bbbb', '@', self.machine_id)
        with archive_fixture(self.native_items(identity='f' * 32)) as archive, self.assertRaises(ValueError):
            files, _, _ = recovery.archive_files(archive, self.machine_id)
            recovery.validate_boot_entries(archive, files, 'aaaa-bbbb', '@', self.machine_id)

    def test_native_namespace_directory_and_payload_types_are_enforced(self):
        prefix = self.machine_id + '/' + self.kernel_version
        for name, kind in ((self.machine_id, tarfile.REGTYPE), (prefix, tarfile.REGTYPE), (prefix + '/linux', tarfile.DIRTYPE)):
            with archive_fixture([(name, b'fixture', kind)]) as archive, self.assertRaises(ValueError):
                recovery.archive_files(archive, self.machine_id)

    def test_native_efi_restore_writes_verified_nested_payloads(self):
        if not hasattr(os, 'O_NOFOLLOW'):
            self.enterContext(patch.object(recovery, 'regular', lambda path, limit: path.open('rb')))
        with tempfile.TemporaryDirectory() as directory:
            boot = Path(directory)
            prefix = boot / self.machine_id / self.kernel_version
            prefix.mkdir(parents=True)
            (prefix / 'linux').write_bytes(b'newer damaged kernel')
            (prefix / 'initrd').write_bytes(b'newer ramdisk')
            with archive_fixture(self.native_items()) as archive:
                files, _, _ = recovery.archive_files(archive, self.machine_id)
                recovery.validate_boot_entries(archive, files, 'aaaa-bbbb', '@', self.machine_id)
                with patch.object(recovery, 'command'):
                    recovery.apply_efi(archive, files, boot, self.machine_id)
            self.assertEqual((prefix / 'linux').read_bytes(), b'checkpoint native kernel')
            self.assertEqual((prefix / 'initrd').read_bytes(), b'checkpoint native initrd')

    def test_foreign_native_namespace_is_refused_before_any_restore_write(self):
        with tempfile.TemporaryDirectory() as directory:
            boot = Path(directory)
            own = boot / self.machine_id / self.kernel_version
            foreign = boot / ('f' * 32) / self.kernel_version
            own.mkdir(parents=True)
            foreign.mkdir(parents=True)
            (own / 'linux').write_bytes(b'current own kernel')
            (foreign / 'linux').write_bytes(b'foreign kernel')
            with archive_fixture(self.native_items()) as archive:
                files, _, _ = recovery.archive_files(archive, self.machine_id)
                with patch.object(recovery, 'command'), self.assertRaises(ValueError):
                    recovery.apply_efi(archive, files, boot, self.machine_id)
            self.assertEqual((own / 'linux').read_bytes(), b'current own kernel')
            self.assertEqual((foreign / 'linux').read_bytes(), b'foreign kernel')
            self.assertFalse((own / 'initrd').exists())

    def test_checkpoint_machine_id_is_bounded_and_legacy_missing_is_allowed(self):
        if not hasattr(os, 'O_NOFOLLOW'):
            self.enterContext(patch.object(recovery, 'regular', lambda path, limit: path.open('rb')))
        with tempfile.TemporaryDirectory() as directory:
            snapshot = Path(directory)
            (snapshot / 'etc').mkdir()
            self.assertIsNone(recovery.checkpoint_machine_id(snapshot))
            machine = snapshot / 'etc/machine-id'
            machine.write_text(self.machine_id + '\n')
            self.assertEqual(recovery.checkpoint_machine_id(snapshot), self.machine_id)
            machine.write_text('uninitialized\n')
            with self.assertRaises(ValueError):
                recovery.checkpoint_machine_id(snapshot)

    def test_review_uses_current_nonreplaying_readonly_mount_and_restore_is_explicit_writable(self):
        self.assertEqual(recovery.root_mount_options(False), 'ro,rescue=nologreplay,subvolid=5,nodev,nosuid,noexec')
        self.assertEqual(recovery.root_mount_options(True), 'rw,subvolid=5,nodev,nosuid,noexec')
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
                        entry.replace("subvol=@", "subvolid=256"), entry.replace("rootflags=subvol=@", "rootflags=subvol=@,subvol=@other"),
                        'options root=UUID=aaaa-bbbb rootflags=subvol=@\n',
                        entry.replace('linux /vmlinuz-generated\n', ''), entry.replace('initrd /initramfs-generated.img\n', ''),
                        entry + 'efi /vmlinuz-generated\n']:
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
            good = "UUID=aaaa-bbbb / btrfs defaults,subvol=@ 0 0\nUUID=EEEE-FFFF /boot vfat defaults 0 2\nUUID=aaaa-bbbb /home btrfs defaults,subvol=@home 0 0\n"
            fstab.write_text(good)
            recovery.validate_fstab(root, "aaaa-bbbb", "EEEE-FFFF", "@", "aaaa-bbbb")
            for changed in [good.replace("EEEE-FFFF", "another-efi"), good.replace("subvol=@", "subvolid=256"),
                            good + "UUID=other / btrfs subvol=@ 0 0\n", good.replace('subvol=@home', 'subvol=@/home'),
                            good.replace('UUID=aaaa-bbbb /home', 'UUID=another-home /home'),
                            good.replace('subvol=@home', 'subvolid=257')]:
                fstab.write_text(changed)
                with self.assertRaises(ValueError):
                    recovery.validate_fstab(root, "aaaa-bbbb", "EEEE-FFFF", "@", "aaaa-bbbb")

    def test_checkpoint_metadata_requires_disjoint_top_level_home(self):
        import copy
        identifier = '20261130T230000Z-abcdef123456'
        value = {'schemaVersion': 2, 'id': identifier, 'state': 'complete', 'rootSnapshot': 'root', 'bootArchive': 'boot.tar',
                 'bootSha256': 'a' * 64, 'mounts': {
                     'root': {'fstype': 'btrfs', 'target': '/', 'uuid': 'aaaa-bbbb', 'fsroot': '/@'},
                     'boot': {'fstype': 'vfat', 'target': '/boot', 'uuid': 'EEEE-FFFF'},
                     'home': {'fstype': 'btrfs', 'target': '/home', 'uuid': 'aaaa-bbbb', 'fsroot': '/@home'}}}
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary) / identifier
            directory.mkdir()
            def check(candidate):
                (directory / 'checkpoint.json').write_text(json.dumps(candidate))
                # This tests the metadata contract; root ownership is a separate
                # runtime guard and the CI test process is deliberately unprivileged.
                with patch.object(recovery, 'private'):
                    return recovery.checkpoint_record(directory, identifier, 'aaaa-bbbb', 'EEEE-FFFF')
            if not hasattr(os, 'O_NOFOLLOW'):
                self.enterContext(patch.object(recovery, 'regular', lambda path, limit: path.open('rb')))
            self.assertEqual(check(value)[1], '@')
            for key, replacement in [('fsroot', '/@/home'), ('uuid', 'another-home'), ('fstype', 'ext4')]:
                changed = copy.deepcopy(value)
                changed['mounts']['home'][key] = replacement
                with self.subTest(key=key), self.assertRaises(ValueError):
                    check(changed)

    @unittest.skipIf(os.name == 'nt', 'FAT leaf-length boundary is exercised on Linux')
    def test_long_valid_leaf_uses_a_short_sibling_temporary_file(self):
        with tempfile.TemporaryDirectory() as directory:
            destination = Path(directory) / ('vmlinuz-' + 'x' * 232)
            self.assertEqual(len(destination.name), 240)
            self.assertEqual(recovery.boot_name(destination.name), destination.name)
            recovery.copy_member(io.BytesIO(b'generated kernel'), destination, len(b'generated kernel'))
            self.assertEqual(destination.read_bytes(), b'generated kernel')
            self.assertEqual([path.name for path in Path(directory).iterdir()], [destination.name])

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

    def test_current_boot_entropy_seed_is_preserved_and_missing_seed_is_not_rewound(self):
        if not hasattr(os, 'O_NOFOLLOW'):
            self.enterContext(patch.object(recovery, 'regular', lambda path, limit: path.open('rb')))
        for current in (b'current generated entropy', None):
            with self.subTest(current=current), tempfile.TemporaryDirectory() as directory:
                boot = Path(directory)
                (boot / 'loader').mkdir()
                seed = boot / 'loader/random-seed'
                if current is not None:
                    seed.write_bytes(current)
                with archive_fixture([('vmlinuz-generated', b'checkpoint kernel', tarfile.REGTYPE),
                                      ('loader/random-seed', b'old checkpoint entropy', tarfile.REGTYPE)]) as archive:
                    files, _, _ = recovery.archive_files(archive)
                    with patch.object(recovery, 'command'):
                        recovery.apply_efi(archive, files, boot)
                self.assertEqual((boot / 'vmlinuz-generated').read_bytes(), b'checkpoint kernel')
                if current is None:
                    self.assertFalse(seed.exists())
                else:
                    self.assertEqual(seed.read_bytes(), current)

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
