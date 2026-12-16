import importlib.util
from pathlib import Path
import tempfile
import unittest

project = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('installer_linkage', project / 'scripts/verify-installer-linkage.py')
linkage = importlib.util.module_from_spec(spec)
spec.loader.exec_module(linkage)


class InstallerLinkageChecks(unittest.TestCase):
    def test_missing_soname_is_not_a_successful_loader_observation(self):
        self.assertEqual(linkage.missing_libraries('libkpmcore.so.13 => not found\n  libQt6Core.so.6 => /usr/lib/libQt6Core.so.6 (0x123)\n'), ['libkpmcore.so.13'])
        self.assertEqual(linkage.missing_libraries('libc.so.6 => /usr/lib/libc.so.6 (0x123)\n'), [])

    def test_target_set_requires_main_and_native_modules_and_refuses_writable_candidates(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            main = root / 'usr/bin/calamares'
            main.parent.mkdir(parents=True)
            main.write_bytes(b'\x7fELFgenerated')
            with self.assertRaises(ValueError):
                linkage.targets(root)
            welcome = root / 'usr/lib/calamares/modules/welcome/libcalamares_viewmodule_welcome.so'
            welcome.parent.mkdir(parents=True)
            welcome.write_bytes(b'\x7fELFgenerated welcome')
            with self.assertRaises(ValueError):
                linkage.targets(root)  # A GUI without partition support cannot pass.
            module = root / 'usr/lib/calamares/modules/partition/libcalamares_viewmodule_partition.so'
            module.parent.mkdir(parents=True)
            module.write_bytes(b'\x7fELFgenerated module')
            self.assertEqual(len(linkage.targets(root)), 3)
            module.chmod(0o666)
            with self.assertRaises(ValueError):
                linkage.targets(root)
