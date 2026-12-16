# Installer runtime ABI repair

The December 14 development image with SHA-256 `5c5d8871db2a5605e90a7e40698e36ac53490061982dc32e4f98d9fef1bbc271` is disqualified for installation. The actual installer exits because the vendor binary needs `libkpmcore.so.13`, while the image has kpmcore 26.12.0. Passing controlled installation or diskless boot checks does not qualify the failed wizard.

The proposed repair rebuilds the pinned CachyOS installer source against current signed distribution dependencies. Source pin, recipe reference and honest upstream CMake version are recorded in `config/calamares-runtime.json`; source version 3.4.1 differs from the vendor package's 3.4.2 metadata. No ABI alias or signature-policy bypass is used. All nine audited installer configuration inputs must retain their recorded hashes.

The standalone disposable build checks every installed native installer module with the loader and invokes only the version option. Its reports and full pinned upstream source archive are retained with the package. Upstream license terms remain applicable; the owner's MIT permission covers Shoal integration only. This does not close the broader distribution source/license review.

Until compilation, loader checks, integration into a replacement image and actual wizard/install acceptance pass, the repair remains unqualified and the existing public release remains unchanged.

The first ABI replacement (build 49352457702, image SHA-256 `791d6de3ff290e8205acf94e435c73b03b2b1d8eb36e0ab274be7851c88f20a3`) passed loader checks but remains disqualified. Actual Calamares completed an ext4 installation; the independent first-boot check rejected its filesystem before any online upgrade. Successful boot and application windows do not qualify this unsupported layout.

The native configuration regression on the unchanged pinned implementation reproduced the cause: the string `btrfs` produced display name `Btrfs` with filesystem enum `Unknown` instead of `Btrfs`. KPMcore 26.12 uses localized name lookup where the older language-list API was used. Calamares' case-insensitive fallback also overwrote the output enum through its deferred assignment helper. The Shoal overlay uses stable untranslated configuration identifiers on the new API and preserves the selected enum through fallback. The exact base and changed source hashes, regression and overlay applier are retained for source review.

Installer hooks additionally require a kernel-observed named Btrfs root, separate top-level `@home` on that filesystem and separately mounted FAT `/boot`, with programs/configuration/package database covered by the root snapshot. This check precedes target setup and is repeated before a success receipt; an unsupported ext4 target cannot receive completion metadata. Encryption, physical devices, general rollback and full source/security audit remain unqualified.
# Persistent Btrfs configuration regression

The December 15 image from build 49575249008 (SHA-256
`5b1198410ee082cc4deec2afd195b17a6657bac322a55e9d5758b3434a95d81c`)
is disqualified. Actual installation reached its completion page and created
named Btrfs root/home mounts, but the first disk boot failed Switch Root. Both
actual native-recovery and online-upgrade fixtures failed before those later
operations. Their independently verified disk inspections show no root subvolume
in `/etc/kernel/cmdline`, and no Btrfs subvolume/home entries in fstab.

The prior partition-configuration repair did not cover the separate shared
`Calamares::Partition::untranslatedFS()` export. KPMcore 26.12 ignores its old
language argument and returns display label `Btrfs`. The mount job lowercases
that field; fstab and bootloader compare it exactly with `btrfs` and skip their
subvolume handling. Compiled baseline run 49817499939 reproduces the shared
export as `Btrfs`, while the configuration name already passes as `btrfs`.

The additional exact-source overlay uses KPMcore's untranslated API for this
shared export. Its native Qt regression checks the actual exported Btrfs/FAT
identifiers as well as partition configuration. The installer completion check
also compares persistent fstab and kernel options with the kernel-observed
target UUIDs and named subvolumes. It rejects missing home/root flags, wrong
UUIDs, duplicate mounts, numeric subvolume IDs and nonautomatic/read-only mounts.
This supports the reviewed UUID-based Btrfs root/home and FAT EFI profile;
encryption and other storage profiles remain unqualified. The guard validates
native generated configuration and does not repair it or bypass the boot test.

Native compilation, Linux guard checks and a new actual image must pass before
this repair is qualified. A visible completion page alone remains insufficient.
