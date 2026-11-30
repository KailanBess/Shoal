# Installed-system acceptance

The published preview.2 qualifies a diskless live desktop. Its inherited upstream launcher selects an online Calamares installation, downloads moving packages/configuration and does not guarantee preservation of Shoal packages. Do not treat it as an accepted Shoal installer.

The explicit `shoal-install-lab` same-repository PR label starts a separate disposable GitHub runner. It verifies the retained image checksum and creates one new 32 GiB QCOW2 disk, exposed to an unprivileged QEMU guest with a fixed lab-only disk serial. No physical disk, network, writable host share or USB passthrough is exposed. The guest refuses disks with another serial, size, existing partitions, signatures or mounts. The installer script is not a general-purpose installer.

The fixture extracts the actual live SquashFS offline, preserving native application packages and their local pacman records. It creates Btrfs root/home subvolumes, builds an installed initramfs, installs systemd-boot into the guest EFI partition and removes the live account, live initramfs hooks, rescue sudo and transient identity. Its public throwaway lab account/autologin exists only on this networkless disposable disk; no such account is added to the released image.

The ISO and source share are detached before every installed boot. The first boot verifies app package ownership/integrity, restricted account state and persistent user data. It snapshots the root, deliberately corrupts a fixture configuration marker, and selects the recovery root. The second boot verifies the snapshot and separate home data, preserves the failed root, restores a new normal root, then selects it for the third boot. The final boot verifies the repaired marker, persistent user data and package integrity again; Aquarium and FishBowl launch attempts are captured for visual review. The EFI/kernel files are unchanged during this recovery test.

Successful guest checks alone are not GUI acceptance. Retained serial logs, per-phase metadata and screenshots must be reviewed. This scenario does not establish the upstream Calamares UI path, online updates/interrupted package transactions, kernel/EFI rollback, encryption, full source reproducibility, physical-device compatibility or Secure Boot. Those gates remain separate until measured.

## Installed-system helper

`shoal-system status` reports observed root/boot/home mounts, the live-session marker and pacman's database lock as JSON. A failed observation remains an error. It does not infer that updates are current.

`sudo shoal-system checkpoint` refuses live sessions, non-Btrfs roots and installations without separate mounted `/home` and `/boot`. Under an exclusive pacman database lock it creates a read-only root snapshot, an EFI/boot archive and exact package list. The private root-owned records live at `@shoal-recovery/ID` on the Btrfs top level, outside the normal root subvolume. An incomplete record is preserved after failure and is not described as a successful checkpoint. No prior checkpoints are automatically removed.

`sudo shoal-system upgrade` first requires a completed checkpoint, releases the short checkpoint database lock, then delegates the interactive full `pacman --sync --refresh --sysupgrade` transaction. Pacman acquires its own database lock. Shoal records the actual completion/decline/failure/interruption result under `/var/lib/shoal-system`; it does not auto-accept packages or reboot. Other administrator package tools can still be used independently and do not acquire Shoal checkpoints automatically.

The helper does not restore a snapshot automatically. A kernel update requires matching the saved root/package database and EFI/boot archive during a separately reviewed offline recovery; booting an old root with arbitrary newer EFI files is not a qualified rollback. `/home`, other mounted filesystems, firmware state and external game libraries require their own backup. This source implementation must pass installed-guest checks before the checkpoint/update path is called accepted.
