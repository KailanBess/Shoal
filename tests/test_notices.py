import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("collect_notices", Path(__file__).resolve().parent.parent / "scripts/collect-notices.py")
notices = importlib.util.module_from_spec(spec)
spec.loader.exec_module(notices)


class NoticeChecks(unittest.TestCase):
    def test_inventory_retains_declared_licenses_and_does_not_claim_source_audit(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            desc = root / "var/lib/pacman/local/fixture-1-1/desc"
            desc.parent.mkdir(parents=True)
            desc.write_text("%NAME%\nfixture\n\n%VERSION%\n1-1\n\n%LICENSE%\nGPL-2.0-or-later\nMIT\n\n%URL%\nhttps://example.invalid/source\n")
            license_file = root / "usr/share/licenses/fixture/LICENSE"
            license_file.parent.mkdir(parents=True)
            license_file.write_text("fixture notice")
            result = notices.inventory(root, root / "inventory.json")
            self.assertEqual(result["packages"][0]["licenses"], ["GPL-2.0-or-later", "MIT"])
            self.assertEqual(result["packages"][0]["version"], "1-1")
            self.assertEqual(result["notices"][0]["path"], "usr/share/licenses/fixture/LICENSE")
            self.assertFalse(result["completeCorrespondingSourceAudit"])
            desc.write_text("%NAME%\nfixture\n")
            with self.assertRaises(ValueError):
                notices.inventory(root, root / "bad.json")


if __name__ == "__main__":
    unittest.main()
