# Shoal project checklist

Implementation status: 2026-11-30. Checked source items mean the stated implementation/documentation exists, not that an ISO booted. Follow [the build guide](BUILD-GUIDE.md) and [current preview scope](PREVIEW.md) for evidence gates.

## Confirmed

- [x] Separate `KailanBess/Shoal` repository.
- [x] Shoal name and tagline: Your games. One current.
- [x] CachyOS selected as the base.
- [x] PC and handheld product scope; hardware-neutral planning.
- [x] Existing app repositories must remain unchanged.
- [x] All seven Linux editions required as built-in apps in the complete OS; see [Linux app requirements](LINUX-APPS.md).
- [x] Design, integration plan, roadmap and detailed build guide documented.

## Owner setup / decisions

- [x] Use x86-64/desktop as the working first prototype target; no device or CPU minimum qualified.
- [x] Verify Actions availability through actual source/build/observation runs.
- [ ] Select extra runner capacity only if a measured build limitation requires it.
- [ ] Arrange named physical test devices/testers later.

## Engineering

- [x] Pin upstream ISO-builder revision and review build entry points/configuration; [license and dynamic-input findings](FOUNDATION.md) remain release work.
- [x] Add source-lock validation, regression tests and a read-only source-check workflow.
- [x] Retain component-specific notices and exact integration source metadata/archives; see [third-party records](THIRD-PARTY.md).
- [ ] Complete the full corresponding-source audit and freeze dynamic package inputs before claiming full audit/reproducibility.
- [x] Validate a disposable Linux builder; record capacity and privileges.
- [x] Build an unchanged upstream baseline and review its stock UEFI desktop.
- [x] Record source/package/repository inputs and baseline hashes.
- [x] Implement development live-ISO profile staging, pinned FishBowl package, isolated build wrapper and Shoal Welcome; real build/boot acceptance remains open.
- [ ] Verify live-session and installed-system content separately.
- [x] Build/package a fixed FishBowl Linux revision with retained dependency notices and exact source metadata.
- [ ] Test controller-first launch, crash recovery and desktop fallback.
- [ ] Implement PC and handheld configuration profiles.
- [ ] Validate first-run controls, keyboard/touch, audio, display and networking.
- [ ] Implement full-system update ownership and privileged transaction handling.
- [ ] Test configured snapshots, boot/kernel recovery and separate user backups.
- [ ] Create feature-parity ledgers for all seven Linux editions.
- [x] Implement/package and render the initial native Aquarium Linux subset; [feature ledger](AQUARIUM-LINUX.md).
- [ ] Complete Aquarium Linux feature parity.
- [ ] Implement/package FishNet Linux.
- [ ] Implement/package FishTank Linux with Linux-specific security review.
- [ ] Implement/package File Organizer Linux.
- [ ] Implement/package Device Inventory Linux.
- [ ] Implement/package Workspace Launcher Linux.
- [ ] Verify all seven built-in Linux editions in the installed OS; list absent apps in intermediate previews.
- [x] Add read-only PR/source checks and a manual development live-ISO workflow; no automatic publication.
- [x] Complete a real Shoal build run and verify downloaded artifact checksums; [measured evidence](BUILD-EVIDENCE.md).

## Preview acceptance

- [x] Diskless UEFI/KVM live desktop and initial Aquarium/FishBowl launches; [measured scope](BUILD-EVIDENCE.md).
- [x] Install to disposable virtual disk and boot installed system; [bounded offline lab and recovery evidence](BUILD-EVIDENCE.md).
- [ ] Legal game fixture launch/exit/input/save restoration.
- [ ] Update/interruption/profile corruption/recovery tests.
- [ ] All screens/dialogs/scaling/controller focus reviewed.
- [ ] No personal data/secrets/test accounts in release output.
- [ ] Physical compatibility matrix has honest tested/untested results.
- [ ] Signing/Secure Boot status documented and tested if claimed.
- [ ] License inventory, notices, source obligations and Shoal license resolved.
- [x] Release tag/build-source identities, ISO parts, hashes, manifests and known issues prepared.
- [x] GitHub per-asset limits checked; all public parts/reconstructed image verified.
- [x] Development preview published with VM-first joining/use instructions and preserved source/evidence records; no earlier stable release exists.

## Not required now

- Reinstalling the owner's PC or changing any existing app repository.
- Buying a domain, server, certificate or paid runner before a demonstrated need.
- Supplying personal access tokens or signing keys in chat.
- Choosing a specific device merely to continue hardware-neutral design.

The development ISO built and booted in the documented fixture; reviewed live app launches/package observations are established. Installed-system, physical-device, full-suite and remaining release gates stay open. Update acceptance using actual per-run evidence.
