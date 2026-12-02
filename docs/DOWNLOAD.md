# Development ISO download format

The live preview is larger than GitHub's per-asset limit. A prepared release distributes numbered 1 GiB parts, `download.json`, `SHA256SUMS` for the parts, `ISO-SHA256SUMS` for the reconstructed image, and `Join-ShoalIso.ps1`. Parts are pieces of one ISO; they are not individually bootable.

Seven-app previews also attach the ten exact native package archives used by the image: seven apps, their shared utilities runtime, the system helper and installer. `PACKAGES.json` records each identity, size, SHA-256 and exact build source; `PACKAGE-SHA256SUMS` checks the package bytes. `FISHBOWL-OVERLAY.json` records the pinned FishBowl source and Shoal corner adapter. These archives are unsigned development packages and do not establish a custom update repository. Keep normal pacman signature checks enabled. Downloading or verifying an archive does not install it.

`SYSTEM-SOURCES.json` identifies the source-collection run for this exact image and the hashes/sizes of attached `source-system-*` assets. It records measured coverage and unresolved inputs separately. Exact recipe/source retention is additional to the integration source archives; its recorded partial status is preserved.

`SOURCE-METADATA.json` identifies the exact ISO build commit, reviewed release-tag commit and publication commit separately. Runtime/package/profile inputs are checked unchanged; later documentation and publishing helpers may differ. Exact build source archives and the measured build record accompany the image.

Download every part and the manifest/checksum files from the same release into one new folder. Allow approximately twice the ISO size so parts and the joined image fit together. A checksum checks integrity, not publisher identity or Secure Boot trust; this preview has no detached signing key.

## Windows

Review the supplied script, then run it in PowerShell from the download folder:

```powershell
.\Join-ShoalIso.ps1 -Directory .
```

The script checks each part's name, size and SHA-256 before creating the ISO, refuses to overwrite an existing image, and verifies the final image hash. It does not write to USB drives, change boot settings or install anything. If local script policy prevents execution, use the manual Linux joining method on a disposable Linux system rather than changing machine-wide policy.

## Linux

```sh
# Substitute the single ISO prefix from this release; keep part numbers in order.
# The subshell stops on failure and refuses to overwrite an existing image.
(
  set -eC
  sha256sum -c SHA256SUMS
  cat shoal-YYYY.MM.DD-x86_64.iso.part* > shoal-YYYY.MM.DD-x86_64.iso
  sha256sum -c ISO-SHA256SUMS
)
```

Continue only after both checksum commands pass. Preview.3 passed the documented disposable-VM installation, seven-app and pacman/reboot scenarios in [BUILD-EVIDENCE.md](BUILD-EVIDENCE.md). Follow that release's measured limits and use a disposable VM first. Physical hardware, Secure Boot and full Windows feature parity remain unqualified.
