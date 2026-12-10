import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('native_inventory', Path(__file__).resolve().parents[1] / 'scripts/audit-native-inventory.py')
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)


class InventoryChecks(unittest.TestCase):
    def group(self, fixed='2-1', status='Fixed'):
        return {'name': 'AVG-1', 'packages': ['generated'], 'status': status,
                'affected': '1-1', 'fixed': fixed, 'issues': ['CVE-2026-12345'], 'severity': 'High'}

    def test_no_fixed_bound_or_no_match_cannot_become_an_all_clear(self):
        result = audit.compare({'generated': '100-1', 'linux-cachyos': '7-1', 'unmatched': '1'},
                               [self.group(None, 'Not affected')])
        self.assertEqual(result['matches'][0]['classification'], 'requires-upstream-review-no-fixed-bound')
        self.assertIn('unmatched', result['packagesWithoutExactTrackerMatches'])
        self.assertEqual(result['distributionVariantsRequiringReview'][0]['package'], 'linux-cachyos')
        self.assertFalse(result['completeVulnerabilityAudit'])
        self.assertFalse(result['releaseApproved'])

    def test_fixed_bound_uses_native_ordering_and_never_assumes_older_unaffected(self):
        for order, classification in [(-1, 'installed-before-tracker-fixed-version'), (0, 'at-or-after-tracker-fixed-version'), (1, 'at-or-after-tracker-fixed-version')]:
            calls = []
            def compare(left, right):
                calls.append((left, right))
                return order
            result = audit.compare({'generated': '1:1.0-1'}, [self.group()], compare)
            self.assertEqual(calls, [('1:1.0-1', '2-1')])
            self.assertEqual(result['matches'][0]['classification'], classification)

    def test_malformed_inventory_and_tracker_fail_instead_of_silently_skipping(self):
        for text in ('', 'generated 1\ngenerated 2', 'generated 1 extra', '../bad 1'):
            with self.assertRaises(ValueError):
                audit.inventory(text)
        for groups in ([], {}, [dict(self.group(), fixed='--help')], [dict(self.group(), packages='generated')]):
            with self.assertRaises(ValueError):
                audit.compare({'generated': '1'}, groups)
