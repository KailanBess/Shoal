import importlib.util
from pathlib import Path
import unittest
from unittest.mock import Mock, patch

spec = importlib.util.spec_from_file_location(
    'calamares_console', Path(__file__).resolve().parents[1] / 'scripts/observe-calamares.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class ConsoleLoginChecks(unittest.TestCase):
    def test_no_username_is_sent_before_actual_login_prompt(self):
        with patch.object(module, 'wait_console', side_effect=TimeoutError), \
                patch.object(module.observer, 'send_key'), patch.object(module, 'type_text') as typed:
            with self.assertRaises(TimeoutError):
                module.login_console(None, None, None, {'frames': []})
            typed.assert_not_called()

    def test_no_password_is_sent_without_visible_password_prompt(self):
        with patch.object(module, 'wait_console', side_effect=[None, TimeoutError]), \
                patch.object(module.observer, 'send_key'), patch.object(module, 'type_text') as typed:
            with self.assertRaises(TimeoutError):
                module.login_console(None, None, None, {'frames': []})
            typed.assert_called_once_with(None, 'shoal', enter=True)

    def test_login_requires_home_directory_observation_after_authentication(self):
        with patch.object(module, 'wait_console', side_effect=[None, None, TimeoutError]) as wait, \
                patch.object(module.observer, 'send_key'), patch.object(module, 'type_text') as typed, \
                patch.object(module.time, 'sleep'):
            with self.assertRaises(TimeoutError):
                module.login_console(None, None, None, {'frames': []})
            self.assertEqual([call.args[1] for call in typed.call_args_list], ['shoal', module.PASSWORD, 'pwd'])
            self.assertEqual(wait.call_count, 3)

    def test_console_wait_retries_instead_of_treating_unready_frame_as_prompt(self):
        process = Mock()
        process.poll.return_value = None
        with patch.object(module, 'console_text', side_effect=['switching virtual terminal', 'shoal login:']) as read, \
                patch.object(module.time, 'sleep'):
            module.wait_console(None, process, None, 'login', r'shoal\s+login:', {'frames': []})
            self.assertEqual(read.call_count, 2)


if __name__ == '__main__':
    unittest.main()
