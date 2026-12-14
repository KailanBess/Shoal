import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, writeFileSync, mkdirSync, mkdtempSync, rmSync, existsSync, cpSync, symlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { resolve, join, dirname } from 'node:path';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { validatePreview, stagePreview } from '../scripts/stage-preview.mjs';

const project = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const config = JSON.parse(readFileSync(resolve(project, 'config/preview.json'), 'utf8'));

test('preview refuses moving inputs and unsupported readiness claims', () => {
  validatePreview(config);
  for (const change of [c => c.builderImage = 'archlinux:latest', c => c.fishbowl.commit = 'main', c => c.qualification.vmBooted = true, c => c.architecture = 'aarch64', c => c.version = '$(touch /tmp/bad)', c => c.cachyosSigningFingerprint = 'F3B607488DB35A47']) {
    const copy = structuredClone(config); change(copy);
    assert.throws(() => validatePreview(copy));
  }
});

function fixture() {
  const root = mkdtempSync(join(tmpdir(), 'shoal-preview-'));
  const app = join(root, 'project'), upstream = join(root, 'upstream');
  mkdirSync(app); mkdirSync(upstream);
  for (const folder of ['config', 'desktop', 'docs']) cpSync(join(project, folder), join(app, folder), { recursive: true });
  const lock = JSON.parse(readFileSync(join(app, 'config/source-lock.json'), 'utf8'));
  for (const path of Object.keys(lock.reviewedFiles)) {
    const file = join(upstream, path); mkdirSync(dirname(file), { recursive: true });
    let data = `fixture ${path}\n`;
    if (path === 'archiso/profiledef.sh') data = 'iso_name="cachyos"\niso_label="COS_test"\niso_publisher="CachyOS <https://cachyos.org>"\niso_application="CachyOS Live/Rescue DVD"\nairootfs_image_tool_options=(\'-comp\' \'xz\' \'-Xbcj\' \'x86\' \'-b\' \'1M\' \'-Xdict-size\' \'1M\')\n';
    if (path === 'archiso/packages_desktop.x86_64') data = 'base\npython\ncachyos-calamares-staging\n';
    if (path === 'archiso/pacman.conf') data = '[options]\nSigLevel = Required DatabaseOptional\n';
    writeFileSync(file, data); lock.reviewedFiles[path] = createHash('sha256').update(data).digest('hex');
  }
  writeFileSync(join(app, 'config/source-lock.json'), JSON.stringify(lock));
  mkdirSync(join(upstream, 'archiso/airootfs/etc'), { recursive: true });
  writeFileSync(join(upstream, 'archiso/airootfs/etc/pacman.conf'), '[options]\nSigLevel = Required DatabaseOptional\n[cachyos]\nSigLevel = Optional TrustAll\n');
  for (const path of ['etc/systemd/system/multi-user.target.wants/sshd.service', 'etc/polkit-1/rules.d/49-nopasswd_global.rules', 'etc/ssh/sshd_config.d/10-archiso.conf']) {
    const file = join(upstream, 'archiso/airootfs', path); mkdirSync(dirname(file), { recursive: true }); writeFileSync(file, 'upstream fixture');
  }
  return { root, app, upstream, target: join(app, 'build/profile') };
}

