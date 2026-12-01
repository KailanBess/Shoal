import hashlib
import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('package_assets', Path(__file__).resolve().parents[1] / 'scripts/write-package-assets.py')
assets = importlib.util.module_from_spec(spec)
spec.loader.exec_module(assets)


class PackageAssetChecks(unittest.TestCase):
    def test_retains_exact_bytes_and_checksums_with_explicit_source_and_no_update_claim(self):
        with tempfile.TemporaryDirectory() as directory:
            source, target = Path(directory) / 'source', Path(directory) / 'output'
            source.mkdir()
            package = source / 'generated-1.0-1-any.pkg.tar.zst'
            package.write_bytes(b'generated archive bytes')
            def metadata(_):
                return {'pkgname': 'generated', 'pkgver': '1.0-1', 'arch': 'any'}
            value = assets.retain(source, target, ['generated'], 'a' * 40, '0.1.0-preview.3', metadata)
            self.assertEqual((target / package.name).read_bytes(), package.read_bytes())
            self.assertEqual(value['packages'][0]['sha256'], hashlib.sha256(package.read_bytes()).hexdigest())
            self.assertEqual(value['sourceCommit'], 'a' * 40)
            self.assertEqual(value['customRepository'], 'not-configured-no-update-channel-claim')
            self.assertEqual((target / 'PACKAGE-SHA256SUMS').read_text(), value['packages'][0]['sha256'] + '  ' + package.name + '\n')
            with self.assertRaises(ValueError):
                assets.retain(source, target, ['generated'], 'a' * 40, '0.1.0-preview.3', metadata)

    def test_missing_or_duplicate_package_identity_refuses_before_creating_output(self):
        with tempfile.TemporaryDirectory() as directory:
            source, target = Path(directory) / 'source', Path(directory) / 'output'
            source.mkdir()
            metadata = lambda _: {'pkgname': 'generated', 'pkgver': '1.0-1', 'arch': 'any'}
            (source / 'generated-1.pkg.tar.zst').write_bytes(b'one')
            with self.assertRaises(ValueError):
                assets.retain(source, target, ['generated', 'missing'], 'a' * 40, '0.1.0-preview.3', metadata)
            self.assertFalse(target.exists())
            (source / 'generated-2.pkg.tar.zst').write_bytes(b'two')
            with self.assertRaises(ValueError):
                assets.retain(source, target, ['generated'], 'a' * 40, '0.1.0-preview.3', metadata)
            self.assertFalse(target.exists())


if __name__ == '__main__':
    unittest.main()
