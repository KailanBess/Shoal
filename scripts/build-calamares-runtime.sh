#!/usr/bin/env bash
# Only the disposable Arch container may build/install this development package.
set -Eeuo pipefail
[[ $EUID == 0 && $(uname -s) == Linux && $(uname -m) == x86_64 && -f /.dockerenv && ${SHOAL_EPHEMERAL_BUILDER:-} == yes && $(pwd -P) == /work ]] || exit 1
[[ ! -e build/calamares-runtime && ! -L build && ! -L out ]] || exit 1
mkdir -p build/reports build/packages out/sources build/calamares-runtime
exec > >(tee build/reports/calamares-build.log) 2>&1
git config --global --add safe.directory /work
git config --global --add safe.directory /work/.cache/calamares
python - <<'PY'
import hashlib,json,re,subprocess,urllib.request
from pathlib import Path
c=json.loads(Path('config/calamares-runtime.json').read_text())
assert c['schemaVersion']==1 and c['repository']=='https://github.com/CachyOS/cachyos-calamares.git'
assert re.fullmatch('[0-9a-f]{40}',c['commit']) and c['packageVersion']==c['sourceVersion']+'.git'+c['commit'][:9]
recipe=c['recipeReference']
assert recipe['repository']=='https://github.com/CachyOS/CachyOS-PKGBUILDS' and recipe['path']=='cachyos-calamares-staging/PKGBUILD'
assert re.fullmatch('[0-9a-f]{40}',recipe['commit']) and re.fullmatch('[0-9a-f]{64}',recipe['sha256'])
url='https://raw.githubusercontent.com/CachyOS/CachyOS-PKGBUILDS/'+recipe['commit']+'/'+recipe['path']
with urllib.request.urlopen(url,timeout=30) as response: original=response.read(256*1024+1)
assert len(original)<=256*1024 and hashlib.sha256(original).hexdigest()==recipe['sha256']
Path('out/sources/calamares-UPSTREAM-PKGBUILD').write_bytes(original)
assert subprocess.check_output(['git','-C','.cache/calamares','rev-parse','HEAD'],text=True).strip()==c['commit']
assert not any(line.startswith('160000 ') for line in subprocess.check_output(['git','-C','.cache/calamares','ls-tree','-r','HEAD'],text=True).splitlines())
lock=json.loads(Path('config/installer-upstream.json').read_text())
assert len(lock['files'])==9
for member,expected in lock['files'].items():
    name=Path(member).name
    source=name if name=='settings_offline.conf' else 'src/modules/'+('packages' if name=='packages_offline.conf' else Path(name).stem)+'/'+name
    data=subprocess.check_output(['git','-C','.cache/calamares','show','HEAD:'+source])
    assert hashlib.sha256(data).hexdigest()==expected, source
Path('build/reports/calamares-source-lock.json').write_text(json.dumps(c,indent=2)+'\n')
PY
# Normal signed full upgrade. Source compilation runs without root or sudo.
pacman -Syu --noconfirm --needed base-devel boost boost-libs cmake doxygen extra-cmake-modules git ninja \
 python python-jsonschema python-pyaml python-unidecode qt6-tools cachyos-installer-libs ckbcomp cryptsetup \
 dmidecode gptfdisk hwinfo kconfig kcoreaddons kcrash ki18n kparts kpmcore kservice kwidgetsaddons \
 libpwquality mkinitcpio-openswap networkmanager polkit-qt6 qt6-declarative qt6-svg rsync solid \
 squashfs-tools upower yaml-cpp qt6-imageformats python-toml
id shoal-build >/dev/null 2>&1 || useradd --create-home --user-group shoal-build
component=/work/build/calamares-runtime
mkdir "$component/source"
git -C .cache/calamares archive HEAD | tar -x -C "$component/source"
git -C .cache/calamares archive --format=tar HEAD > out/sources/calamares-pinned-source.tar
sha256sum out/sources/calamares-pinned-source.tar > build/reports/calamares-source-sha256.txt
python scripts/apply-calamares-filesystems.py "$component/source" --fix-filesystems
cp "$component/source/SHOAL-FILESYSTEM-OVERLAY.json" build/reports/
cp scripts/apply-calamares-filesystems.py out/sources/calamares-filesystem-overlay.py
cp packages/calamares/PKGBUILD "$component/"
git show HEAD:LICENSE > "$component/OWNER-LICENSE.txt"
git show HEAD:LICENSING.md > "$component/LICENSING.md"
cp config/calamares-runtime.json "$component/SOURCE-NOTICE.txt"
printf '\nShoal integration source: https://github.com/KailanBess/Shoal/tree/%s\n' "$(git rev-parse HEAD)" >> "$component/SOURCE-NOTICE.txt"
printf '\nPinned upstream source and license terms are retained separately. Owner MIT permission covers only Shoal integration code. Installer UI/install qualification remains required.\n' >> "$component/SOURCE-NOTICE.txt"
cp config/calamares-runtime.json out/sources/
cp packages/calamares/PKGBUILD out/sources/calamares-PKGBUILD
chown -R shoal-build:shoal-build "$component"
trap 'result=$?; if [[ -f /work/build/calamares-runtime/src/build/CMakeCache.txt ]]; then cp /work/build/calamares-runtime/src/build/CMakeCache.txt /work/build/reports/calamares-CMakeCache.txt; fi; exit "$result"' EXIT
runuser -u shoal-build -- bash -c 'cd /work/build/calamares-runtime && makepkg --noconfirm'
mapfile -t built < <(find "$component" -maxdepth 1 -type f -name 'shoal-calamares-*.pkg.tar.zst')
[[ ${#built[@]} == 1 ]] || exit 1
cp "${built[0]}" build/packages/
sha256sum "${built[0]}" > build/reports/calamares-package-sha256.txt
bsdtar -xOf "${built[0]}" .PKGINFO > build/reports/calamares-package-info.txt
pacman -U --noconfirm -- "${built[0]}"
python scripts/verify-installer-linkage.py / /work/build/reports/calamares-builder-linkage.json
mkdir build/installer-preflight-packages
cp "${built[0]}" build/installer-preflight-packages/
python scripts/preflight-installer-package.py "build/installer-preflight-packages/$(basename "${built[0]}")" build/installer-preflight-root build/reports/preflight-installer-configuration
pacman -Q > build/reports/calamares-builder-packages.txt