test('stages a package-owned FishBowl preview, removes SSH and blanket polkit, retains signed repositories', () => {
  const f = fixture();
  try {
    const result = stagePreview(f.upstream, f.target, f.app);
    assert.equal(result.qualification.vmBooted, false);
    assert.match(readFileSync(join(f.target, 'profiledef.sh'), 'utf8'), /iso_name="shoal"/);
    assert.match(readFileSync(join(f.target, 'profiledef.sh'), 'utf8'), /'-comp' 'zstd' '-Xcompression-level' '6'/);
    const packages = readFileSync(join(f.target, 'packages.x86_64'), 'utf8').trim().split('\n');
    assert.ok(packages.includes('fishbowl-shoal'));
    assert.ok(packages.includes('aquarium-shoal'));
    assert.ok(packages.includes('shoal-calamares'));
    assert.ok(!packages.includes('cachyos-calamares-staging'));
    for (const name of ['shoal-system', 'shoal-installer', 'fishnet-shoal', 'fishtank-shoal', 'fileorganizer-shoal', 'deviceinventory-shoal', 'workspacelauncher-shoal']) assert.ok(packages.includes(name));
    assert.ok(packages.includes('xorg-xwayland'));
    assert.equal(packages.filter(p => p === 'python').length, 1);
    const pacman = readFileSync(join(f.target, 'pacman.conf'), 'utf8');
    assert.match(pacman, /SigLevel = Required DatabaseOptional/);
    assert.match(pacman, /\[shoal-local\]\nSigLevel = PackageOptional DatabaseOptional\nServer = file:\/\/\/work\/build\/packages/);
    assert.equal(existsSync(join(f.target, 'airootfs/etc/systemd/system/multi-user.target.wants/sshd.service')), false);
    assert.equal(existsSync(join(f.target, 'airootfs/etc/polkit-1/rules.d/49-nopasswd_global.rules')), false);
    assert.match(readFileSync(join(f.target, 'airootfs/etc/ssh/sshd_config.d/10-shoal.conf'), 'utf8'), /PasswordAuthentication no/);
    assert.doesNotMatch(readFileSync(join(f.target, 'airootfs/etc/pacman.conf'), 'utf8'), /^SigLevel = Optional TrustAll/m);
    assert.match(readFileSync(join(f.target, 'airootfs/etc/pacman.conf'), 'utf8'), /\[cachyos\]\nSigLevel = Required DatabaseOptional/);
    assert.match(readFileSync(join(f.target, 'airootfs/home/liveuser/.config/autostart/cachyos-hello.desktop'), 'utf8'), /Hidden=true/);
    assert.equal(existsSync(join(f.target, 'airootfs/etc/skel/.config/autostart/cachyos-hello.desktop')), false, 'avoid colliding with the upstream package-owned skeleton file');
    assert.ok(existsSync(join(f.target, 'airootfs/usr/bin/shoal-welcome')));
    assert.match(readFileSync(join(f.target, 'airootfs/usr/local/bin/calamares-online.sh'), 'utf8'), /exec \/usr\/bin\/shoal-installer/);
    assert.throws(() => stagePreview(f.upstream, f.target, f.app), /new directory/);
    assert.equal(readFileSync(join(f.upstream, 'archiso/profiledef.sh'), 'utf8').includes('iso_name="cachyos"'), true);
  } finally { rmSync(f.root, { recursive: true, force: true }); }
});

test('retains the exact referenced Aquarium icon bytes', () => {
  const icon = readFileSync(resolve(project, 'src/Aquarium.Linux/Assets/Aquarium.ico'));
  assert.equal(createHash('sha256').update(icon).digest('hex'), config.aquariumReference.iconSha256);
});

test('refuses outside/existing/linked destination trees and altered reviewed inputs', () => {
  const f = fixture();
  try {
    assert.throws(() => stagePreview(f.upstream, join(f.root, 'outside'), f.app), /new directory/);
    mkdirSync(join(f.app, 'build'));
    assert.throws(() => stagePreview(f.upstream, join(f.app, 'build'), f.app), /new directory/);
    if (process.platform !== 'win32') {
      symlinkSync(f.upstream, join(f.app, 'build/linked'));
      assert.throws(() => stagePreview(f.upstream, join(f.app, 'build/linked/profile'), f.app), /Linked/);
    }
    writeFileSync(join(f.upstream, 'buildiso.sh'), 'modified');
    assert.throws(() => stagePreview(f.upstream, f.target, f.app), /changed/);
    assert.equal(existsSync(f.target), false);
  } finally { rmSync(f.root, { recursive: true, force: true }); }
});
