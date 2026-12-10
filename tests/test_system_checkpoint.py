import importlib.util
import os
import subprocess
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("shoal_system", Path(__file__).resolve().parents[1] / "desktop/shoal-system.py")
system = importlib.util.module_from_spec(spec)
spec.loader.exec_module(system)


class SystemCheckpointChecks(unittest.TestCase):
    def test_successful_pacman_exit_cannot_hide_failed_boot_validation(self):
        record = {'state': 'starting'}
        def failed_boot():
            raise subprocess.CalledProcessError(1, ['/generated/helper', '--check'])
        self.assertEqual(system.finish_transaction(record, 0, failed_boot), 74)
        self.assertEqual(record['state'], 'boot-verification-failed')
        self.assertEqual(record['packageExitCode'], 0)
        self.assertEqual(record['bootValidation'], 'failed-do-not-reboot-until-repaired')
        record = {'state': 'starting'}
        self.assertEqual(system.finish_transaction(record, 0, lambda: 'verified-current-kernel-entries'), 0)
        self.assertEqual(record['state'], 'completed')
        self.assertEqual(system.finish_transaction(record, 1, lambda: self.fail('Failed transaction must not qualify boot')), 1)
    def test_reviewed_single_package_operations_delegate_normal_pacman_semantics(self):
        self.assertEqual(system.transaction_command('install', 'extra/konsole'),
                         ['/usr/bin/pacman', '--sync', '--refresh', '--sysupgrade', '--', 'extra/konsole'])
        self.assertEqual(system.transaction_command('remove', 'fileorganizer-shoal'),
                         ['/usr/bin/pacman', '--remove', '--', 'fileorganizer-shoal'])
        self.assertEqual(system.transaction_command('upgrade'), ['/usr/bin/pacman', '--sync', '--refresh', '--sysupgrade'])
        self.assertIsNone(system.transaction_command('checkpoint'))
        self.assertIsNone(system.transaction_command('status'))

    def test_package_requests_reject_options_extra_targets_and_unreviewed_identifiers(self):
        for action, target in [('install', None), ('install', 'konsole'), ('install', 'extra/--noconfirm'),
                               ('install', 'extra/konsole extra/bash'), ('install', 'extra/../bash'),
                               ('install', 'extra/bash\n--noconfirm'), ('install', '/extra/bash'),
                               ('install', 'extra/bash/more'), ('remove', 'extra/bash'), ('remove', '-Rns'),
                               ('remove', 'bash pacman'), ('remove', None), ('upgrade', 'extra/bash'),
                               ('status', 'bash'), ('checkpoint', 'bash'), ('unsupported', None)]:
            with self.subTest(action=action, target=target), self.assertRaises(ValueError):
                system.transaction_command(action, target)

    def test_failed_unmount_keeps_mount_tree_and_never_recursively_cleans(self):
        import subprocess
        with tempfile.TemporaryDirectory() as directory:
            observed = []
            def command(arguments):
                if arguments[0].endswith("umount"):
                    raise subprocess.CalledProcessError(32, arguments)
                return ""
            with patch.object(system, "command", side_effect=command):
                with self.assertRaises(subprocess.CalledProcessError):
                    with system.mounted_top("/dev/generated-fixture", directory) as top:
                        observed.append(top)
                        (top / "keep-generated-data").write_text("preserve after unmount failure")
            self.assertTrue(observed[0].exists())
            self.assertEqual((observed[0] / "keep-generated-data").read_text(), "preserve after unmount failure")

    def test_separate_package_database_cannot_be_omitted_from_root_checkpoint(self):
        mount = {"fstype": "btrfs", "target": "/", "source": "/dev/vda2[/@]", "fsroot": "/@"}
        observation = {"root": mount, "liveSession": False, "packageDatabase": {**mount, "target": "/var"},
                       "systemPrograms": mount, "systemConfiguration": mount}
        with self.assertRaises(ValueError):
            system.checkpoint(observation)

    def test_nested_or_wrong_filesystem_home_is_refused_before_mount(self):
        import copy
        mount = {"fstype": "btrfs", "target": "/", "source": "/dev/vda2[/@]", "fsroot": "/@", "uuid": "aaaa-bbbb"}
        observation = {"root": mount, "liveSession": False, "packageDatabase": mount, "systemPrograms": mount, "systemConfiguration": mount,
                       "boot": {"target": "/boot", "fstype": "vfat", "uuid": "EEEE-FFFF"},
                       "home": {"target": "/home", "fstype": "btrfs", "uuid": "aaaa-bbbb", "fsroot": "/@home"}}
        for key, value in [('fsroot', '/@/home'), ('uuid', 'another-home'), ('fstype', 'ext4')]:
            changed = copy.deepcopy(observation)
            changed['home'][key] = value
            with self.subTest(key=key), patch.object(system, 'mounted_top') as mount_top:
                with self.assertRaises(ValueError):
                    system.checkpoint(changed)
                mount_top.assert_not_called()

    def test_captured_transient_lock_is_removed_only_for_exact_checkpoint_pid(self):
        with tempfile.TemporaryDirectory() as directory:
            snapshot = Path(directory)
            captured = snapshot / "var/lib/pacman/db.lck"
            captured.parent.mkdir(parents=True)
            captured.write_text("another transaction")
            with self.assertRaises(ValueError):
                system.remove_captured_lock(snapshot)
            self.assertEqual(captured.read_text(), "another transaction")
            captured.write_text(str(os.getpid()) + "\n")
            system.remove_captured_lock(snapshot)
            self.assertFalse(captured.exists())

    def test_installed_root_refuses_live_unexpected_device_and_filesystem(self):
        accepted = {"fstype": "btrfs", "target": "/", "source": "/dev/mapper/root[/@]", "fsroot": "/@"}
        self.assertEqual(system.installed_root(accepted, False), "/dev/mapper/root")
        for root, live in [(accepted, True), ({**accepted, "fstype": "overlay"}, False),
                           ({**accepted, "source": "//remote/root"}, False),
                           ({**accepted, "source": "/dev/../etc/passwd"}, False),
                           ({**accepted, "target": "/somewhere"}, False)]:
            with self.assertRaises(ValueError):
                system.installed_root(root, live)

    def test_record_is_atomic_and_refuses_preexisting_temporary_file(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "checkpoint.json"
            system.write_record(path, {"state": "complete"})
            before = path.read_bytes()
            path.with_name("checkpoint.json.new").write_text("existing incomplete operation")
            with self.assertRaises(FileExistsError):
                system.write_record(path, {"state": "broken"})
            self.assertEqual(path.read_bytes(), before)

    @unittest.skipUnless(hasattr(os, "O_NOFOLLOW"), "Requires Linux no-follow lock flags")
    def test_package_lock_never_removes_another_owner(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "db.lck"
            path.write_text("existing transaction")
            with self.assertRaises(FileExistsError):
                with system.package_database_lock(path):
                    self.fail("Must not acquire another transaction lock")
            self.assertEqual(path.read_text(), "existing transaction")
            path.unlink()
            with system.package_database_lock(path):
                path.unlink()
                replacement = Path(directory) / "replacement"
                replacement.write_text("different owner")
                replacement.replace(path)
            self.assertEqual(path.read_text(), "different owner")


if __name__ == "__main__":
    unittest.main()
