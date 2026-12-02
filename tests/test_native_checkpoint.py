import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('native_checkpoint', Path(__file__).resolve().parents[1] / 'scripts/check-native-checkpoint.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class NativeCheckpointGuestChecks(unittest.TestCase):
    def test_private_installed_guest_is_required_before_mounting(self):
        good = (0, 'SHOAL_CALAMARES_LAB', 40 * 1024**3, False)
        module.require_private_guest(*good)
        for changed in ((1000, good[1], good[2], False), (0, 'OWNER_DISK', good[2], False),
                        (0, good[1], 32 * 1024**3, False), (0, good[1], good[2], True)):
            with self.subTest(guest=changed), self.assertRaises(ValueError):
                module.require_private_guest(*changed)


if __name__ == '__main__':
    unittest.main()
