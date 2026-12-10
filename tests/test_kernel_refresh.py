import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('kernel_refresh', Path(__file__).resolve().parents[1] / 'desktop/shoal-kernel-refresh.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class KernelRefreshChecks(unittest.TestCase):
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
