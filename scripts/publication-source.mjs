export const IMAGE_INPUTS = Object.freeze([
  'scripts/retain-image-repositories.py',
  'global.json', 'scripts/check-managed-toolchain.mjs',
  'scripts/write-image-receipt.mjs',
  'scripts/apply-calamares-filesystems.py',
  'LICENSE', 'LICENSING.md', 'scripts/audit-managed-dependencies.mjs',
  'config/source-lock.json', 'config/preview.json', 'desktop', 'src', 'packages',
  'config/installer-upstream.json', 'config/installed-required-packages.json',
  'scripts/bootstrap-builder.sh', 'scripts/build-preview.sh', 'scripts/stage-preview.mjs',
  'scripts/prepare-profile.sh', 'scripts/validate-foundation.mjs',
  'scripts/collect-dependency-notices.py', 'tests/Aquarium.Linux.Checks',
  'tests/FishBowl.Corner.Checks', 'tests/FishNet.Linux.Checks',
  'tests/FishTank.Linux.Checks', 'tests/Shoal.Utilities.Checks', 'patches',
  'config/fishbowl-corner-overlay.json', 'scripts/apply-fishbowl-corner.py',
  'scripts/preflight-installer-package.py', 'scripts/check-installer-profile.py',
  'scripts/write-package-assets.py', 'config/calamares-runtime.json',
  'scripts/build-calamares-runtime.sh', 'scripts/verify-installer-linkage.py'
]);

export function verifyImageSource(buildSource, tagSource, mainSource, git) {
  if (![buildSource, tagSource, mainSource].every(value => /^[a-f0-9]{40}$/.test(value))) throw Error('Invalid source object');
  git(['merge-base', '--is-ancestor', buildSource, mainSource]);
  git(['merge-base', '--is-ancestor', tagSource, mainSource]);
  git(['diff', '--quiet', buildSource, tagSource, '--', ...IMAGE_INPUTS]);
}

