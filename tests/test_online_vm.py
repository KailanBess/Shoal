import importlib.util
from pathlib import Path
import subprocess
import sys
import unittest

project = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('online_observer', project / 'scripts/observe-calamares.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class OnlineVmChecks(unittest.TestCase):
    def test_opt_in_network_copy_never_mutates_offline_template(self):
        original = ['qemu-system-x86_64', '-nic', 'none', '-no-reboot']
        selected = module.online_arguments(original)
        self.assertEqual(original[2], 'none')
        self.assertEqual(selected[2], 'user,model=virtio-net-pci')
        self.assertNotIn('hostfwd', ' '.join(selected))

    def test_existing_network_or_multiple_adapters_are_refused(self):
        for arguments in (['qemu', '-nic', 'bridge'], ['qemu', '-nic', 'none', '-nic', 'none'], ['qemu']):
            with self.subTest(arguments=arguments), self.assertRaises(ValueError):
                module.online_arguments(arguments)

    def test_online_flag_requires_actual_install_before_any_vm_setup(self):
        result = subprocess.run([sys.executable, str(project / 'scripts/observe-calamares.py'),
                                 'not-an-image.iso', 'not-an-output', '--online-upgrade'],
                                capture_output=True, text=True, timeout=10)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('requires actual disposable Calamares installation', result.stderr)


if __name__ == '__main__':
    unittest.main()
