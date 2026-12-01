import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("installed_observer", Path(__file__).resolve().parents[1] / "scripts/observe-installed.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
download_spec = importlib.util.spec_from_file_location("published_fixture", Path(__file__).resolve().parents[1] / "scripts/download-published-fixture.py")
download = importlib.util.module_from_spec(download_spec)
download_spec.loader.exec_module(download)


class InstalledObserverChecks(unittest.TestCase):
    def test_guest_fat_label_respects_filesystem_limit(self):
        import re
        source = (Path(__file__).resolve().parents[1] / "scripts/install-lab.sh").read_text()
        labels = re.findall(r"mkfs\.fat[^\n]+ -n ([A-Z0-9_]+) ", source)
        self.assertEqual(len(labels), 1)
        self.assertLessEqual(len(labels[0].encode("ascii")), 11)

    def test_public_fixture_refuses_unreviewed_release_path_and_hash(self):
        import copy
        import json
        receipt = json.loads((Path(__file__).resolve().parents[1] / "docs/evidence/preview2-public-download.json").read_text())
        self.assertEqual(download.validate_receipt(receipt), "shoal-2026.11.30-x86_64.iso")
        for field, value in [("tag", "other-release"), ("imageSha256", "0" * 64)]:
            changed = {**receipt, field: value}
            with self.assertRaises(ValueError):
                download.validate_receipt(changed)
        changed = copy.deepcopy(receipt)
        changed["parts"][0]["name"] = "../outside.iso"
        with self.assertRaises(ValueError):
            download.validate_receipt(changed)

    def test_refuses_existing_output_and_images_outside_checkout(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            (project / "out").mkdir()
            image = project / "out/fixture.iso"
            image.write_bytes(b"fixture")
            selected, output = module.guarded_paths(project, image, project / "reports/new")
            self.assertEqual(selected, image.resolve())
            output.mkdir(parents=True)
            with self.assertRaises(ValueError):
                module.guarded_paths(project, image, output)
            outside = project / "outside.iso"
            outside.write_bytes(b"fixture")
            with self.assertRaises(ValueError):
                module.guarded_paths(project, outside, project / "reports/other")

    def test_failure_marker_wins_over_success_marker(self):
        with tempfile.TemporaryDirectory() as directory:
            serial = Path(directory) / "serial.log"
            serial.write_text("SHOAL_LAB_BOOT_FAILED line=17\nexpected-success")
            with self.assertRaises(RuntimeError):
                module.wait_marker(None, serial, "expected-success", 1)

    def test_marker_is_required_even_after_guest_exits(self):
        class Process:
            def poll(self):
                return 0
        with tempfile.TemporaryDirectory() as directory:
            serial = Path(directory) / "serial.log"
            serial.write_text("ordinary kernel output")
            with self.assertRaises(RuntimeError):
                module.wait_marker(Process(), serial, "expected-success", 1)

    def test_firmware_shell_is_reported_without_waiting_guest_deadline(self):
        with tempfile.TemporaryDirectory() as directory:
            serial = Path(directory) / "serial.log"
            serial.write_text("UEFI Interactive Shell v2.2\nShell>")
            with self.assertRaisesRegex(RuntimeError, "firmware shell"):
                module.wait_marker(None, serial, "expected-success", 1500)


if __name__ == "__main__":
    unittest.main()
