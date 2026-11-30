# Measured development build record

Updated 2026-11-30. Evidence here distinguishes generated artifacts, observed application rendering and a usable booted desktop.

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

The unchanged upstream baseline reached ISO generation, then its wrapper failed final ownership handling. It is retained as failure evidence, not counted as a successful reference baseline. The later Shoal build uses its own guarded wrapper and completed.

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
