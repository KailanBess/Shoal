import { cpSync, existsSync, lstatSync, mkdirSync, readFileSync, writeFileSync, rmSync, realpathSync } from 'node:fs';
import { resolve, relative, isAbsolute, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { validateLock, verifyReviewedFiles } from './validate-foundation.mjs';

export function validatePreview(config) {
  if (config.schemaVersion !== 1 || !/^\d+\.\d+\.\d+-preview\.\d+$/.test(config.version ?? '')) throw new Error('Invalid preview version');
  if (config.architecture !== 'x86_64' || config.edition !== 'desktop-live') throw new Error('Unsupported preview target');
  if (config.compression?.algorithm !== 'zstd' || config.compression.level !== 6 || config.compression.blockSize !== '1M') throw new Error('Unsupported development compression preset');
  if (!/^archlinux@sha256:[a-f0-9]{64}$/.test(config.builderImage ?? '')) throw new Error('Builder must use an immutable digest');
  if (config.cachyosSigningFingerprint !== '882DCFE48E2051D48E2562ABF3B607488DB35A47') throw new Error('Unexpected signing fingerprint');
  if (config.aquariumReference?.repository !== 'https://github.com/KailanBess/Aquarium.git' || !/^[a-f0-9]{40}$/.test(config.aquariumReference.commit ?? '') || !/^[a-f0-9]{64}$/.test(config.aquariumReference.iconSha256 ?? '')) throw new Error('Invalid Aquarium reference');
  if (config.fishbowl?.repository !== 'https://github.com/KailanBess/FishBowl.git' || !/^[a-f0-9]{40}$/.test(config.fishbowl.commit ?? '') || !/^\d+\.\d+\.\d+$/.test(config.fishbowl.version ?? '')) throw new Error('Invalid FishBowl source');
  if (config.fishbowl.redistributionReview !== 'pending-owner-license-and-dependency-review') throw new Error('Unreviewed redistribution claim');
  const gates = ['isoBuilt', 'vmBooted', 'installedSystem', 'physicalHardware', 'secureBoot', 'reproduciblePackages'];
  if (!config.qualification || Object.keys(config.qualification).length !== gates.length || gates.some(gate => config.qualification[gate] !== false)) throw new Error('Unverified qualification claim');
  return config;
}

export function stagePreview(upstream, destination, project = resolve(dirname(fileURLToPath(import.meta.url)), '..')) {
  const lock = validateLock(JSON.parse(readFileSync(resolve(project, 'config/source-lock.json'), 'utf8')));
  const config = validatePreview(JSON.parse(readFileSync(resolve(project, 'config/preview.json'), 'utf8')));
  verifyReviewedFiles(lock, upstream);
  const base = realpathSync(project);
  const build = resolve(base, 'build');
  const target = resolve(destination);
  const rel = relative(build, target);
  if (!rel || rel.startsWith('..') || isAbsolute(rel) || existsSync(target)) throw new Error('Destination must be a new directory below the project build directory');
  // Reject linked parents, including a pre-existing build symlink. Never delete a previous tree.
  let current = base;
  for (const part of relative(base, dirname(target)).split(/[\\/]/)) {
    if (!part) continue;
    current = resolve(current, part);
    if (existsSync(current) && (!lstatSync(current).isDirectory() || lstatSync(current).isSymbolicLink())) throw new Error('Linked or invalid destination parent');
  }
  mkdirSync(dirname(target), { recursive: true });
  cpSync(resolve(upstream, 'archiso'), target, { recursive: true, verbatimSymlinks: true });
  const put = (path, contents) => {
    const file = resolve(target, path);
    // Never follow a copied parent link while installing an overlay.
    let parent = target;
    for (const part of relative(target, dirname(file)).split(/[\\/]/)) {
      if (!part) continue;
      parent = resolve(parent, part);
      if (existsSync(parent) && lstatSync(parent).isSymbolicLink()) throw new Error('Linked overlay parent');
    }
    try { if (lstatSync(file).isSymbolicLink()) rmSync(file); }
    catch (error) { if (error.code !== 'ENOENT') throw error; }
    mkdirSync(dirname(file), { recursive: true }); writeFileSync(file, contents);
  };
  let profile = readFileSync(resolve(target, 'profiledef.sh'), 'utf8');
  const upstreamCompression = "airootfs_image_tool_options=('-comp' 'xz' '-Xbcj' 'x86' '-b' '1M' '-Xdict-size' '1M')";
  if (!profile.includes(upstreamCompression)) throw new Error('Unrecognized upstream compression declaration');
  profile = profile.replace(upstreamCompression, "airootfs_image_tool_options=('-comp' 'zstd' '-Xcompression-level' '6' '-b' '1M')");
  profile = profile.replace('iso_name="cachyos"', 'iso_name="shoal"')
    .replace('iso_label="COS_', 'iso_label="SHOAL_')
    .replace('iso_publisher="CachyOS <https://cachyos.org>"', 'iso_publisher="Shoal community preview; CachyOS derivative"')
    .replace('iso_application="CachyOS Live/Rescue DVD"', 'iso_application="Shoal development live environment"');
  profile += '\nfile_permissions["/usr/bin/shoal-welcome"]="0:0:755"\n';
  put('profiledef.sh', profile);
  if (existsSync(resolve(target, 'grub/grub.cfg'))) {
    const grub = readFileSync(resolve(target, 'grub/grub.cfg'), 'utf8')
      .replace('CACHYOS_VERSION="GIT"', `CACHYOS_VERSION="${config.version}"`)
      .replace('Welcome to CachyOS', 'Welcome to Shoal OS')
      .replace('menuentry "CachyOS"', 'menuentry "Shoal OS (CachyOS kernel)"');
    put('grub/grub.cfg', grub);
  }
  const packages = readFileSync(resolve(target, 'packages_desktop.x86_64'), 'utf8').trim().split(/\r?\n/)
    .filter(name => !['calamares', 'cachyos-calamares-staging'].includes(name.trim()));
  put('packages.x86_64', [...new Set([...packages, 'python', 'tk', 'xorg-xwayland', 'pacman-contrib', 'fishbowl-shoal', 'aquarium-shoal',
    'shoal-system', 'shoal-installer', 'shoal-calamares', 'fishnet-shoal', 'fishtank-shoal', 'clamav', 'fileorganizer-shoal', 'deviceinventory-shoal', 'workspacelauncher-shoal'])].join('\n') + '\n');
  // Signed upstream repositories remain required. Only the package made inside this
  // isolated build is unsigned, and it has a dedicated file:// repository.
  let pacman = readFileSync(resolve(target, 'pacman.conf'), 'utf8');
  pacman += '\n[shoal-local]\nSigLevel = PackageOptional DatabaseOptional\nServer = file:///work/build/packages\n';
  put('pacman.conf', pacman);
  for (const path of ['airootfs/etc/systemd/system/multi-user.target.wants/sshd.service', 'airootfs/etc/ssh/sshd_config.d/10-archiso.conf', 'airootfs/etc/polkit-1/rules.d/49-nopasswd_global.rules']) {
    rmSync(resolve(target, path), { force: true });
  }
  put('airootfs/etc/ssh/sshd_config.d/10-shoal.conf', 'PermitRootLogin no\nPasswordAuthentication no\n');
  const livePacmanPath = resolve(target, 'airootfs/etc/pacman.conf');
  let livePacman = readFileSync(livePacmanPath, 'utf8');
  if (!livePacman.includes('SigLevel = Optional TrustAll')) throw new Error('Unrecognized upstream live repository trust declaration');
  livePacman = livePacman.replace(/^SigLevel\s*=\s*Optional TrustAll\s*$/gm, 'SigLevel = Required DatabaseOptional');
  if (/^\s*SigLevel\s*=\s*(?:Optional\b|Never\b|.*\bTrustAll\b)/m.test(livePacman)) throw new Error('Unsafe live repository signature policy');
  put('airootfs/etc/pacman.conf', livePacman);
  put('airootfs/etc/shoal-release', JSON.stringify({ name: 'Shoal OS', ...config, upstreamCommit: lock.upstream.commit }, null, 2) + '\n');
  put('airootfs/etc/motd', 'Shoal OS development live environment — Your games. One current.\nCachyOS/Arch derivative. No qualified hardware or installed-system support yet.\nThis live session has local autologin and passwordless local sudo for recovery.\nSSH is disabled. Do not use this development session for secrets.\n');
  put('airootfs/usr/bin/shoal-welcome', readFileSync(resolve(project, 'desktop/shoal-welcome.py')));
  // Existing upstream welcome/menu routes use this profile-owned helper. Keep
  // those routes on the same reviewed offline Shoal flow instead of reinstalling
  // a moving upstream online package set.
  put('airootfs/usr/local/bin/calamares-online.sh', '#!/usr/bin/env bash\nexec /usr/bin/shoal-installer "$@"\n');
  put('airootfs/usr/share/applications/shoal-welcome.desktop', readFileSync(resolve(project, 'desktop/shoal-welcome.desktop')));
  // Desktop autostart runs once per session and never starts a game or privileged task.
  put('airootfs/etc/xdg/autostart/shoal-welcome.desktop', readFileSync(resolve(project, 'desktop/shoal-welcome.desktop')));
  // User-level entries can override a system-wide autostart. Mask the duplicate
  // upstream welcome in both locations; keep the upstream tool installed.
  const hiddenHello = '[Desktop Entry]\nType=Application\nName=CachyOS Hello\nHidden=true\n';
  put('airootfs/etc/xdg/autostart/cachyos-hello.desktop', hiddenHello);
  put('airootfs/home/liveuser/.config/autostart/cachyos-hello.desktop', hiddenHello);
  profile += '\nfile_permissions["/home/liveuser"]="1000:1000:750"\nfile_permissions["/home/liveuser/.config"]="1000:1000:755"\nfile_permissions["/home/liveuser/.config/autostart"]="1000:1000:755"\nfile_permissions["/home/liveuser/.config/autostart/cachyos-hello.desktop"]="1000:1000:644"\n';
  put('profiledef.sh', profile);
  put('airootfs/usr/share/doc/shoal/PREVIEW.md', readFileSync(resolve(project, 'docs/PREVIEW.md')));
  put('airootfs/etc/edition-tag', 'shoal-desktop-live\n');
  return { target, version: config.version, qualification: config.qualification };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    if (process.argv.length !== 4) throw new Error('Usage: node scripts/stage-preview.mjs UPSTREAM PROJECT/build/NEW-PROFILE');
    console.log(JSON.stringify(stagePreview(process.argv[2], process.argv[3]), null, 2));
  } catch (error) { console.error(error.message); process.exitCode = 1; }
}
