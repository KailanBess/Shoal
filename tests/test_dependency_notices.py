import base64
import hashlib
import importlib.util
from pathlib import Path
import tempfile
import unittest
import zipfile

spec = importlib.util.spec_from_file_location("dependency_notices", Path(__file__).resolve().parent.parent / "scripts/collect-dependency-notices.py")
notices = importlib.util.module_from_spec(spec)
spec.loader.exec_module(notices)


class DependencyNoticeChecks(unittest.TestCase):
    def make_package(self, root, license_path="LICENSE.txt"):
        package = root / "cache/fixture/1.0/fixture.1.0.nupkg"
        package.parent.mkdir(parents=True)
        with zipfile.ZipFile(package, "w") as archive:
            archive.writestr("fixture.nuspec", '<package><metadata><authors>Fixture Author</authors><copyright>Fixture copyright</copyright><license type="expression">MIT</license><repository url="https://example.invalid" commit="fixture" /></metadata></package>')
            archive.writestr(license_path, "Fixture license notice")
        package.with_suffix(".nupkg.sha512").write_text(base64.b64encode(hashlib.sha512(package.read_bytes()).digest()).decode("ascii"))
        permission = root / "MIT-permission.txt"
        permission.write_text("Fixture permission text")
        return package, permission

    def test_retains_original_attribution_and_refuses_changed_archive(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            package, permission = self.make_package(root)
            records = notices.collect(root / "cache", root / "notices", permission)
            self.assertEqual(records[0]["copyright"], "Fixture copyright")
            self.assertEqual(records[0]["noticeFiles"][0]["path"], "LICENSE.txt")
            self.assertEqual((root / "notices/fixture/1.0/LICENSE.txt").read_text(), "Fixture license notice")
            package.write_bytes(package.read_bytes() + b"changed")
            with self.assertRaisesRegex(ValueError, "hash mismatch"):
                notices.collect(root / "cache", root / "bad", permission)
            self.assertFalse((root / "bad").exists())

    def test_archive_notice_cannot_escape_output(self):
        with tempfile.TemporaryDirectory() as root:
            root = Path(root)
            _, permission = self.make_package(root, "../LICENSE.txt")
            with self.assertRaisesRegex(ValueError, "Unsafe"):
                notices.collect(root / "cache", root / "notices", permission)
            self.assertFalse((root / "LICENSE.txt").exists())


if __name__ == "__main__":
    unittest.main()
