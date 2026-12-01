import importlib.util
import json
from pathlib import Path
from types import SimpleNamespace
import tempfile
import unittest
from unittest.mock import patch

project = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('preflight', project / 'scripts/preflight-installer-package.py')
preflight = importlib.util.module_from_spec(spec)
spec.loader.exec_module(preflight)


class InstallerPackagePreflightChecks(unittest.TestCase):
    def test_only_locked_members_are_read_and_retained_after_all_hashes_match(self):
        lock = json.loads((project / 'config/installer-upstream.json').read_text())
        def read(arguments, **_):
            self.assertEqual(arguments[:2], ['/usr/bin/bsdtar', '-xOf'])
            self.assertIn(arguments[3], lock['files'])
            return SimpleNamespace(stdout=(project / 'tests/InstallerFixtures' / Path(arguments[3]).name).read_bytes())
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / 'root'
            with patch.object(preflight.subprocess, 'run', side_effect=read) as extraction:
                preflight.extract_locked(Path(directory) / 'generated.pkg.tar.zst', target, lock)
            self.assertEqual(extraction.call_count, 9)
            self.assertEqual(len([p for p in target.rglob('*') if p.is_file()]), 9)

    def test_changed_member_refuses_before_output_root_is_created(self):
        lock = json.loads((project / 'config/installer-upstream.json').read_text())
        with tempfile.TemporaryDirectory() as directory:
            target = Path(directory) / 'root'
            with patch.object(preflight.subprocess, 'run', return_value=SimpleNamespace(stdout=b'changed generated fixture')):
                with self.assertRaisesRegex(ValueError, 'template differs'):
                    preflight.extract_locked(Path(directory) / 'generated.pkg.tar.zst', target, lock)
            self.assertFalse(target.exists())


if __name__ == '__main__':
    unittest.main()
