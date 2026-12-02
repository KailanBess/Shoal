import importlib.util
from pathlib import Path
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('lab_app_launch', Path(__file__).resolve().parents[1] / 'scripts/lab-app-launch.py')
launcher = importlib.util.module_from_spec(spec)
spec.loader.exec_module(launcher)


class OwnedWindowChecks(unittest.TestCase):
    def test_previous_other_app_window_does_not_qualify_new_launch(self):
        def properties(*arguments):
            if arguments[0] == '-root':
                return '_NET_CLIENT_LIST(WINDOW): window id # 0x400001\n'
            return '_NET_WM_PID(CARDINAL) = 123\n_NET_WM_NAME(UTF8_STRING) = "File Organizer"\n'
        with patch.object(launcher, 'xprop', side_effect=properties):
            self.assertIsNone(launcher.owned_window(456, 'File Organizer'))

    def test_profile_error_window_with_correct_pid_does_not_qualify(self):
        def properties(*arguments):
            if arguments[0] == '-root':
                return '_NET_CLIENT_LIST(WINDOW): window id # 0x400001\n'
            return '_NET_WM_PID(CARDINAL) = 456\n_NET_WM_NAME(UTF8_STRING) = "FishNet — profile preserved"\n'
        with patch.object(launcher, 'xprop', side_effect=properties):
            self.assertIsNone(launcher.owned_window(456, launcher.TITLES['fishnet']))

    def test_fishnet_default_render_route_title_qualifies_its_actual_owner(self):
        def properties(*arguments):
            if arguments[0] == '-root':
                return '_NET_CLIENT_LIST(WINDOW): window id # 0x400001\n'
            return '_NET_WM_PID(CARDINAL) = 456\n_NET_WM_NAME(UTF8_STRING) = "FishNet — Home"\n'
        with patch.object(launcher, 'xprop', side_effect=properties):
            self.assertEqual(launcher.owned_window(456, launcher.TITLES['fishnet']), '0x400001')

    def test_exact_native_owner_pid_and_unicode_title_are_observed(self):
        def properties(*arguments):
            if arguments[0] == '-root':
                return '_NET_CLIENT_LIST(WINDOW): window id # 0x400001\n'
            return '_NET_WM_PID(CARDINAL) = 456\n_NET_WM_NAME(UTF8_STRING) = "Aquarium — Home"\n'
        with patch.object(launcher, 'xprop', side_effect=properties):
            self.assertEqual(launcher.owned_window(456, 'Aquarium — Home'), '0x400001')


if __name__ == '__main__':
    unittest.main()
