import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location("kernel_transition", Path(__file__).resolve().parents[1] / "scripts/check-kernel-transition.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class KernelTransitionEvidence(unittest.TestCase):
    def test_only_an_actual_changed_kernel_and_matching_reboot_can_pass(self):
        before = {"beforeRunningKernel": "generated-old", "expectedKernel": "generated-new", "kernelTransitionAvailable": True, "changedPackages": ["generated-kernel 2"]}
        after = {"kernel": "generated-new", "kernelTransitionObserved": True, "changedPackageCount": 1}
        self.assertEqual(module.verify(before, after, "generated-old")["afterKernel"], "generated-new")
        for first, final in [(dict(before, kernelTransitionAvailable=False), after), (dict(before, expectedKernel="generated-old"), after), (before, dict(after, kernel="generated-old")), (before, dict(after, kernelTransitionObserved=False)), (before, dict(after, changedPackageCount=0)), (dict(before, changedPackages=[]), after)]:
            with self.subTest(first=first, final=final), self.assertRaises(ValueError):
                module.verify(first, final, "generated-old")
