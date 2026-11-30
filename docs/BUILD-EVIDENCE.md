# Measured development build record

Updated 2026-11-30. Evidence here distinguishes generated artifacts, observed application rendering and a usable booted desktop.

## Installed virtual-disk and recovery milestone

[The disposable installed-system run](https://github.com/KailanBess/Shoal/actions/runs/46513315753) completed successfully using observer/helper source `a0a3f0906ffdca5d35decf01f7291bbc4d9afb1a` and the unchanged public preview.2 ISO. All four public parts and the joined SHA-256 were verified again before use. The image was extracted offline only onto a new private 32 GiB QCOW2 disk. Its installed initramfs and systemd-boot were created in the guest; no personal/host disk was exposed.

Three subsequent networkless UEFI/KVM boots used that disk with **no ISO or host share attached**. Guest checks verified separate Btrfs root/home, user-file persistence, locked root, password-required wheel administration, installed Aquarium/FishBowl package integrity and a usable local package database. The actual system helper created a root checkpoint and hashed EFI archive; the snapshot was sealed read-only only after removing its captured transient pacman lock. A generated local package was upgraded from v1 to v2 and a test configuration deliberately corrupted. The next boot used a writable fork of the checkpoint, verified both package contents/database reverted to v1 and home data remained, then preserved the failed root and created a restored normal root. A third boot verified the repaired state. Real pacman reinstall transactions succeeded after both recovery boots, proving the recovered database was writable rather than merely queryable.

The [retained serial logs and frames](https://github.com/KailanBess/Shoal/actions/runs/46513315753/artifacts/15425901659) were downloaded and ZIP SHA-256 verified: `50bea10207b1245e589b1bb23f7c3d881d4fba5b694cc3a2a5664acb0231ef27`. Manual review shows KDE on all three boots, Aquarium with correct package versions and the real FishBowl setup/library window after recovery. It also found the stock CachyOS Hello inherited through the new user's skeleton. The new offline prepare hook and lab installation now mask that skeleton entry before user creation; this correction needs the next image's captures. The source-only application helper was explicitly injected for this preview.2 lab because that older image did not contain its package; future packaged helpers must byte-match the built image.

This qualifies the recorded **laboratory extraction/persistence/root-recovery scenario**, not the human-facing Calamares installation, a network repository upgrade/interrupted transaction, kernel/EFI rollback, all-seven-app installed acceptance, physical hardware or Secure Boot. The EFI/kernel payload was unchanged during recovery. Earlier run `46511165129` failed on an overlong FAT label and `46511943519` reached an installed boot before a pacman check harness error; both are retained failure evidence. Source tests now cover the FAT label limit and correct query operation, lock ownership/cleanup, and root coverage guards.

## Published development preview

[Shoal OS 0.1.0-preview.2 is public](https://github.com/KailanBess/Shoal/releases/tag/v0.1.0-preview.2). [Publication and unauthenticated public-byte verification](https://github.com/KailanBess/Shoal/actions/runs/46490533120) completed successfully: all 19 remote asset digests matched, all four public ISO parts were streamed without authentication, and their reconstructed SHA-256 matched `3b250dfc96d337f2c85abdf419f2bf7e7251c5ad777f5991f93ab221c2114be8`. The [verification receipt](evidence/preview2-public-download.json) is retained in this repository. Public manifests, checksum files, source metadata and the Windows join helper were also downloaded/hash-checked independently.

The release tag points to reviewed publication source `e84d8b3b8afb0b2b6bf9efd94f8f24b7a00bc893`; exact ISO build source remains `002a9c68b542e9e5d229f10e7a2b473c7d15919b`, with unchanged runtime/package/profile inputs verified and both identities attached. The fulfilled publication request is now disabled. Published assets/tags are preserved; a future build needs a new explicit request/evidence record.

## Current preview.2 image

- Exact build source: `002a9c68b542e9e5d229f10e7a2b473c7d15919b`.
- [Successful ISO build job](https://github.com/KailanBess/Shoal/actions/runs/46483327300/job/142076184763), with [ISO artifact](https://github.com/KailanBess/Shoal/actions/runs/46483327300/artifacts/15407694037) and [build reports](https://github.com/KailanBess/Shoal/actions/runs/46483327300/artifacts/15409083946).
- ISO: `shoal-2026.11.30-x86_64.iso`, 3,668,344,832 bytes; SHA-256 `3b250dfc96d337f2c85abdf419f2bf7e7251c5ad777f5991f93ab221c2114be8`.
- Actual package versions: `aquarium-shoal 0.1.0pre1-2` and `fishbowl-shoal 1.34.0-1`. App build checks passed, and package-owned notices/attribution were retained from 28/29 exact restored NuGet packages after verifying their SHA-512 hashes.
- [Download preparation](https://github.com/KailanBess/Shoal/actions/runs/46484925072) verified the original ISO, split it into three 1 GiB parts plus a 447,119,360-byte final part, and extracted 1,016 package records / 977 notice files. Of those, 119 are the added app dependency records. Joining requires [both per-part and final image verification](DOWNLOAD.md).
- Reviewed initial frames show Shoal Welcome at startup, Aquarium reporting its installed version and FishBowl 1.34.0 correctly with actual launch buttons, absent FishNet reported as not installed, and a rendered FishBowl setup/library window.

The original downstream observer captured those frames but stopped on an extra console diagnostic using an unsupported uppercase key. It is not counted as a successful observer run. [The corrected replay](https://github.com/KailanBess/Shoal/actions/runs/46484906014) completed successfully on the same checksum-verified image with independent observer source `5ec3f47854fd401d8695bbcb3eea5a4f435634ee`. Its [reviewed frames and logs](https://github.com/KailanBess/Shoal/actions/runs/46484906014/artifacts/15410896660) show Shoal Welcome through 300 seconds, correct installed/missing package states in Aquarium and a rendered FishBowl window. Console output confirms that the old global package query produced missing remote sync-database warnings alongside valid local results; the new local-only query avoids those unrelated warnings. The deliberately networkless fixture reports a time-synchronization failure and nonfatal virtual-display/VT-switch messages; no blanket system-health or physical-display acceptance is claimed.

Publication requires the successful actual build job, successful matching-image replay/preparation, reviewed desktop/app frames and merged source ancestry. The explicit request in `config/release-request.json` targets only the unsigned development prerelease `v0.1.0-preview.2`; it does not publish a stable/production OS.

GitHub's workflow token rejected historical tag creation when workflow files differed from main. Publication therefore creates a tag only on reviewed main, or preserves a matching existing main-ancestor tag. It verifies that runtime, package and profile source inputs match the exact ISO build source; documentation and orchestration may be newer. `SOURCE-METADATA.json` records both commits and the checked paths. The full exact build source archive remains attached. No existing tag is moved and no broader credential is requested. Draft releases are discovered through authorized listing/by-ID reads rather than the published-tag endpoint.

The ISO's live package manager requires repository signatures, while Aquarium's status queries use an explicit no-color configuration that reads only the local package database. The upstream welcome remains installed, with its duplicate live-user autostart masked. No package-owned skeleton file is overwritten before package installation.

## First measured ISO (historical)

- Build source: `34dd8a10c6e97009a7397902a02c5a1b5283a95d` (tree `8b3da57ac657f6a9ac6fc8e31c2c03ea27fdfad3`).
- [Successful isolated build and initial observation](https://github.com/KailanBess/Shoal/actions/runs/46471779438).
- Image: `shoal-2026.11.30-x86_64.iso`, 3,668,344,832 bytes, zstd level 6 with 1 MiB blocks. The original `SHA256SUMS` was checked before VM use.
- [Development ISO artifact](https://github.com/KailanBess/Shoal/actions/runs/46471779438/artifacts/15403313021), retained seven days from the run. This is an Actions download, not a permanent public Release.
- [Build evidence](https://github.com/KailanBess/Shoal/actions/runs/46471779438/artifacts/15403123469): build log, package inventory, package hashes, repository database copies, source locks, build tool source and resource measurements.
- Actual ISO inventory includes `aquarium-shoal 0.1.0pre1-1`, `fishbowl-shoal 1.33.0-1`, `linux-cachyos 7.3.5-2`, `plasma-login-manager 6.8.3-1` and `xorg-xwayland 24.1.15-1`.

An earlier unchanged upstream baseline reached ISO generation, then its wrapper failed final ownership handling. That attempt remains failure evidence. The subsequent reference build below completed after fixing the disposable builder's root identity environment.

## Successful unchanged upstream reference

[Baseline build and UEFI observation](https://github.com/KailanBess/Shoal/actions/runs/46486599760) both completed successfully. The exact locked CachyOS source `b0ebcae291b104765a60e330a5d25a26a69a2234` ran through its original desktop wrapper/profile with its original XZ compression and no Shoal overlay/apps. The recorded filesystem size was 2,908,656.65 KiB compressed / 7,250,544.72 KiB uncompressed. Its original ISO checksum was verified before observation. These values describe a different payload/profile from Shoal; they are not an isolated codec benchmark or reproducibility claim.

[Reference ISO](https://github.com/KailanBess/Shoal/actions/runs/46486599760/artifacts/15410733804), [build reports](https://github.com/KailanBess/Shoal/actions/runs/46486599760/artifacts/15412331278) and [UEFI frames/logs](https://github.com/KailanBess/Shoal/actions/runs/46486599760/artifacts/15412337524) are retained under the workflow's bounded artifact policy. Reviewed frame 180 shows the stock KDE desktop/CachyOS Hello in a diskless, networkless KVM fixture with virtio graphics, two virtual CPUs and 8 GiB RAM. No Shoal app-launch acceptance is attributed to the baseline, and no installed system or physical hardware was tested.

## Native application rendering

Aquarium's native Linux subset passed its core checks and an actual Xvfb launch/render/lifetime smoke on an Ubuntu runner. The captured window contained 1,085 colors and was visually reviewed. This proves the application can render on that Linux test environment. It does not prove its launch or package observations inside the live ISO; Ubuntu correctly reports pacman unavailable.

The suite's remaining five Linux applications and full Aquarium feature parity are still open in the [Linux acceptance ledger](LINUX-APPS.md).

## UEFI observation: working desktop and application launches

The initial diskless/networkless QEMU run used UEFI, TCG, two virtual CPUs, 4 GiB RAM and legacy VGA. Serial evidence shows the Shoal-branded GRUB menu and selected CachyOS kernel. The 180- and 360-second frames show a black screen with a graphical cursor. A working KDE desktop or app launch was not established.

The initial observation job's success means screenshots and logs were captured; it is not a desktop pass. A later replay was canceled by a workflow concurrency defect; the fixed groups now ensure unrelated labels cannot cancel active observation/build work. A process-group selection attempt also failed before QEMU because of sudo policy; the final helper immediately drops to the runner UID/GID with process-scoped KVM access and preflights that identity before downloading the image.

The [completed retained-ISO replay](https://github.com/KailanBess/Shoal/actions/runs/46479679148) used KVM, virtio graphics, 8 GiB RAM and two virtual CPUs. Reviewed frames show a normal KDE desktop by 60 seconds, persistent through 300 seconds. Aquarium and FishBowl both opened through normal KRunner launch routes and rendered their actual interfaces. The journal records successful liveuser authentication and Wayland session startup. This establishes the observed diskless live desktop and initial application launch milestone on this fixture. It does not establish installed-system or physical-device acceptance.

The same frames found two integration defects: Aquarium's installed-package responses were unrecognized, and CachyOS Hello covered the first desktop instead of making Shoal Welcome prominent. Preview.2's rebuilt image and reviewed initial captures verify the corrected package observations and welcome behavior, as recorded above.

## Limits and publication

The image is unsigned, package repositories were recorded rather than frozen, and installed-system persistence, updates/recovery, physical hardware, controllers and Secure Boot remain unqualified. No personal computer disk was attached or modified.

Owner publication authorization does not change the licenses of owner-written code or third-party components. Retain package notices and corresponding-source information when preparing binary assets. GitHub requires each release asset to be under 2 GiB; this image needs smaller parts with per-part hashes and an independently verified final ISO hash. [GitHub release limits](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases).
