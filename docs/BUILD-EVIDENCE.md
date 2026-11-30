# Measured development build record

Updated 2026-11-30. Evidence here distinguishes generated artifacts, observed application rendering and a usable booted desktop.

## Completed ISO build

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

The same frames found two integration defects: Aquarium's installed-package responses were unrecognized, and CachyOS Hello covered the first desktop instead of making Shoal Welcome prominent. Preview.2 source uses an explicit no-color, local-only package query configuration and masks the duplicate upstream welcome. It also pins FishBowl 1.34 and retains hash-verified restored dependency notices. Those fixes require their own rebuilt ISO and reviewed captures before publication.

## Limits and publication

The image is unsigned, package repositories were recorded rather than frozen, and installed-system persistence, updates/recovery, physical hardware, controllers and Secure Boot remain unqualified. No personal computer disk was attached or modified.

Owner publication authorization does not change the licenses of owner-written code or third-party components. Retain package notices and corresponding-source information when preparing binary assets. GitHub requires each release asset to be under 2 GiB; this image needs smaller parts with per-part hashes and an independently verified final ISO hash. [GitHub release limits](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases).
