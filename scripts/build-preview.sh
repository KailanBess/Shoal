#!/usr/bin/env bash
# Runs ONLY inside the ephemeral privileged Arch builder created by the workflow.
set -Eeuo pipefail
umask 022
[[ $(uname -s) == Linux && $(uname -m) == x86_64 && $EUID == 0 ]] || { echo 'Requires the isolated Linux x86-64 root builder.' >&2; exit 1; }
[[ ${SHOAL_EPHEMERAL_BUILDER:-} == yes && -f /.dockerenv ]] || { echo 'Refusing to run outside the disposable build container.' >&2; exit 1; }
[[ $(pwd -P) == /work && -f config/preview.json && ! -e build ]] || { echo 'Requires a fresh Shoal checkout mounted at /work; never reuses/deletes build trees.' >&2; exit 1; }
kind=${SHOAL_BUILD_KIND:-shoal}
[[ $kind == shoal || $kind == baseline ]] || { echo 'Unknown build kind.' >&2; exit 1; }
for tool in node git mkarchiso mksquashfs unsquashfs pacman repo-add bsdtar dotnet runuser mount umount losetup mpv ffmpeg pdftoppm qpdf clamscan; do command -v "$tool" >/dev/null; done
mkdir -p build/reports out
exec > >(tee build/reports/build.log) 2>&1
trap 'result=$?; df -h /work > build/reports/disk-after.txt; du -sh build > build/reports/build-size.txt; exit "$result"' EXIT
date -u --iso-8601=seconds > build/reports/started.txt
uname -a > build/reports/kernel.txt
df -h /work > build/reports/disk-before.txt
free -h > build/reports/memory.txt
[[ $(df --output=avail -k /work | tail -1) -ge 50000000 ]] || { echo 'At least 50 GB free builder space is required for this first measured attempt.'; exit 1; }
# Qualify the mount/loop operations before spending time on the package/ISO build.
mkdir build/mount-test
mount -t tmpfs -o size=1m tmpfs build/mount-test
umount build/mount-test
truncate -s 4M build/loop-test.img
loop=$(losetup --find --show build/loop-test.img)
losetup -d "$loop"
node scripts/validate-foundation.mjs .cache/cachyos-live-iso
node -e 'const fs=require("fs");const c=JSON.parse(fs.readFileSync("config/preview.json"));const cp=require("child_process");if(cp.execFileSync("git",["-C",".cache/fishbowl","rev-parse","HEAD"],{encoding:"utf8"}).trim()!==c.fishbowl.commit)throw Error("FishBowl source mismatch");'
if [[ $kind == shoal ]]; then
    node scripts/audit-managed-dependencies.mjs
    cp reports/security/managed-dependency-audit.json build/reports/managed-dependency-audit.json
fi
cp config/source-lock.json config/preview.json build/reports/
git rev-parse HEAD > build/reports/shoal-source.txt
pacman -Q > build/reports/builder-packages.txt
cp /etc/pacman.conf build/reports/builder-pacman.conf

