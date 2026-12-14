# Shoal project checklist

Implementation status: 2026-12-14. Checked items qualify only their stated scope. Native implementation, source/UI tests, live boot, controlled extraction/recovery and actual Calamares installation are separate gates. Follow [measured evidence](BUILD-EVIDENCE.md) and [current preview scope](PREVIEW.md).

The December 14 rebuild is disqualified because its actual installer cannot load libkpmcore.so.13. Earlier checked acceptance items retain their named older-image scope; replacement-image acceptance remains open. See [the current failed-image receipt](evidence/dec14-image-disqualification.json).

## Confirmed

- [x] Separate `KailanBess/Shoal` repository.
- [x] Shoal name and tagline: Your games. One current.
- [x] CachyOS selected as the base.
- [x] PC and handheld product scope; hardware-neutral planning.
- [x] Keep Shoal Linux integration in its own repository; existing Windows app releases retain independent ownership.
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
- [x] Record the owner's MIT choice for code they own and include its grant/scope in new package builds. Independent contributions and existing public image metadata retain their own identities and terms.
- [x] Validate a disposable Linux builder; record capacity and privileges.
- [x] Build an unchanged upstream baseline and review its stock UEFI desktop.
- [x] Record source/package/repository inputs and baseline hashes.
- [x] Implement development live-ISO profile staging, pinned FishBowl package, isolated build wrapper and Shoal Welcome; actual live build/boot evidence is recorded.
- [x] Complete seven-app live-session frame review beyond the earlier Aquarium/FishBowl observations.
- [x] Complete explicit successful Calamares finish/receipt and seven-app installed acceptance on the rebuilt image.
- [x] Build/package a fixed FishBowl Linux revision with retained dependency notices and exact source metadata.
- [ ] Test controller-first launch, crash recovery and desktop fallback.
- [x] Implement Desktop, Living Room and Handheld startup profiles with normal desktop fallback; physical-device behavior is unqualified.
- [ ] Validate first-run controls, keyboard/touch, audio, display and networking.
- [x] Delegate system updates to native pacman with normal authentication and a guarded installed-layout checkpoint helper; no custom signed-app repository is claimed.
- [x] Test bounded root/EFI snapshot recovery and local fixture package transactions on disposable VM disks.
- [x] Qualify packaged native root/EFI restore after actual Calamares installation, incorrect-confirmation refusal, preserved previous root/home, and a disk-only seven-app/data/signature reboot on the fresh security candidate.
- [x] Audit native managed/transitive NuGet dependencies and record conservative exact-image Arch advisory coverage; complete native-package applicability/patch review remains open.
- [x] Qualify a native online full-upgrade request and subsequent networkless app/data/signature reboot checks; exact changed-package/kernel scope is in the measured receipt.
- [x] Qualify one actual `7.3.5` to `7.3.7` kernel transition on the explicitly maintenance-patched public-preview VM, with final app/data/package-trust reboot checks. The unchanged public image remains affected; this is not an arbitrary-upgrade or hardware claim.
- [x] Verify eight native Btrfs/FAT recovery exception/abrupt-exit boundaries, preserving roots, boot backup, home, entropy and honest journals. This generated-filesystem lab is separate from a bootable installed OS and power loss; see the [receipt](evidence/recovery-interruption-review.json).
- [ ] Qualify interrupted upgrades, power-loss recovery, kernel rollback across versions and separate user-backup restoration.
- [ ] Complete feature-parity acceptance for all seven editions; current Aquarium, FishNet, FishTank and utility ledgers document their implementations and limits.
- [x] Implement/package and render the initial native Aquarium Linux subset; [feature ledger](AQUARIUM-LINUX.md).
- [ ] Complete Aquarium Linux feature parity.
- [x] Implement/package FishNet Linux with native UI/backend source checks.
- [x] Implement/package FishTank Linux with explicit read-only Linux observations and separate authenticated recovery boundaries; Windows protection is not claimed.
- [x] Implement/package File Organizer Linux.
- [x] Implement/package Device Inventory Linux.
- [x] Implement/package Workspace Launcher Linux with compositor limitations reported.
- [x] Verify all seven built-in Linux editions in the installed OS; list absent apps in intermediate previews.
- [x] Add read-only PR/source checks and a manual development live-ISO workflow; publication requires a separate explicit reviewed request.
- [x] Complete a real Shoal build run and verify downloaded artifact checksums; [measured evidence](BUILD-EVIDENCE.md).

## Preview acceptance

- [x] Diskless UEFI/KVM live desktop and initial Aquarium/FishBowl launches; [measured scope](BUILD-EVIDENCE.md).
- [x] Extract to a disposable virtual disk and boot/recover that controlled lab; [bounded evidence](BUILD-EVIDENCE.md).
- [x] Complete actual Calamares finish, protected receipt, disk-only normal-user boot, UI Save/hash/reboot and persistent signed-package trust on replacement build 46936042045. The older failed c3 candidate remains disqualified.
- [ ] Legal game fixture launch/exit/input/save restoration.
  The [original game emulation harness](GAME-EMULATION-ACCEPTANCE.md) passed real mGBA launch/input/exit, product save snapshot, busy-restore rejection, full hash restoration and reopened SRAM checks in run 48626338130. UI, installed-system and physical-controller acceptance remain separate.
- [ ] Update/interruption/profile corruption/recovery tests.
- [ ] All screens/dialogs/scaling/controller focus reviewed.
- [x] Fixed public asset allowlist and source-tree checks exclude private VM disks, generated installed fixture accounts and source screenshot uploads; all forty public asset bytes/identities were verified.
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

Preview.3 is public with reviewed live seven-app, actual Calamares/installed Save/reboot/trust, controlled recovery and native pacman package-replacement evidence. The kernel was unchanged. Remaining unchecked items retain their own hardware, feature-parity, source, backup and interruption scope; no stable/production qualification is implied.
