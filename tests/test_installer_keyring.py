import importlib.util
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

try:
    spec = importlib.util.spec_from_file_location(
        "shoal_keyring_finalize", Path(__file__).resolve().parents[1] / "desktop/shoal-install-finalize.py")
    finalize = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(finalize)
except ModuleNotFoundError:
    finalize = None  # grp/pwd are POSIX-only; Linux CI exercises these tests.


@unittest.skipIf(finalize is None, "Requires the POSIX installer target")
class InstalledKeyringChecks(unittest.TestCase):
    def test_live_tmpfs_or_bind_keyring_is_rejected_before_initialization(self):
        path = Path("/etc/pacman.d/gnupg")
        for filesystem in ("tmpfs", "btrfs"):
            info = "83 27 0:75 / /etc/pacman.d/gnupg rw - " + filesystem + " fixture rw\n"
            with self.subTest(filesystem=filesystem), self.assertRaisesRegex(ValueError, "persistent"):
                finalize.require_persistent_keyring(path, info)

    def test_linked_keyring_is_rejected_without_reading_destination(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "keyring"
            path.symlink_to(Path(directory) / "absent-private-destination")
            with self.assertRaisesRegex(ValueError, "Linked"):
                finalize.require_persistent_keyring(path, "")

    def test_non_directory_keyring_is_rejected_without_replacing_file(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "keyring"
            path.write_text("preserve existing file")
            with self.assertRaisesRegex(ValueError, "Unprotected"):
                finalize.require_persistent_keyring(path, "")
            self.assertEqual(path.read_text(), "preserve existing file")

    def test_init_failure_never_populates_and_cleanup_preserves_original_failure(self):
        original = subprocess.CalledProcessError(17, "generated init failure")
        cleanup = subprocess.CalledProcessError(19, "generated cleanup failure")
        with patch.object(finalize.subprocess, "run", side_effect=[original, cleanup]) as run:
            with self.assertRaises(subprocess.CalledProcessError) as caught:
                finalize.initialize_keyring_commands()
        self.assertIs(caught.exception, original)
        self.assertEqual(run.call_count, 2)
        self.assertIn("--init", run.call_args_list[0].args[0])
        self.assertEqual(run.call_args_list[1].args[0][-2:], ["--kill", "all"])

    def test_populate_failure_is_not_reported_as_success(self):
        original = subprocess.TimeoutExpired("generated populate timeout", 180)
        with patch.object(finalize.subprocess, "run", side_effect=[None, original, None]) as run:
            with self.assertRaises(subprocess.TimeoutExpired) as caught:
                finalize.initialize_keyring_commands()
        self.assertIs(caught.exception, original)
        self.assertEqual(run.call_count, 3)

    def test_success_uses_only_packaged_vendors_and_cleans_target_home(self):
        with patch.object(finalize.subprocess, "run") as run:
            finalize.initialize_keyring_commands()
        self.assertEqual(run.call_count, 3)
        commands = [call.args[0] for call in run.call_args_list]
        self.assertEqual(commands[1][-3:], ["--populate", "archlinux", "cachyos"])
        self.assertEqual(commands[2], ["/usr/bin/gpgconf", "--homedir", "/etc/pacman.d/gnupg", "--kill", "all"])
        for call in run.call_args_list:
            self.assertNotIn("GNUPGHOME", call.kwargs["env"])
            self.assertTrue(call.kwargs["check"])

    def test_cleanup_failure_after_initialization_fails_installation(self):
        cleanup = subprocess.CalledProcessError(19, "generated cleanup failure")
        with patch.object(finalize.subprocess, "run", side_effect=[None, None, cleanup]):
            with self.assertRaises(subprocess.CalledProcessError) as caught:
                finalize.initialize_keyring_commands()
        self.assertIs(caught.exception, cleanup)


if __name__ == "__main__":
    unittest.main()
