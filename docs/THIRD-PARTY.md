# Distribution notices and corresponding sources

Shoal is an aggregate of separately licensed system packages and owner-written integration/apps. Publication authorization does not select a new license for the owner's code or replace component licenses. Preserve each file/package's notices; differing GPL versions in unrelated files do not by themselves establish a conflict.

The development image retains package-owned `/usr/share/licenses`, the local pacman database, and third-party runtime notices shipped in self-contained app payloads. `scripts/inspect-iso.sh` extracts those records from the actual retained ISO, and `collect-notices.py` records each package version, declared licenses/upstream URL and notice hashes. Its report explicitly does not claim a complete corresponding-source audit.

## Exact Shoal integration inputs

- Shoal build source: the exact commit in the per-run `shoal-source.txt` and release build record.
- CachyOS profile/build source: [`b0ebcae291b104765a60e330a5d25a26a69a2234`](https://github.com/CachyOS/CachyOS-Live-ISO/tree/b0ebcae291b104765a60e330a5d25a26a69a2234). Its root license and individual shell headers are retained; Shoal staging operates on this separate checkout.
- First measured ISO's FishBowl source: [`b8d406ae1c4a598696d5ab7c0b6a071d8e179a98`](https://github.com/KailanBess/FishBowl/tree/b8d406ae1c4a598696d5ab7c0b6a071d8e179a98). The next preview pins verified released version 1.34.0 at [`bbb634c9f781db5999b8a2d1e31ad5c22dde45f4`](https://github.com/KailanBess/FishBowl/tree/bbb634c9f781db5999b8a2d1e31ad5c22dde45f4); actual per-run metadata identifies which source was built.
- Aquarium icon reference: exact source and hash in `config/preview.json`; native Linux code is in this Shoal repository.
- .NET/Avalonia/runtime package versions and package-content hashes are retained in `nuget-package-hashes.txt`. The first ISO exposed a concrete gap: app directories did not contain dependency notice text. Subsequent packages explicitly retain license/notice entries and original `.nuspec` attribution/repository metadata from each restored NuGet archive after verifying its SHA-512 content hash. These records live under each app's package-owned `/usr/share/licenses/.../dependencies` directory and are also retained as build reports. Shared MIT permission text accompanies packages declaring MIT; no license is selected for owner-written code.

## System package source metadata

The build retains its actual package inventory and repository databases. Arch package build repositories are maintained in [Arch Linux packaging](https://gitlab.archlinux.org/archlinux/packaging/packages); CachyOS-specific recipes are maintained in [CachyOS-PKGBUILDS](https://github.com/CachyOS/CachyOS-PKGBUILDS) and [kernel sources](https://github.com/CachyOS/linux-cachyos). Use the inventoried package base/version and the matching historical recipe/patch/source versions, rather than assuming the current branch is the corresponding source for an older binary.

Before claiming that a public binary distribution's source obligations are satisfied, verify the applicable license requirements against these exact versions and make required corresponding sources/patches accessible alongside the binary or by a license-permitted source-access arrangement. A generic upstream link or an inventory alone is not a declaration that every such obligation has been discharged. Record concrete missing/unavailable inputs if encountered; do not infer one blanket license for the OS.