if [[ $kind == baseline ]]; then
    # Deliberately execute the exact upstream baseline only in this disposable
    # container. Its source-relative cleanup and installed-mkarchiso edits must
    # never run on a personal/persistent host. No Shoal overlay is applied.
    [[ $(realpath .cache/cachyos-live-iso) == /work/.cache/cachyos-live-iso ]] || exit 1
    [[ ! -e .cache/cachyos-live-iso/build && ! -e .cache/cachyos-live-iso/out ]] || exit 1
    (cd .cache/cachyos-live-iso && bash buildiso.sh -p desktop)
    cp .cache/cachyos-live-iso/out/desktop/* out/
    cp .cache/cachyos-live-iso/archiso/airootfs/etc/pacman.d/cachyos-mirrorlist build/reports/baseline-downloaded-mirrorlist.txt
    cp -a /var/lib/pacman/sync build/reports/repository-databases
    (cd out && sha256sum ./*.iso > SHA256SUMS && sha256sum -c SHA256SUMS)
    printf '{"baselineBuild":"completed","vmBoot":"not-tested","signing":"unsigned"}\n' > build/reports/result.json
    echo 'Upstream baseline build completed; boot and hardware acceptance remain untested.'
    exit 0
fi

# Fail inexpensive layout/compressor assumptions before compiling app packages.
node scripts/stage-preview.mjs .cache/cachyos-live-iso /work/build/profile
bash scripts/prepare-profile.sh build/profile
cp build/profile/shoal-layout.txt build/reports/profile-layout.txt
cp "$(command -v mkarchiso)" build/reports/mkarchiso-source.sh
grep -Fq 'pkglist.${arch}.txt' build/reports/mkarchiso-source.sh || { echo 'Unrecognized mkarchiso package-list filename contract.'; exit 1; }
grep -Fq 'isofs_dir="${work_dir}/iso"' build/reports/mkarchiso-source.sh || { echo 'Unrecognized mkarchiso ISO-directory contract.'; exit 1; }
grep -Fq '"${isofs_dir}/${install_dir}/pkglist.${arch}.txt"' build/reports/mkarchiso-source.sh || { echo 'Unrecognized mkarchiso report-directory contract.'; exit 1; }
grep -Fq 'pacstrap_dir="${work_dir}/${arch}/airootfs"' build/reports/mkarchiso-source.sh || { echo 'Unrecognized built-root layout contract.'; exit 1; }
mkdir -p build/compression-probe/root
printf 'Shoal generated compression fixture\n' > build/compression-probe/root/fixture.txt
mksquashfs build/compression-probe/root build/compression-probe/probe.sqfs \
  -noappend -no-progress -comp zstd -Xcompression-level 6 -b 1M -processors 1 > build/reports/squashfs-capabilities.txt 2>&1
unsquashfs -s build/compression-probe/probe.sqfs >> build/reports/squashfs-capabilities.txt

# Download only the selected signed package, without installing it or running
# hooks. Fail changed audited templates before the expensive app/image builds.
mkdir build/installer-preflight-packages
pacman --sync --downloadonly --nodeps --nodeps --noconfirm --cachedir /work/build/installer-preflight-packages -- cachyos-calamares-staging
mapfile -t installer_preflight < <(find build/installer-preflight-packages -maxdepth 1 -type f -name 'cachyos-calamares-staging-*.pkg.tar.zst')
[[ ${#installer_preflight[@]} == 1 ]] || { echo 'Expected exactly one signature-checked installer package.'; exit 1; }
python scripts/preflight-installer-package.py "${installer_preflight[0]}" build/installer-preflight-root build/reports/preflight-installer-configuration
sha256sum "${installer_preflight[0]}" > build/reports/preflight-installer-package-sha256.txt
bsdtar -xOf "${installer_preflight[0]}" .PKGINFO > build/reports/preflight-installer-package-info.txt

# Only the source package build runs as an unprivileged account. It has no sudo
# permission, workflow token or access to host files outside this container mount.
owner_license() {
    git show HEAD:LICENSE > "$1/OWNER-LICENSE.txt"
    git show HEAD:LICENSING.md > "$1/LICENSING.md"
}
useradd --create-home --user-group shoal-build
mkdir -p build/fishbowl build/packages
cp packages/fishbowl/PKGBUILD build/fishbowl/
cp scripts/collect-dependency-notices.py packages/common/MIT-permission.txt build/fishbowl/
cp -a .cache/fishbowl build/fishbowl/source
mkdir -p build/fishbowl/shoal
git archive HEAD src/FishBowl.Corner.Core src/FishTank.Linux.Core src/Shoal.Utilities.Core src/Shared.Avalonia tests/FishBowl.Corner.Checks | tar -x -C build/fishbowl/shoal
python scripts/apply-fishbowl-corner.py build/fishbowl/source /work --references /work/build/fishbowl/shoal
cp build/fishbowl/source/SHOAL-CORNER-OVERLAY.json build/reports/fishbowl-corner-overlay.json
node -e 'const fs=require("fs");const c=JSON.parse(fs.readFileSync("config/preview.json"));fs.writeFileSync("build/fishbowl/SOURCE-NOTICE.txt",`FishBowl source: ${c.fishbowl.repository}\nCommit: ${c.fishbowl.commit}\nDevelopment build for the source owner. Redistribution/license review remains open.\nThird-party runtime and Avalonia notices remain in the published payload.\n`);'
printf 'Native corner overlay: exact Shoal commit %s, patches/fishbowl and src/FishBowl.Corner.Core. Pinned FishBowl base above is retained; this package includes reviewed Shoal source changes.\n' "$(git rev-parse HEAD)" >> build/fishbowl/SOURCE-NOTICE.txt
owner_license build/fishbowl
chown -R shoal-build:shoal-build build/fishbowl
runuser -u shoal-build -- bash -c 'cd /work/build/fishbowl && makepkg --noconfirm --nodeps'
mapfile -t packages < <(find build/fishbowl -maxdepth 1 -type f -name 'fishbowl-shoal-*.pkg.tar.zst')
[[ ${#packages[@]} == 1 ]] || { echo 'Expected one FishBowl package.'; exit 1; }
cp "${packages[0]}" build/packages/

# Build the native Aquarium subset from this exact Shoal commit, not from the
# mutable working tree or the independent Windows app repository.
mkdir -p build/aquarium/source
cp packages/aquarium/PKGBUILD packages/aquarium/pacman-query.conf desktop/aquarium.desktop build/aquarium/
cp scripts/collect-dependency-notices.py packages/common/MIT-permission.txt build/aquarium/
git archive HEAD src tests/Aquarium.Linux.Checks | tar -x -C build/aquarium/source
node -e 'const fs=require("fs");const cp=require("child_process");const sha=cp.execFileSync("git",["rev-parse","HEAD"],{encoding:"utf8"}).trim();fs.writeFileSync("build/aquarium/SOURCE-NOTICE.txt",`Shoal source: https://github.com/KailanBess/Shoal\nCommit: ${sha}\nAquarium Linux is an initial native subset, not Windows feature parity.\nOriginal icon reference is recorded in config/preview.json.\nOwner and dependency redistribution review remains open.\n`);'
owner_license build/aquarium
chown -R shoal-build:shoal-build build/aquarium
runuser -u shoal-build -- bash -c 'cd /work/build/aquarium && makepkg --noconfirm --nodeps'
mapfile -t aquarium_packages < <(find build/aquarium -maxdepth 1 -type f -name 'aquarium-shoal-*.pkg.tar.zst')
[[ ${#aquarium_packages[@]} == 1 ]] || { echo 'Expected one Aquarium package.'; exit 1; }
cp "${aquarium_packages[0]}" build/packages/

# Native FishNet's actual media/conversion/PDF adapters are checked against the
# builder backends installed during its complete initial package transaction.
mkdir -p build/fishnet/source
cp packages/fishnet/PKGBUILD scripts/collect-dependency-notices.py packages/common/MIT-permission.txt build/fishnet/
git archive HEAD src tests/FishNet.Linux.Checks desktop packages/fishnet | tar -x -C build/fishnet/source
printf 'Shoal source: https://github.com/KailanBess/Shoal\nCommit: %s\nNative FishNet Linux; separate replaceable managed dependencies and matching TagLib source/notices are retained.\n' "$(git rev-parse HEAD)" > build/fishnet/SOURCE-NOTICE.txt
owner_license build/fishnet
chown -R shoal-build:shoal-build build/fishnet
runuser -u shoal-build -- bash -c 'cd /work/build/fishnet && makepkg --noconfirm --nodeps'
mapfile -t fishnet_packages < <(find build/fishnet -maxdepth 1 -type f -name 'fishnet-shoal-*.pkg.tar.zst')
[[ ${#fishnet_packages[@]} == 1 ]] || { echo 'Expected one native FishNet package.'; exit 1; }
cp "${fishnet_packages[0]}" build/packages/

# Standalone utility packages share one native runtime; each app remains an
# independently owned executable/desktop entry and observed pacman identity.
mkdir -p build/utilities/source
cp packages/utilities/PKGBUILD scripts/collect-dependency-notices.py packages/common/MIT-permission.txt build/utilities/
git archive HEAD src tests desktop | tar -x -C build/utilities/source
printf 'Shoal source: https://github.com/KailanBess/Shoal\nCommit: %s\nNative File Organizer, Device Inventory and Workspace Launcher.\nRetained component notices do not assert complete Windows feature parity.\n' "$(git rev-parse HEAD)" > build/utilities/SOURCE-NOTICE.txt
owner_license build/utilities
chown -R shoal-build:shoal-build build/utilities
runuser -u shoal-build -- bash -c 'cd /work/build/utilities && makepkg --noconfirm --nodeps'
for package_name in aquarium-utilities-runtime-shoal fileorganizer-shoal deviceinventory-shoal workspacelauncher-shoal; do
    mapfile -t utility_packages < <(find build/utilities -maxdepth 1 -type f -name "$package_name-*.pkg.tar.zst")
    [[ ${#utility_packages[@]} == 1 ]] || { echo "Expected exactly one $package_name package."; exit 1; }
    cp "${utility_packages[0]}" build/packages/
done

mkdir -p build/system
cp packages/system/PKGBUILD build/system/
git show HEAD:desktop/shoal-system.py > build/system/shoal-system.py
git show HEAD:desktop/shoal-recovery.py > build/system/shoal-recovery.py
git show HEAD:desktop/shoal-session.py > build/system/shoal-session.py
git show HEAD:desktop/shoal-session.desktop > build/system/shoal-session.desktop
printf 'Shoal source: https://github.com/KailanBess/Shoal\nCommit: %s\nInstalled-system checkpoint and reviewed upgrade helper. Standard Python library dependencies retain Python licensing.\n' "$(git rev-parse HEAD)" > build/system/SOURCE-NOTICE.txt
owner_license build/system
chown -R shoal-build:shoal-build build/system
runuser -u shoal-build -- bash -c 'cd /work/build/system && makepkg --noconfirm --nodeps'
mapfile -t system_packages < <(find build/system -maxdepth 1 -type f -name 'shoal-system-*.pkg.tar.zst')
[[ ${#system_packages[@]} == 1 ]] || { echo 'Expected one system helper package.'; exit 1; }
cp "${system_packages[0]}" build/packages/

mkdir -p build/fishtank/source
cp packages/fishtank/PKGBUILD scripts/collect-dependency-notices.py packages/common/MIT-permission.txt build/fishtank/
git archive HEAD src tests desktop | tar -x -C build/fishtank/source
printf 'Shoal source: https://github.com/KailanBess/Shoal\nCommit: %s\nFishTank native Linux edition. Windows reference/icon origin: FishTank ad2d92319c19ac6d142b12849b1476fe0f457bfa; packages/fishtank/REFERENCE.json. No Windows-protected credential migration.\n' "$(git rev-parse HEAD)" > build/fishtank/SOURCE-NOTICE.txt
owner_license build/fishtank
chown -R shoal-build:shoal-build build/fishtank
runuser -u shoal-build -- bash -c 'cd /work/build/fishtank && makepkg --noconfirm --nodeps'
mapfile -t fishtank_packages < <(find build/fishtank -maxdepth 1 -type f -name 'fishtank-shoal-*.pkg.tar.zst')
[[ ${#fishtank_packages[@]} == 1 ]] || { echo 'Expected one native FishTank package.'; exit 1; }
cp "${fishtank_packages[0]}" build/packages/

mkdir -p build/installer/source
cp packages/installer/PKGBUILD build/installer/
git archive HEAD desktop config packages/installer | tar -x -C build/installer/source
printf 'Shoal source: https://github.com/KailanBess/Shoal\nCommit: %s\nOffline installer integration; Calamares and its configuration retain their own notices. Original configuration fixtures are CC0-1.0 and preserve SPDX headers.\n' "$(git rev-parse HEAD)" > build/installer/SOURCE-NOTICE.txt
owner_license build/installer
chown -R shoal-build:shoal-build build/installer
runuser -u shoal-build -- bash -c 'cd /work/build/installer && makepkg --noconfirm --nodeps'
mapfile -t installer_packages < <(find build/installer -maxdepth 1 -type f -name 'shoal-installer-*.pkg.tar.zst')
[[ ${#installer_packages[@]} == 1 ]] || { echo 'Expected one offline installer package.'; exit 1; }
cp "${installer_packages[0]}" build/packages/
repo-add build/packages/shoal-local.db.tar.gz build/packages/*.pkg.tar.zst
sha256sum build/packages/*.pkg.tar.zst > build/reports/local-package-sha256.txt
python scripts/write-package-assets.py build/packages out/packages "$(git rev-parse HEAD)"
cp build/reports/fishbowl-corner-overlay.json out/packages/FISHBOWL-OVERLAY.json
cp build/fishbowl/source/FishBowl.Avalonia/FishBowl.Avalonia.csproj build/reports/fishbowl-project.xml
find build/fishbowl/src/nuget -name '*.nupkg.sha512' -type f -print -exec cat {} \; > build/reports/nuget-package-hashes.txt
find build/aquarium/src/nuget -name '*.nupkg.sha512' -type f -print -exec cat {} \; >> build/reports/nuget-package-hashes.txt
tar -C build/fishbowl/src/dependency-notices -czf build/reports/fishbowl-dependency-notices.tar.gz .
tar -C build/aquarium/src/dependency-notices -czf build/reports/aquarium-dependency-notices.tar.gz .
tar -C build/utilities/src/dependency-notices -czf build/reports/utilities-dependency-notices.tar.gz .
tar -C build/fishtank/src/dependency-notices -czf build/reports/fishtank-dependency-notices.tar.gz .
tar -C build/fishnet/src/dependency-notices -czf build/reports/fishnet-dependency-notices.tar.gz .
cp build/fishbowl/src/dependency-notices/packages.json build/reports/fishbowl-nuget-packages.json
cp build/aquarium/src/dependency-notices/packages.json build/reports/aquarium-nuget-packages.json
cp build/utilities/src/dependency-notices/packages.json build/reports/utilities-nuget-packages.json
cp build/fishtank/src/dependency-notices/packages.json build/reports/fishtank-nuget-packages.json
cp build/fishnet/src/dependency-notices/packages.json build/reports/fishnet-nuget-packages.json
find build/utilities/src/nuget -name '*.nupkg.sha512' -type f -print -exec cat {} \; >> build/reports/nuget-package-hashes.txt
find build/fishtank/src/nuget -name '*.nupkg.sha512' -type f -print -exec cat {} \; >> build/reports/nuget-package-hashes.txt
find build/fishnet/src/nuget -name '*.nupkg.sha512' -type f -print -exec cat {} \; >> build/reports/nuget-package-hashes.txt

git -C .cache/cachyos-live-iso show -s --format=%ct HEAD > build/reports/source-epoch.txt
export SOURCE_DATE_EPOCH
SOURCE_DATE_EPOCH=$(git show -s --format=%ct HEAD)
mkarchiso -v -w /work/build/archiso-work -o /work/out /work/build/profile
python scripts/check-installer-profile.py /work/build/archiso-work/x86_64/airootfs /work/build/reports/validated-installer-profile
mapfile -t images < <(find out -maxdepth 1 -type f -name 'shoal-*.iso')
[[ ${#images[@]} == 1 ]] || { echo 'Expected one Shoal ISO.'; exit 1; }
[[ -s build/archiso-work/iso/arch/pkglist.x86_64.txt ]] || { echo 'mkarchiso did not emit its preflighted package-list report.'; exit 1; }
cp build/archiso-work/iso/arch/pkglist.x86_64.txt build/reports/iso-packages.txt
cp build/profile/pacman.conf build/reports/iso-build-pacman.conf
cp -a /var/lib/pacman/sync build/reports/repository-databases
(cd out && sha256sum shoal-*.iso > SHA256SUMS && sha256sum -c SHA256SUMS)
node -e 'const fs=require("fs");const c=JSON.parse(fs.readFileSync("config/preview.json"));fs.writeFileSync("build/reports/result.json",JSON.stringify({version:c.version,isoBuild:"completed",vmBoot:"not-tested",installedSystem:"not-tested",hardware:"not-tested",signing:"unsigned",packageInputs:"rolling-repositories-recorded-not-frozen"},null,2)+"\n");'
echo 'ISO build completed. This is not boot, installation, hardware or full-suite qualification.'
