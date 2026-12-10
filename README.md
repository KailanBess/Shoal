# Shoal

Your games. One current.

Owner-written code is available under the [MIT license](LICENSE), within the [licensing scope](LICENSING.md). Independent contributions and third-party material retain their own terms.

**Development download:** [Shoal OS 0.1.0-preview.3](https://github.com/KailanBess/Shoal/releases/tag/v0.1.0-preview.3). Includes all seven native apps and the standard pacman command line. Download every numbered ISO part and follow the [verified joining instructions](docs/DOWNLOAD.md). All forty public asset identities and bytes passed verification. This is an unsigned development preview for the documented VM scenarios; physical hardware and Secure Boot remain unqualified.

**The unchanged public image still needs the kernel-maintenance fix:** a real kernel upgrade exposed stale BLS boot entries and a subsequent `/boot` mount failure. A disposable public-preview VM explicitly patched with the new maintenance package has now passed a 125-package upgrade and a `7.3.5` to `7.3.7` kernel reboot, including seven apps, Inventory data and package trust. [Exact patched-preview receipt](docs/evidence/patched-preview-kernel-transition-review.json). That result does not qualify the unchanged public download.

Shoal OS is a fish-themed Linux gaming distribution in development for PCs and handhelds, centered on emulation and the Aquarium app family.

**Current security/maintenance candidate, not published:** [build 48653321018](https://github.com/KailanBess/Shoal/actions/runs/48653321018), source `ef0c5907e7f95386caced425edaad1ad7b2276a2`, contains the file-scanning, media-reference, process-limit and dependency-audit fixes, the owner's scoped MIT grant, native kernel maintenance and a separate upgrade boot check. Actual Calamares installation/root-and-EFI recovery, all ten package identities/payloads and both resource profiles have passed their recorded reviews. See the [current candidate evidence](docs/BUILD-EVIDENCE.md#current-kernel-maintenance-candidate) and [security boundaries](SECURITY.md). These fixes are not present in the unchanged public download. Contributor licensing, full source/native advisory applicability review and the remaining device/release qualifications stay open.

**Shoal OS 0.1.0-preview.3 is public with reviewed live and installed seven-app behavior.** [Build 46936042045](https://github.com/KailanBess/Shoal/actions/runs/46936042045) passed actual Calamares All done/receipt checks, writable normal-user app windows, real Inventory UI Save/hash/reboot, persistent signed-input tests and controlled recovery. Native pacman replaced zlib with CachyOS zlib-ng-compat and passed a final networkless seven-app/data/signature reboot. The kernel stayed unchanged. [Measured evidence](docs/BUILD-EVIDENCE.md) and [public verification](docs/evidence/preview3-public-download-review.json) preserve exact sources and scope. Physical devices/controllers, kernel transitions, interrupted upgrades, full source audit/reproducibility and complete Windows parity remain separate qualifications.

## Experience

- FishBowl as the controller-friendly game library and living-room interface.
- A normal desktop for setup, media and troubleshooting.
- Consistent appearance, controller navigation and readable dialogs.
- Optional Desktop, Living Room and Handheld startup profiles, with a normal desktop fallback; see [session profiles](docs/SESSION-PROFILES.md). Physical touch, battery and docking behavior needs device-specific acceptance.
- Reviewed emulator setup, authenticated record recovery and checkpointed native package operations. System recovery has explicit filesystem and boot-layout limits.

## Built-in Linux applications

The current candidate includes Linux editions of **Aquarium, FishBowl, FishNet, FishTank, File Organizer, Device Inventory and Workspace Launcher**, plus their shared runtime, system helper and offline installer. Linux packaging and adaptations are maintained here. Implementation and source/UI checks do not replace installed-image acceptance or establish every Windows feature on Linux. See [Linux editions and acceptance requirements](docs/LINUX-APPS.md) and the individual capability ledgers.

Existing apps retain their names and established shell/UI designs; the work is to port them to Linux. New apps and system interfaces use fish, ocean or body-of-water themed names and visuals. See the [naming and visual direction](docs/LINUX-APPS.md#naming-and-visual-direction).

## Project boundaries

Shoal is a separate project. The Aquarium, FishBowl, FishNet and FishTank Windows repositories retain their own releases. Shoal-specific Linux integration lives here; FishBowl uses an exact pinned Linux base with a recorded Shoal corner-launcher overlay.

Native Linux editions use Linux services, permissions and package ownership. They do not claim that Windows-only Defender, DPAPI, display embedding or other platform behavior is automatically available on Linux.

The selected foundation is **CachyOS**, with Shoal-specific ISO profiles, packages and integration maintained in this repository. Desktop and handheld configurations share the product design; hardware-neutral planning does not override upstream CPU requirements or certify every device. Pin upstream ISO-builder revisions and record package versions before releasing builds. No games, console BIOS, console firmware, keys or other content without redistribution permission are included.

## Documentation

Engineering has started: [source foundation and upstream review](docs/FOUNDATION.md), followed by the [development live-ISO build](docs/PREVIEW.md). Source validation stages/checks the profile; the separate manually requested **Development live ISO** workflow attempts the ISO build and retains evidence. Neither workflow publishes a Release.

Start with the [step-by-step build guide](docs/BUILD-GUIDE.md) and [installed-system acceptance](docs/INSTALLATION.md). Track the broader hardware and distribution work in the [project checklist](docs/CHECKLIST.md); use the measured evidence above for the exact accepted scope.

- [System design and app integration](docs/DESIGN.md)
- [Development roadmap](docs/ROADMAP.md)

Native command-line **pacman** and Konsole are included. Ordinary full upgrades use `sudo pacman -Syu`; optional `shoal-system` commands add a reviewed installed-layout checkpoint before their interactive pacman transaction. No separate pacman service or competing ZIP updater is introduced. A signed custom-app update repository is not configured. Btrfs recovery depends on snapshot coverage and matching boot files; it does not provide power-failure atomicity or back up user saves.

Upstream references: [CachyOS ISO builder](https://github.com/CachyOS/CachyOS-Live-ISO), [Handheld Edition](https://wiki.cachyos.org/installation/installation_handheld/) and [snapshot recovery](https://wiki.cachyos.org/configuration/btrfs_snapshots/).
