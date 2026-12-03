import importlib.util
from pathlib import Path
import subprocess
import sys
import unittest

project = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('native_fixture', project / 'scripts/calamares-native-recovery.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class NativeRecoveryVmChecks(unittest.TestCase):
    def test_damage_requires_private_installed_guest_and_restore_requires_live_guest(self):
        for action in ('prepare', 'record', 'mutate', 'verify'):
            module.require_private_guest(0, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, False, action)
            with self.assertRaises(ValueError):
                module.require_private_guest(0, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, True, action)
        module.require_private_guest(0, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, True, 'restore')
        for args in ((1000, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, True, 'restore'),
                     (0, 'OWNER_DISK', 40 * 1024**3, True, 'restore'),
                     (0, 'SHOAL_CALAMARES_LAB', 32 * 1024**3, True, 'restore'),
                     (0, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, False, 'restore'),
                     (0, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, False, 'unknown')):
            with self.subTest(args=args), self.assertRaises(ValueError):
                module.require_private_guest(*args)

    def test_native_mode_refuses_missing_install_or_online_combination_before_disk_creation(self):
        for flags in (['--native-recovery'], ['--install', '--native-recovery', '--online-upgrade']):
            result = subprocess.run([sys.executable, str(project / 'scripts/observe-calamares.py'),
                                     'not-an-image.iso', 'not-an-output', *flags],
                                    capture_output=True, text=True, timeout=10)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn('Native recovery requires actual disposable Calamares installation', result.stderr)


if __name__ == '__main__':
    unittest.main()
