# Distribution notices and corresponding sources

Shoal combines separately licensed system packages and owner-written integration/apps. Publication authorization does not select a new license for the owner's code or replace component licenses. Preserve each component's notices and applicable license options; an OS aggregate does not acquire one blanket license.

The measured source set below applies to replacement build 46936042045 at source 6a1971afca2e752f215ff871ecc391683a42eb0e. Source collection 46939158221 passed and was independently checked against exact prior/current retained inventories and repository databases. Matching-image preparation, live/actual installed and controlled-recovery checks passed; online pacman/reboot review and public-byte verification also passed. Source coverage remains partial as recorded. Earlier candidate archives and manifests retain their original identities in the build history.

The image retains package-owned `/usr/share/licenses`, the local pacman database and third-party app notices. `inspect-iso.sh` and `collect-notices.py` extract the actual image's package versions, declared licenses, URLs and notice hashes. The release attaches `inventory.json` and `iso-notices.tar.gz`. These inventories do not claim a complete corresponding-source audit.

## Exact integration and native app inputs

- `SOURCE-METADATA.json` distinguishes the exact ISO build commit from the release tag and later documentation/orchestration commits. The seven-app image from [build 46936042045](https://github.com/KailanBess/Shoal/actions/runs/46936042045) uses Shoal source `6a1971afca2e752f215ff871ecc391683a42eb0e`. `source-Shoal.tar.gz` retains its native Aquarium, FishNet, FishTank and utilities, system/installer helpers, corner adapter, tests and packaging recipes.
- `source-CachyOS-Live-ISO.tar.gz` retains the pinned [CachyOS profile/build source](https://github.com/CachyOS/CachyOS-Live-ISO/tree/b0ebcae291b104765a60e330a5d25a26a69a2234) with its component notices.
- `source-FishBowl.tar.gz` retains FishBowl 1.34.0 at [bbb634c9f781db5999b8a2d1e31ad5c22dde45f4](https://github.com/KailanBess/FishBowl/tree/bbb634c9f781db5999b8a2d1e31ad5c22dde45f4). Shoal's corner changes are in the Shoal archive; `FISHBOWL-OVERLAY.json` records the base and changed file hashes.
- Original icon references/hashes are in `config/preview.json` and package reference files. Optional user-imported character art is separate.

NuGet archives are checked against SHA-512 before retaining their license/notice entries, original `.nuspec` attribution/repository metadata and content hashes. Records are under each app's `/usr/share/licenses/.../dependencies` and in build evidence. Declared MIT dependencies retain shared MIT permission text; this does not select a license for owner-written code.

FishNet retains replaceable `TagLibSharp.dll` 2.3.0, LGPL text, rebuilding directions and matching source at `/usr/share/doc/fishnet-shoal/third-party-source/taglib-sharp-2.3.0.tar.gz`. The [upstream commit](https://github.com/mono/taglib-sharp/tree/b5ae84f2e84087bf160bb0471420200dd2b5d809) is pinned; archive SHA-256 is `2e54eb7382991caeafd2ac414ca5ab6ca2a4d2b5fe9bba4d8abff3fc1b308195`. It is available in the ISO and attached FishNet package. This records matching-release source access, without claiming independently reproduced NuGet bytes.

## Measured system source access

`SYSTEM-SOURCES.json` binds attached `source-system-*` assets to the exact image build, package-inventory hash and source-collection run. Each asset has a size and SHA-256. The mapping records installed versions, repository binary hashes, historical recipe commits, declared URLs and verified retained input hashes.

[Collection 46939158221](https://github.com/KailanBess/Shoal/actions/runs/46939158221) binds this exact image to the 176 of 178 declared source inputs retained across 64 focused package-base/version groups by [the original collection and supplement](https://github.com/KailanBess/Shoal/actions/runs/46690452632). The original supplement repaired eight inputs. Reuse compared both actual inventories and their authoritative repository descriptors: all 90 relevant package identities/binary descriptor hashes and all fixed recipe/source declarations were unchanged. Original bundle bytes and historical provenance remain intact; fresh mapping/build evidence and the prior manifest are retained separately. Source declarations are read as data; upstream build scripts are not executed.

Fourteen review items remain explicit, and `completeCorrespondingSourceAudit` stays false. These include unavailable exact input bytes and conditional build/dependency closure not yet proved. A separate [vpnc receipt](https://github.com/KailanBess/Shoal/blob/c32ef3503c92cc350f841f6a0ce24bc89c7414d4/docs/evidence/vpnc-preferred-source.json) distinguishes an unused floating wiki declaration from shipped Markdown matching retained pinned source; it states the limits of its binary-package comparison. Other licenses and file-level firmware notices require their own applicable review; the focused collection does not declare them exempt.

See [SYSTEM-SOURCES.md](https://github.com/KailanBess/Shoal/blob/c32ef3503c92cc350f841f6a0ce24bc89c7414d4/docs/SYSTEM-SOURCES.md) for scope and unresolved cases. Retaining detached signatures is recorded separately from cryptographic verification. Generic homepages and moving branches are navigation aids, not substitutes for exact sources, patches, recipes and applicable source-access arrangements.
