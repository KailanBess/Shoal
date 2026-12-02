import importlib.util
from pathlib import Path
import unittest

project = Path(__file__).resolve().parents[1]


def load(name, filename):
    spec = importlib.util.spec_from_file_location(name, project / 'scripts' / filename)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


observer = load('completion_observer', 'observe-calamares.py')
monitor = load('completion_monitor', 'calamares-app-monitor.py')


class InstallerCompletionChecks(unittest.TestCase):
    def test_done_button_does_not_qualify_an_installation_failure(self):
        captured = 'Installation Failed\nExternal command finished with errors.\nAll done.\nDone'
        with self.assertRaisesRegex(RuntimeError, 'reported failure'):
            observer.require_successful_completion_text(captured)
        with self.assertRaises(ValueError):
            observer.require_successful_completion_text('Done')

    def test_positive_completion_requires_an_explicit_success_message(self):
        observer.require_successful_completion_text('All done. Shoal OS has been installed on your computer. Done')

    def receipt(self):
        return {'schemaVersion':1, 'version':'0.1.0-preview.3',
                'installer':'shoal-offline-calamares', 'bootPayloads':'verified',
                'persistentKeyring':'initialized-from-packaged-public-seeds'}

    def test_exact_completed_installer_receipt_is_accepted(self):
        monitor.require_completed_installation(self.receipt(), '0.1.0-preview.3')

    def test_absent_or_partial_completion_cannot_qualify_a_bootable_disk(self):
        for key in self.receipt():
            document = self.receipt()
            del document[key]
            with self.subTest(missing=key), self.assertRaises(ValueError):
                monitor.require_completed_installation(document, '0.1.0-preview.3')
        with self.assertRaises(ValueError):
            monitor.require_completed_installation(None, '0.1.0-preview.3')

    def test_receipt_from_another_release_is_rejected(self):
        with self.assertRaises(ValueError):
            monitor.require_completed_installation(self.receipt(), '0.1.0-preview.4')


if __name__ == '__main__':
    unittest.main()
