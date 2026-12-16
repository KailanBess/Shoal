import importlib.util
from pathlib import Path
import unittest

try:
    spec = importlib.util.spec_from_file_location('persistent_layout', Path(__file__).resolve().parents[1] / 'desktop/shoal-install-finalize.py')
    finalize = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(finalize)
except ModuleNotFoundError:
    finalize = None


@unittest.skipIf(finalize is None, 'POSIX installer target')
class PersistentLayoutChecks(unittest.TestCase):
    uuid = '5ed2901b-1cdc-44f5-be9e-bfd00fcf9d11'
    boot_uuid = '104C-EEA0'
    layout = {'rootSubvolume': '@', 'homeSubvolume': '@home', 'efiMount': '/boot'}
    captured_fstab = ('UUID=104C-EEA0 /boot vfat defaults,umask=0077 0 2\n'
                      'UUID=5ed2901b-1cdc-44f5-be9e-bfd00fcf9d11 / btrfs defaults,noatime,compress=zstd 0 0\n')
    captured_cmdline = 'quiet nowatchdog rw root=UUID=5ed2901b-1cdc-44f5-be9e-bfd00fcf9d11 rw root=UUID=5ed2901b-1cdc-44f5-be9e-bfd00fcf9d11'
    valid_fstab = (captured_fstab.replace('defaults,noatime,compress=zstd', 'defaults,noatime,compress=zstd,subvol=/@') +
                   'UUID=5ed2901b-1cdc-44f5-be9e-bfd00fcf9d11 /home btrfs defaults,subvol=/@home 0 0\n')
    valid_cmdline = captured_cmdline + ' rootflags=subvol=@'

    def check(self, fstab=None, cmdline=None):
        return finalize.require_persistent_layout(fstab or self.valid_fstab, cmdline or self.valid_cmdline,
                                                   self.layout, self.uuid, self.boot_uuid)

    def test_captured_successful_installer_metadata_cannot_qualify_next_boot(self):
        with self.assertRaises(ValueError):
            self.check(self.captured_fstab, self.captured_cmdline)

    def test_matching_named_root_home_and_efi_allow_identical_native_duplicate_arguments(self):
        self.check()
        self.check(cmdline=self.valid_cmdline + ' rootflags=subvol=@')

    def test_persistent_home_cannot_disappear_or_point_into_another_subvolume(self):
        for fstab in (self.valid_fstab.rsplit('UUID=', 1)[0],
                      self.valid_fstab.replace('subvol=/@home', 'subvol=/@'),
                      self.valid_fstab + self.valid_fstab,
                      self.valid_fstab.replace(' /home btrfs ', ' /home ext4 ')):
            with self.subTest(fstab=fstab), self.assertRaises(ValueError):
                self.check(fstab=fstab)

    def test_kernel_cannot_omit_or_change_root_subvolume(self):
        for cmdline in (self.captured_cmdline,
                        self.valid_cmdline.replace('subvol=@', 'subvol=@other'),
                        self.valid_cmdline.replace('subvol=@', 'subvolid=256'),
                        self.valid_cmdline + ' rootflags=subvol=@other',
                        self.valid_cmdline.replace(self.uuid, 'wrong')):
            with self.subTest(cmdline=cmdline), self.assertRaises(ValueError):
                self.check(cmdline=cmdline)

    def test_fstab_cannot_select_wrong_devices_or_fragile_numeric_subvolumes(self):
        for fstab in (self.valid_fstab.replace(self.uuid, 'wrong'),
                      self.valid_fstab.replace(self.boot_uuid, 'FFFF-FFFF'),
                      self.valid_fstab.replace('subvol=/@home', 'subvolid=257'),
                      self.valid_fstab.replace('defaults,subvol=/@home', 'defaults,noauto,subvol=/@home'),
                      self.valid_fstab.replace('defaults,noatime', 'ro,noatime')):
            with self.subTest(fstab=fstab), self.assertRaises(ValueError):
                self.check(fstab=fstab)


if __name__ == '__main__':
    unittest.main()
