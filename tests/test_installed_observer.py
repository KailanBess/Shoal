import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("installed_observer", Path(__file__).resolve().parents[1] / "scripts/observe-installed.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class InstalledObserverChecks(unittest.TestCase):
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


if __name__ == "__main__":
    unittest.main()
