import hashlib
import importlib.util
import json
import os
from pathlib import Path
import shlex
import subprocess
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('image_repositories', Path(__file__).resolve().parents[1] / 'scripts/retain-image-repositories.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
CONFIG = '[options]\n' + ''.join('[' + name + ']\n' for name in module.REPOSITORIES)


@unittest.skipUnless(os.name == 'posix', 'Linux builder contract')
class ImageRepositoryChecks(unittest.TestCase):
    def inputs(self, folder):
        root = folder / 'root'
        sync = root / 'var/lib/pacman/sync'
        sync.mkdir(parents=True)
        for name in module.REPOSITORIES:
            (sync / (name + '.db')).write_bytes(('fixture ' + name).encode())
        inventory = folder / 'packages.txt'
        inventory.write_text('generated-package 1-1\n')
        return root, sync, inventory

    def test_target_bytes_inventory_source_and_repository_order_are_bound(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            root, sync, inventory = self.inputs(folder)
            output = folder / 'evidence'
            result = module.retain(root, output, inventory, 'a' * 40, CONFIG)
            self.assertEqual(result['inventorySha256'], hashlib.sha256(inventory.read_bytes()).hexdigest())
            self.assertEqual(result['sourceCommit'], 'a' * 40)
            self.assertFalse(result['completeCorrespondingSourceAudit'])
            self.assertEqual(result['repositoryOrder'], list(module.REPOSITORIES))
            for item in result['files']:
                self.assertEqual((output / item['file']).read_bytes(), (sync / item['file']).read_bytes())
                self.assertEqual(item['sha256'], hashlib.sha256((output / item['file']).read_bytes()).hexdigest())
            with self.assertRaises(ValueError):
                module.retain(root, output, inventory, 'a' * 40, CONFIG)

    def test_missing_repository_or_changed_order_cannot_become_a_target_snapshot(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            root, sync, inventory = self.inputs(folder)
            with self.assertRaises(ValueError):
                module.retain(root, folder / 'bad-order', inventory, 'a' * 40, CONFIG.replace('[core]', '[unknown]'))
            (sync / 'multilib.db').unlink()
            with self.assertRaises(ValueError):
                module.retain(root, folder / 'missing', inventory, 'a' * 40, CONFIG)
            self.assertFalse((folder / 'missing').exists())

    def test_linked_metadata_is_not_copied(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            root, sync, inventory = self.inputs(folder)
            (sync / 'core.db').unlink()
            (sync / 'core.db').symlink_to(inventory)
            with self.assertRaises(ValueError):
                module.retain(root, folder / 'linked', inventory, 'a' * 40, CONFIG)
            self.assertFalse((folder / 'linked').exists())

    def test_instrumented_cleanup_captures_before_deletion_and_fails_closed(self):
        for status in (0, 7):
            with self.subTest(status=status), tempfile.TemporaryDirectory() as temporary:
                folder = Path(temporary)
                root, sync, _ = self.inputs(folder)
                binary = folder / 'bin'
                binary.mkdir()
                python = binary / 'python'
                python.write_text('#!/bin/sh\ntest -f "$3/var/lib/pacman/sync/core.db" || exit 9\nprintf captured > "$CAPTURE_LOG"\nexit "$CAPTURE_EXIT"\n')
                python.chmod(0o755)
                source = ('set -eu\npacstrap_dir=' + shlex.quote(str(root)) + '\n'
                          '_msg_info() { :; }\n_unshare() { "$@"; }\n' + module.ANCHOR +
                          '    _msg_info "Cleaning up"\n' + module.DELETE + '\n}\n_cleanup_pacstrap_dir\n')
                script = folder / 'mkarchiso'
                script.write_text(module.instrument(source))
                result = subprocess.run(['bash', str(script)], env={**os.environ,
                                        'PATH': str(binary) + os.pathsep + os.environ['PATH'],
                                        'CAPTURE_LOG': str(folder / 'captured'), 'CAPTURE_EXIT': str(status)})
                self.assertEqual(result.returncode, status)
                self.assertTrue((folder / 'captured').exists())
                self.assertEqual(sync.exists(), status != 0)
                with self.assertRaises(ValueError):
                    module.instrument(source.replace(module.DELETE, '    :'))


if __name__ == '__main__':
    unittest.main()
