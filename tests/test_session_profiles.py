import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location('shoal_session', Path(__file__).resolve().parents[1] / 'desktop/shoal-session.py')
session = importlib.util.module_from_spec(spec)
spec.loader.exec_module(session)


class SessionProfileChecks(unittest.TestCase):
    def test_modes_keep_desktop_or_use_only_fixed_living_room_argument(self):
        self.assertIsNone(session.launch_arguments('desktop'))
        for profile in ('living-room', 'handheld'):
            self.assertEqual(session.launch_arguments(profile), ['/usr/bin/fishbowl', '--living-room'])
        for profile in ('shell', '--noconfirm', 'living-room;reboot', None):
            with self.assertRaises(ValueError):
                session.launch_arguments(profile)

    def test_duplicate_fields_are_refused(self):
        with self.assertRaises(ValueError):
            json.loads('{"Version":1,"Version":2}', object_pairs_hook=session.unique_object)

    def test_invalid_profile_and_startup_types_are_refused_before_filesystem_access(self):
        for profile, auto in [('unknown', True), ('desktop', True), ('living-room', 'true')]:
            with patch.object(session, 'roots') as roots, self.assertRaises(ValueError):
                session.configure(profile, auto)
            roots.assert_not_called()

    def test_relative_xdg_root_is_refused(self):
        with patch.dict(os.environ, {'XDG_DATA_HOME': 'relative/profile'}), self.assertRaises(ValueError):
            session.roots()

    def test_empty_xdg_values_use_absolute_home_defaults(self):
        with tempfile.TemporaryDirectory() as temporary:
            home = Path(temporary)
            with patch.dict(os.environ, {'XDG_DATA_HOME': '', 'XDG_CONFIG_HOME': ''}), patch.object(session.Path, 'home', return_value=home):
                data, entry = session.roots()
            self.assertEqual(data, home / '.local/share/ShoalSession')
            self.assertEqual(entry, home / '.config/autostart/shoal-session.desktop')
            self.assertFalse(data.exists())

    @unittest.skipUnless(hasattr(os, 'getuid'), 'Actual Linux file ownership/locking boundaries')
    def test_fresh_default_never_creates_autostart_or_launches(self):
        with tempfile.TemporaryDirectory(prefix='shoal-session-') as temporary:
            data = Path(temporary) / 'data'
            entry = Path(temporary) / 'config/autostart/shoal-session.desktop'
            with patch.object(session, 'roots', return_value=(data, entry)):
                observed = session.status()
            self.assertEqual(observed['Preferences'], {'Version': 1, 'Profile': 'desktop', 'AutoStart': False})
            self.assertEqual(observed['StartupEntry'], 'absent')
            self.assertFalse(data.exists())
            self.assertFalse(entry.exists())

    @unittest.skipUnless(hasattr(os, 'getuid'), 'Actual Linux file ownership/locking boundaries')
    def test_private_saved_preferences_unknown_fields_and_explicit_disable(self):
        with tempfile.TemporaryDirectory(prefix='shoal-session-') as temporary:
            data = Path(temporary) / 'data'
            entry = Path(temporary) / 'config/autostart/shoal-session.desktop'
            with patch.object(session, 'roots', return_value=(data, entry)):
                session.configure('handheld', True)
                self.assertEqual(session.entry_state(entry), 'enabled')
                profile = data / 'session-v1.json'
                value = json.loads(profile.read_text())
                value['futureSetting'] = {'kept': True}
                profile.write_text(json.dumps(value))
                session.configure('desktop', False)
                value = json.loads(profile.read_text())
                self.assertEqual(value['futureSetting'], {'kept': True})
                self.assertEqual(value['Profile'], 'desktop')
                self.assertFalse(value['AutoStart'])
                self.assertEqual(session.entry_state(entry), 'disabled')
                self.assertEqual(profile.stat().st_mode & 0o777, 0o600)
                self.assertEqual(entry.stat().st_mode & 0o777, 0o600)

    @unittest.skipUnless(hasattr(os, 'getuid'), 'Actual Linux file ownership/locking boundaries')
    def test_external_startup_file_is_preserved_before_profile_save(self):
        with tempfile.TemporaryDirectory(prefix='shoal-session-') as temporary:
            data = Path(temporary) / 'data'
            entry = Path(temporary) / 'config/autostart/shoal-session.desktop'
            entry.parent.mkdir(parents=True)
            entry.write_text('Existing user-owned custom entry')
            with patch.object(session, 'roots', return_value=(data, entry)), self.assertRaises(ValueError):
                session.configure('handheld', True)
            self.assertEqual(entry.read_text(), 'Existing user-owned custom entry')
            self.assertFalse((data / 'session-v1.json').exists())

    @unittest.skipUnless(hasattr(os, 'getuid'), 'Actual Linux file ownership/locking boundaries')
    def test_missing_startup_entry_cannot_launch_even_if_preference_requests_start(self):
        with tempfile.TemporaryDirectory(prefix='shoal-session-') as temporary:
            data = Path(temporary) / 'data'
            entry = Path(temporary) / 'config/autostart/shoal-session.desktop'
            with patch.object(session, 'roots', return_value=(data, entry)):
                session.configure('living-room', True)
                entry.unlink()
                with patch('sys.argv', ['shoal-session', 'start']), patch.object(session, 'launch') as launch:
                    self.assertEqual(session.main(), 0)
                launch.assert_not_called()

    @unittest.skipUnless(hasattr(os, 'getuid'), 'Actual Linux file ownership/locking boundaries')
    def test_invalid_future_version_and_dangling_links_are_preserved(self):
        with tempfile.TemporaryDirectory(prefix='shoal-session-') as temporary:
            data = Path(temporary) / 'data'
            entry = Path(temporary) / 'config/autostart/shoal-session.desktop'
            with patch.object(session, 'roots', return_value=(data, entry)):
                session.configure('desktop', False)
                profile = data / 'session-v1.json'
                for invalid in ['{"Version":2,"Profile":"desktop","AutoStart":false}', '{"Version":1,"Profile":"handheld","AutoStart":"true"}']:
                    profile.write_text(invalid)
                    with self.assertRaises(ValueError):
                        session.configure('handheld', True)
                    self.assertEqual(profile.read_text(), invalid)
                profile.unlink()
                profile.symlink_to(data / 'missing')
                with self.assertRaises(ValueError):
                    session.preferences(data)

    @unittest.skipUnless(hasattr(os, 'getuid'), 'Actual Linux file ownership/locking boundaries')
    def test_crash_is_reported_once_without_restart_or_desktop_mutation(self):
        class FailedProcess:
            stdout = io.BytesIO(b'Generated crash fixture\n' + b'x' * 100000)
            def wait(self):
                return 17
        with tempfile.TemporaryDirectory(prefix='shoal-session-') as temporary:
            data = Path(temporary) / 'data'
            with patch.object(session.subprocess, 'Popen', return_value=FailedProcess()) as launch:
                code = session.launch('handheld', data)
            self.assertEqual(code, 17)
            launch.assert_called_once()
            self.assertEqual(launch.call_args.args[0], ['/usr/bin/fishbowl', '--living-room'])
            value = json.loads((data / 'last-start-v1.json').read_text())
            self.assertEqual(value['State'], 'failed-desktop-retained')
            self.assertEqual(value['ExitCode'], 17)
            self.assertEqual((data / 'last-start.log').stat().st_size, 65536)


if __name__ == '__main__':
    unittest.main()
