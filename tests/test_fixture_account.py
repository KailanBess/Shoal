import importlib.util
from pathlib import Path
import sys
from types import SimpleNamespace
import unittest
from unittest.mock import patch

project = Path(__file__).resolve().parents[1]
modules = []
for name in ('calamares-app-monitor', 'lab-app-launch'):
    spec = importlib.util.spec_from_file_location(name.replace('-', '_'), project / 'scripts' / (name + '.py'))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    modules.append(module)


class FixtureAccountChecks(unittest.TestCase):
    def account(self, uid, home='/home/shoal'):
        return SimpleNamespace(getpwnam=lambda name: SimpleNamespace(pw_uid=uid, pw_dir=home))

    def test_actual_generated_user_may_have_a_different_normal_uid(self):
        for module in modules:
            for uid in (1000, 1001):
                with self.subTest(module=module.__name__, uid=uid), patch.dict(sys.modules, {'pwd': self.account(uid)}):
                    self.assertEqual(module.fixture_uid(), uid)

    def test_root_system_and_nobody_accounts_are_rejected(self):
        for module in modules:
            for uid in (0, 999, 65534):
                with self.subTest(module=module.__name__, uid=uid), patch.dict(sys.modules, {'pwd': self.account(uid)}):
                    with self.assertRaises(ValueError):
                        module.fixture_uid()

    def test_different_home_is_rejected(self):
        for module in modules:
            with self.subTest(module=module.__name__), patch.dict(sys.modules, {'pwd': self.account(1001, '/root')}):
                with self.assertRaises(ValueError):
                    module.fixture_uid()

    def test_launcher_rejects_a_different_logged_in_user(self):
        module = modules[1]
        with patch.dict(sys.modules, {'pwd': self.account(1001)}), patch.object(module.os, 'getuid', return_value=1000, create=True), patch.object(sys, 'argv', ['open.py', 'deviceinventory']):
            with self.assertRaises(ValueError):
                module.main()


if __name__ == '__main__':
    unittest.main()

