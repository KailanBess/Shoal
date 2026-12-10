import importlib.util
import hashlib
import os
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('kernel_refresh', Path(__file__).resolve().parents[1] / 'desktop/shoal-kernel-refresh.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class KernelRefreshChecks(unittest.TestCase):
    def test_native_command_uses_the_installed_esp_not_an_xbootldr_partition(self):
        command = module.kernel_command('add', '7.3.7-2-cachyos', '/generated/kernel')
        self.assertIn('--esp-path=/boot', command)
        self.assertFalse(any(value.startswith('--boot-path=') for value in command))
        self.assertEqual(command[-3:], ['add', '7.3.7-2-cachyos', '/generated/kernel'])
        with self.assertRaises(ValueError):
            module.kernel_command('arbitrary', '7.3.7-2-cachyos')

    def kernels(self):
        return {'linux-cachyos': ('7.3.7-2-cachyos', '/generated/main'),
                'linux-cachyos-lts': ('6.18.66-2-cachyos-lts', '/generated/lts')}

    def test_old_entries_survive_until_both_new_payloads_are_verified(self):
        calls = []
        def verify():
            calls.append('verify')
        module.maintain(self.kernels(), {'7.3.5-2-cachyos'}, lambda *args: calls.append(args), verify)
        self.assertEqual([item if item == 'verify' else item[0] for item in calls], ['add', 'add', 'verify', 'remove', 'verify'])
        calls.clear()
        def fail():
            raise ValueError('generated payload mismatch')
        with self.assertRaises(ValueError):
            module.maintain(self.kernels(), {'7.3.5-2-cachyos'}, lambda *args: calls.append(args), fail)
        self.assertTrue(all(item[0] == 'add' for item in calls))

    def test_invalid_or_current_cleanup_and_missing_kernel_refuse_before_writes(self):
        for stale in ({'../outside'}, {'--help'}, {'7..3'}, {'7.3.7-2-cachyos'}):
            calls = []
            with self.assertRaises(ValueError):
                module.maintain(self.kernels(), stale, lambda *args: calls.append(args), lambda: None)
            self.assertEqual(calls, [])
        with self.assertRaises(ValueError):
            module.maintain({}, set(), lambda *args: self.fail('Unexpected mutation'), lambda: None)


@unittest.skipUnless(os.name == 'posix' and hasattr(os, 'geteuid') and os.geteuid() == 0, 'Requires generated root-owned Linux fixtures')
class ProtectedBootPayloadChecks(unittest.TestCase):
    def test_foreign_references_symlinks_hash_mismatch_and_extra_payload_are_refused(self):
        spec = importlib.util.spec_from_file_location('kernel_boot_validator', Path(__file__).resolve().parents[1] / 'desktop/shoal-install-finalize.py')
        validator = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(validator)
        with tempfile.TemporaryDirectory(prefix='shoal-kernel-test-', dir='/run') as temporary:
            boot = Path(temporary)
            machine, version = 'a' * 32, '7.3.7-2-cachyos'
            directory = boot / machine / version
            directory.mkdir(parents=True)
            entries = boot / 'loader/entries'
            entries.mkdir(parents=True)
            (directory / 'linux').write_bytes(b'generated kernel bytes')
            (directory / 'initrd').write_bytes(b'generated initrd bytes')
            entry = entries / (machine + '-' + version + '.conf')
            text = 'linux /' + machine + '/' + version + '/linux\ninitrd /' + machine + '/' + version + '/initrd\noptions root=UUID=generated rootflags=subvol=/@\n'
            entry.write_text(text)
            digest = hashlib.sha256((directory / 'linux').read_bytes()).hexdigest()
            module.validate_entry(validator, boot, machine, version, 'root=UUID=generated rootflags=subvol=/@', digest)
            with self.assertRaises(ValueError):
                module.validate_entry(validator, boot, machine, version, 'root=UUID=generated rootflags=subvol=/@', '0' * 64)
            entry.write_text(text.replace('linux /' + machine, 'linux /' + 'b' * 32))
            with self.assertRaises(ValueError):
                module.validate_entry(validator, boot, machine, version, 'root=UUID=generated rootflags=subvol=/@')
            entry.write_text(text)
            (directory / 'linux').unlink()
            (directory / 'linux').symlink_to(entry)
            with self.assertRaises(ValueError):
                module.validate_entry(validator, boot, machine, version, 'root=UUID=generated rootflags=subvol=/@')
            (directory / 'linux').unlink()
            (directory / 'linux').write_bytes(b'generated kernel bytes')
            (directory / 'unrecognized').write_bytes(b'must survive')
            with self.assertRaises(ValueError):
                module.validate_entry(validator, boot, machine, version, 'root=UUID=generated rootflags=subvol=/@')
            self.assertEqual((directory / 'unrecognized').read_bytes(), b'must survive')
