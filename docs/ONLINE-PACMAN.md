# Disposable online pacman acceptance

The `shoal-online-pacman-lab` label opts into a separate VM test. It first runs
the normal visible Calamares installation, authenticated user/app checks and
networkless reboot against the exact selected ISO and a new private 40GiB disk.

One subsequent boot enables QEMU user-mode NAT, with no host forwarding, ISO,
host share or physical disk. A normal authenticated sudo command runs the
acceptance-only upgrade script. The script checks the existing required-signature
policy, creates a checkpoint and runs native `pacman --sync --refresh --sysupgrade`
with the fixture's unattended confirmation. It does not add repositories or
override trust policy. Failed transactions fail the test; no repair or database
lock removal is attempted.

The final boot disables networking again and checks all seven normal-user app
windows, the saved Inventory record, installed signed-input trust and the exact
installed primary kernel version. Captured package differences distinguish a real
kernel transition from an already-current repository. A successful no-op is not
kernel-transition evidence. This does not test interrupted upgrades, encryption,
physical networking, Secure Boot or user-data backup restoration.

All helpers are test fixtures and are not installed into the released OS image.
