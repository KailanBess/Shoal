import importlib.util
from pathlib import Path
from types import SimpleNamespace
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location(
    'session_observer', Path(__file__).resolve().parents[1] / 'scripts/calamares-app-monitor.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class SessionPropertyChecks(unittest.TestCase):
    def test_individual_property_requests_return_the_observed_session(self):
        def observed(arguments, **kwargs):
            # The installed loginctl returned no output for the old single
            # comma-separated property name. Model that exact observed failure.
            if all('--property=' + name in arguments for name in ('User', 'Type', 'VTNr')):
                return SimpleNamespace(stdout='User=1000\nType=wayland\nVTNr=1\n')
            return SimpleNamespace(stdout='')
        with patch.object(module.subprocess, 'run', side_effect=observed):
            self.assertEqual(module.session_properties('2'), {'User':'1000', 'Type':'wayland', 'VTNr':'1'})

    def test_missing_properties_fail_before_session_selection(self):
        for value in ('', 'User=1000\nType=wayland\n', 'VTNr=1\n'):
            with self.subTest(output=value), patch.object(module.subprocess, 'run', return_value=SimpleNamespace(stdout=value)):
                with self.assertRaisesRegex(ValueError, 'omitted required'):
                    module.session_properties('2')


if __name__ == '__main__':
    unittest.main()
