# Shoal development roadmap

Milestones remain subject to acceptance. Source locking, ISO builds, live UEFI desktop boot, native packages for all seven applications, startup profiles and bounded root/EFI recovery are implemented and have recorded checks. The public download remains preview.2; seven-app preview.3 installation acceptance is still open. The real Calamares wizard completed on the retained candidate, but its first disk boot failed because the bootloader was skipped. The correction and persistent pacman-keyring setup require a rebuilt-image installation test. See [measured evidence](BUILD-EVIDENCE.md), [the development preview](PREVIEW.md) and [the project checklist](CHECKLIST.md).

## 1. Build foundation

Use CachyOS as the selected base. Select build architectures and CPU/GPU/device requirements without promising universal compatibility. Pin the upstream CachyOS-Live-ISO revision and maintain Shoal ISO profiles and package definitions here. Record repository/package inputs and license obligations; validate builds on a supported Linux builder before claiming reproducibility. Do not modify existing app repositories or install anything on the development PC.

## 2. FishBowl-first prototype

Package an approved FishBowl Linux revision with attribution and required license/source material. Prototype launch from a normal desktop, then controller-first startup with a reliable desktop fallback. Test process exit, controller focus, missing drives and profile recovery. Qualify a dedicated gaming session separately.

## 3. PC and handheld experience

Provide shared styling and separate device profiles. Cover controller-only setup, touch keyboard, display scaling, audio, network and Bluetooth. Add supported power controls and battery status; qualify docking and repeated suspend/resume on actual hardware.

## 4. App integrations

Build and integrate Linux editions of all seven apps as required OS applications: Aquarium, FishBowl, FishNet, FishTank, File Organizer, Device Inventory and Workspace Launcher. Follow [the Linux app requirements](LINUX-APPS.md); maintain per-feature parity ledgers, native packages and installed-system acceptance tests. Scope FishTank's Linux security functions separately from Windows-only protection. Preserve dependency boundaries and user data; do not assume Windows-protected secrets or window-hosting APIs transfer.

## 5. Recovery and preview release

Test ISO boot/install, fallback, full pacman upgrades, interrupted transactions and documented recovery in VMs. Qualify Btrfs snapshot coverage and boot/kernel restoration; do not assume immutable-image or atomic rollback behavior. Test games, input, graphics, storage, suspend and docking on named physical devices. Test interrupted profile writes and save restores. Document limitations and licenses, establish ISO/package signing and key ownership and publish clearly labeled preview artifacts only after acceptance checks pass.

A VM pass is not evidence of handheld compatibility. An OS rollback is not a user-data backup.
