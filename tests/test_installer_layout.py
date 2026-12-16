import importlib.util
from pathlib import Path
import unittest
from unittest.mock import patch

project = Path(__file__).resolve().parents[1]
try:
    spec = importlib.util.spec_from_file_location('layout_finalizer', project / 'desktop/shoal-install-finalize.py')
    finalize = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(finalize)
except ModuleNotFoundError:
    finalize = None

ROOT = '31 0 0:42 /@ / rw,relatime - btrfs /dev/vda2 rw\n'
HOME = '32 31 0:43 /@home /home rw - btrfs /dev/vda2 rw\n'
BOOT = '33 31 8:1 / /boot rw - vfat /dev/vda1 rw\n'
VALID = ROOT + HOME + BOOT


@unittest.skipIf(finalize is None, 'Installer hook uses Linux account modules')
class InstallerLayoutChecks(unittest.TestCase):
    def test_real_mount_layout_contract_and_unsupported_targets(self):
        self.assertEqual(finalize.require_target_layout(VALID)['rootSubvolume'], '@')
        invalid = [
            VALID.replace(' - btrfs ', ' - ext4 ', 1),
            VALID.replace(' /@ / ', ' / / '),
            VALID.replace(' /@ / ', ' /@home / '),
            VALID.replace('/@home /home', '/@/home /home'),
            ROOT + HOME.replace('/dev/vda2', '/dev/vdb2') + BOOT,
            ROOT + HOME,
            VALID + ROOT,
            ROOT + HOME + BOOT.replace(' rw - ', ' ro - '),
            VALID + '34 31 0:44 /@packages /var/lib/pacman rw - btrfs /dev/vda2 rw\n',
            VALID + '34 31 0:44 /@programs /usr rw - btrfs /dev/vda2 rw\n',
        ]
        for text in invalid:
            with self.subTest(text=text), self.assertRaises(ValueError):
                finalize.require_target_layout(text)

    def test_ext4_cannot_mutate_target_or_publish_completion(self):
        unsupported = VALID.replace(' - btrfs ', ' - ext4 ', 1)
        with patch.object(finalize, 'read_target_mountinfo', return_value=unsupported), \
                patch.object(finalize, 'write_target') as write, \
                patch.object(finalize, 'drop') as drop, \
                patch.object(finalize.pwd, 'getpwall', return_value=[]) as accounts, \
                patch.object(finalize.subprocess, 'run') as run:
            for operation in (finalize.prepare, lambda: finalize.finish({'version': '0.1.0-preview.3'})):
                with self.assertRaisesRegex(ValueError, 'Btrfs'):
                    operation()
            write.assert_not_called()
            drop.assert_not_called()
            accounts.assert_not_called()
            run.assert_not_called()
