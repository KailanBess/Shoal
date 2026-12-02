# Development live ISO

Status: [preview.3 is public](https://github.com/KailanBess/Shoal/releases/tag/v0.1.0-preview.3) with seven native Linux apps; preview.2 remains an older live subset. The replacement seven-app image passed live display review, actual successful Calamares finish/receipt, normal-user app/profile and UI Save/reboot/signature checks, plus bounded controlled recovery. Matching-image packages, source retention and preparation passed. Native pacman replaced zlib with CachyOS zlib-ng-compat, and the final networkless reboot passed seven-app/data/signature checks. The kernel stayed 7.3.5-2-cachyos; kernel-transition acceptance remains open. Publication and public-byte verification completed; the one-time request is fulfilled and disabled. See [measured evidence](BUILD-EVIDENCE.md); physical-device, interrupted-upgrade, Secure Boot, native full offline restore and full Windows-parity acceptance remain separate.

## What this increment implements

- A manually dispatched, read-only-token GitHub workflow on a disposable Ubuntu runner. A digest-pinned privileged Arch container performs the build; no persistent privileged runner or personal disk is involved.
- Exact CachyOS and FishBowl source commits, reviewed CachyOS file hashes and a full CachyOS signing-key fingerprint check. Arch/CachyOS package signatures remain required.
- A package-managed FishBowl Linux build with its core/schema tests, a desktop shortcut and explicit Living Room action. The locally built package is unsigned and enters only a separate local repository inside the isolated builder.
- A native [Aquarium Linux subset](AQUARIUM-LINUX.md), with the existing Aquarium icon/palette/sidebar/card design, actual suite package observations/library, app launch routes and explicit package-update review/delegation. It is independently packaged and has bounded status-parser checks; Windows Store/offline/recovery/appearance parity remains open.
- Native FishNet media, FishTank security/recovery, File Organizer, Device Inventory and Workspace Launcher packages, with explicit [Linux capability and acceptance ledgers](LINUX-APPS.md). Implementation is present; exact-image acceptance and platform limits are recorded separately.
- A Shoal-named ISO profile retaining upstream KDE, driver and recovery components. The **shoal** build calls `mkarchiso` directly; it does not execute the upstream destructive build wrapper, patch the builder's installed `mkarchiso`, or fetch its moving mirrorlist. The separate **baseline** mode deliberately runs that exact upstream wrapper inside the disposable container to establish a comparison, recording its downloaded mirrorlist.
- Shoal Welcome: real launch routes to FishBowl, KDE settings, files and system information. Its reviewed full-system-upgrade action opens `sudo pacman -Syu` in a terminal; the package manager asks for the final package confirmation. Closing Welcome returns to the desktop. No game, fullscreen loop or privileged operation autostarts.
- Removal of the upstream SSH enablement/password-login override and broad passwordless polkit rule. The live ISO still deliberately inherits **local autologin and local passwordless sudo for rescue**; it is not a hardened installed OS. This is stated in its welcome/motd documentation.
- Capacity/mount/loop preflight, build logs, exact package inventory, repository database copies, NuGet hashes, source records and ISO SHA-256 checksums. Failed attempts retain reports where available.
- After a successful ISO build, a separate diskless/networkless QEMU UEFI observer verifies the artifact checksum, captures screenshots at 60/180/360 seconds and retains serial/QEMU logs. This uses a throwaway firmware-variable file, no installed disk, and no host devices. Frames require review; a running VM process is not automatically a boot or desktop pass.

No games, console firmware, keys, emulators or scraped artwork are bundled by this integration. Upstream system packages and their license obligations still require inventory/review.

## Run source checks

```sh
node scripts/validate-foundation.mjs
node --test tests/*.test.mjs
bash -n scripts/bootstrap-builder.sh scripts/build-preview.sh packages/fishbowl/PKGBUILD
python -m py_compile desktop/shoal-welcome.py
python -m unittest discover -s tests -p 'test_*.py'
```

The source workflow also stages the real pinned profile and checks package configuration. Fixtures establish staging and refusal behavior, not a bootable image or GUI accessibility.

## Request a development build

After reviewing this branch, select **Actions → Development live ISO → Run workflow** on the intended source ref. Select **baseline** first (the default); record its successful logs/checksum, then request **shoal** in a separate run. The workflow is manual and never publishes a Release. Download the `shoal-*-development-live-*` and `shoal-build-evidence-*` artifacts from the run. Verify `SHA256SUMS` against the downloaded ISO before using it in a disposable VM.

Before the workflow exists on the default branch, a maintainer can explicitly add **shoal-build-baseline** or **shoal-build-preview** to a same-repository review PR. That label event builds the exact PR head in the same isolated runner. Fork PR labels do not qualify, unrelated labels do nothing, and ordinary source pushes do not start an ISO build. Remove/re-add the chosen label to request another attempt after fixing a build failure. This keeps preview builds possible without merging unverified source or enabling privileged `pull_request_target` execution. GitHub documents the default-branch requirement for [manual workflow dispatch](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow).

A later explicit development-build request supersedes an older in-progress request through workflow concurrency. Its source/run logs remain available; the workflow's always-run evidence step retains partial reports where possible. Source-only pushes do not supersede or restart an ISO build. No release or disk installation is part of this policy.

The initial attempt requires at least 50 GB available on its disposable builder and has a three-hour job timeout. These are engineering preflight settings, not measured final requirements. A hosted disk/loop/package failure must be fixed from retained evidence; it is not a reason to install a builder on a daily-use PC or buy capacity without measurements.

The pipeline requires a fresh checkout and refuses any existing `build` tree. It does not recursively delete old source/build trees. Local execution of the privileged script is deliberately rejected unless inside the marked disposable container at `/work`. The environment marker is a guard against accidental execution, not a security boundary against a malicious caller.

## Qualification still required

1. Verify the replacement image's exact package inventory, checksums, source-retention binding and prepared assets. Successful baseline and earlier builds are retained in the measured record; they do not qualify replacement bytes.
2. Extend live-session frame review to all seven apps and qualify the intended input, audio, networking, crash and desktop-fallback behavior. Controller/touch accessibility and physical hardware require separate evidence.
3. Require the standalone offline Shoal installer's explicit successful finish, protected completion receipt, normal-user app/profile checks, real UI Save, persistent signature checks and disk-only reboot. The c3 image's bootable disk did not override its finalizer failure. Physical installation remains unqualified.
4. Complete and qualify remaining feature-parity work against each Linux capability ledger. All seven editions are implemented; their individual platform differences and untested features remain explicit. Shoal Welcome is a separate setup surface.
5. Review FishBowl's owner license and third-party redistribution/source obligations, upstream per-file GPL notices, bundled package licenses, branding and Shoal's license before a public binary release. FishBowl's pinned source currently has no selected root license. This workflow is development tooling for the source owner, not a declaration of general redistribution rights.
6. Freeze or retain package inputs for repeatable builds. The builder image/source commits are fixed; rolling pacman repositories and NuGet restore still change. Inventories/hashes are evidence, not a reproducibility guarantee.
7. Verify system update/interruption, boot recovery/snapshots and user-save backup independently. Updating a live session is not installed-system update acceptance. No signing/Secure Boot or device compatibility is claimed.

`config/preview.json` retains all acceptance booleans as false. Successful workflow output creates a per-run result report rather than silently editing source qualification claims.

## Development compression

The unchanged upstream baseline retains its reviewed XZ preset. Shoal's development ISO uses **zstd level 6, 1 MiB blocks**, explicitly recorded in `config/preview.json` and the staged profile. The initial hosted baseline reached only 46% of root-filesystem compression after roughly 23 minutes, so the faster development preset reduces turnaround for artifact/VM checks at the cost of a larger ISO. The builder refuses a missing zstd capability. This is a preview performance choice; successful kernel decompression and boot still require the VM observation, and no byte-for-byte comparison to the XZ baseline is implied.

Profile preparation and a tiny real zstd encode/read probe run before compiling either app package. Source CI exercises the actual locked staged profile, checks the generated display-manager link and refuses to overwrite an existing target. `plasma-login-manager` supplies `usr/lib/systemd/system/plasmalogin.service` in the [official package file list](https://archlinux.org/packages/extra/x86_64/plasma-login-manager/files/); this also matches the pinned upstream desktop preparation. The build records its installed mkarchiso source and checks its `iso/arch/pkglist.x86_64.txt` contract before expensive work, then requires the actual report after building. This catches layout assumptions without presenting source checks as desktop-boot acceptance.

## Trust references

- CachyOS signing fingerprint: [official download validation](https://wiki.cachyos.org/cachyos_basic/download/), `882DCFE48E2051D48E2562ABF3B607488DB35A47`.
- CachyOS profile and build sources: exact revision in `config/source-lock.json`.
- Arch builder digest: resolved from Docker Hub's official `library/archlinux` `base-devel` OCI index on 2026-11-30; exact digest is retained in `config/preview.json`.
