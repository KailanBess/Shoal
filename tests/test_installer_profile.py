import importlib.util
import json
from pathlib import Path
import shutil
import tempfile
import unittest

project = Path(__file__).resolve().parents[1]


def load_module(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


installer = load_module("shoal_installer", project / "desktop/shoal-installer.py")
# grp/pwd are POSIX-only; target guard is exercised in the actual Linux CI.
try:
    finalize = load_module("shoal_finalize", project / "desktop/shoal-install-finalize.py")
except ModuleNotFoundError:
    finalize = None


class InstallerProfileChecks(unittest.TestCase):
    def make_source(self, root):
        lock = json.loads((project / "config/installer-upstream.json").read_text())
        for name in lock["files"]:
            target = root / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(project / "tests/InstallerFixtures" / target.name, target)
        icon = root / "usr/share/pixmaps/aquarium.ico"
        icon.parent.mkdir(parents=True)
        shutil.copyfile(project / "src/Aquarium.Linux/Assets/Aquarium.ico", icon)
        return lock

    def test_offline_profile_preserves_review_and_omits_moving_package_cleanup(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            lock = self.make_source(root / "source")
            target = installer.prepare_configuration(root / "source", root / "profile", lock, "0.1.0-preview.3")
            settings = (target / "settings.conf").read_text()
            self.assertIn("prompt-install: true", settings)
            self.assertIn("  - packages@offline", settings)
            self.assertIn("  - shellprocess@shoal-prepare", settings)
            self.assertIn("  - shellprocess@shoal-finish", settings)
            self.assertNotIn("  - shellprocess@before", settings)
            self.assertNotIn("  - shellprocess\n", settings)
            self.assertLess(settings.index("shellprocess@shoal-prepare"), settings.index("  - initcpio\n"))
            self.assertLess(settings.index("shellprocess@shoal-finish"), settings.index("  - umount\n"))
            self.assertIn('efiBootLoader: "systemd-boot"', (target / "modules/bootloader.conf").read_text())
            partition = (target / "modules/partition.conf").read_text()
            self.assertIn('availableFileSystemTypes: ["btrfs"]', partition)
            self.assertIn('efiSystemPartition:     "/boot"', partition)
            self.assertIn("initialPartitioningChoice: none", partition)
            self.assertNotIn("bootloaderOverrides:", partition)
            self.assertIn('style: "none"', (target / "modules/locale.conf").read_text())
            self.assertIn("- liveuser", (target / "modules/users.conf").read_text())
            self.assertIn("setRootPassword: false", (target / "modules/users.conf").read_text())
            self.assertIn('productName: "Shoal OS"', (target / "branding/shoal/branding.desc").read_text())
            branding = (target / "branding/shoal/branding.desc").read_text()
            self.assertIn('slideshow: ["aquarium.ico"]', branding)
            self.assertIn('uploadServer:\n  type: none\n', branding)
            self.assertEqual((target / "branding/shoal/aquarium.ico").read_bytes(),
                             (root / "source/usr/share/pixmaps/aquarium.ico").read_bytes())
            self.assertNotIn("show.qml", branding)
            self.assertFalse((root / "source/settings.conf").exists())

    def test_changed_template_is_refused_before_profile_creation(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            lock = self.make_source(root / "source")
            (root / "source/etc/calamares/modules/partition.conf").write_text("changed upstream")
            with self.assertRaises(ValueError):
                installer.prepare_configuration(root / "source", root / "profile", lock, "0.1.0-preview.3")
            self.assertFalse((root / "profile").exists())

    @unittest.skipIf(finalize is None, "POSIX target guard runs in Linux CI")
    def test_target_hook_refuses_current_system_root(self):
        with self.assertRaises(ValueError):
            finalize.require_target((8, 1), (8, 1))
        finalize.require_target((8, 2), (8, 1))


if __name__ == "__main__":
    unittest.main()
