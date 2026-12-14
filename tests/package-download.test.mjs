import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, mkdir, writeFile, readFile, readdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, dirname, basename, resolve } from 'node:path';
import { createHash } from 'node:crypto';
import { PACKAGE_NAMES, verifyPackageAssets, stagePackageAssets } from '../scripts/publication-packages.mjs';

const expected = { buildSource: 'a'.repeat(40), version: '0.1.0-preview.3' };
const hash = bytes => createHash('sha256').update(bytes).digest('hex');
async function fixture(root) {
  const source = join(root, 'packages');
  await mkdir(source);
  const packages = [];
  for (const name of PACKAGE_NAMES) {
    const bytes = Buffer.from(`generated lawful fixture: ${name}\n`);
    const file = `${name}-1.0-1-x86_64.pkg.tar.zst`;
    await writeFile(join(source, file), bytes);
    packages.push({ name, version: '1.0-1', architecture: 'x86_64', file, bytes: bytes.length, sha256: hash(bytes), signature: 'not-provided-development-package' });
  }
  const manifest = { schemaVersion: 1, version: expected.version, sourceRepository: 'https://github.com/KailanBess/Shoal', sourceCommit: expected.buildSource, packages, customRepository: 'not-configured-no-update-channel-claim' };
  const save = () => writeFile(join(source, 'PACKAGES.json'), JSON.stringify(manifest));
  await save();
  await writeFile(join(source, 'PACKAGE-SHA256SUMS'), packages.map(item => `${item.sha256}  ${item.file}\n`).join(''));
  await writeFile(join(source, 'FISHBOWL-OVERLAY.json'), JSON.stringify({ baseCommit: 'b'.repeat(40), overlay: 'Shoal native corner adapter', files: Object.fromEntries(['FishBowl.Avalonia/MainWindow.cs', 'FishBowl.Avalonia/FishBowl.Avalonia.csproj', 'FishBowl.Avalonia/MainWindow.Corner.cs'].map(name => [name, 'c'.repeat(64)])) }));
  return { source, manifest, save };
}
async function temporary(callback) {
  const root = await mkdtemp(join(tmpdir(), 'shoal-package-download-'));
  try { await callback(root); }
  finally {
    assert.equal(dirname(resolve(root)), resolve(tmpdir()));
    assert.match(basename(root), /^shoal-package-download-/);
    await rm(root, { recursive: true, force: true });
  }
}

test('retained eleven-package build stages exact files and refuses to overwrite', () => temporary(async root => {
  const { source, manifest } = await fixture(root);
  const destination = join(root, 'download');
  await mkdir(destination);
  const result = await stagePackageAssets(source, destination, expected);
  assert.equal(result.manifest.packages.length, 11);
  assert.equal((await readdir(destination)).length, 14);
  assert.equal(await readFile(join(source, 'PACKAGES.json'), 'utf8'), await readFile(join(destination, 'PACKAGES.json'), 'utf8'));
  assert.equal((await verifyPackageAssets(destination, expected)).manifest.sourceCommit, expected.buildSource);
  await assert.rejects(stagePackageAssets(source, destination, expected), /EEXIST/);
  assert.equal(hash(await readFile(join(destination, manifest.packages[0].file))), manifest.packages[0].sha256);
}));

test('wrong build is rejected before any package is copied', () => temporary(async root => {
  const { source } = await fixture(root);
  const destination = join(root, 'download');
  await mkdir(destination);
  await assert.rejects(stagePackageAssets(source, destination, { ...expected, buildSource: 'd'.repeat(40) }), /exact complete build/);
  await assert.rejects(stagePackageAssets(source, destination, {}), /required/);
  assert.deepEqual(await readdir(destination), []);
}));

test('altered package bytes fail integrity review', () => temporary(async root => {
  const { source, manifest } = await fixture(root);
  await writeFile(join(source, manifest.packages[0].file), Buffer.alloc(manifest.packages[0].bytes, 0));
  await assert.rejects(verifyPackageAssets(source, expected), /checksum mismatch/);
}));

test('duplicate and escaped package identities are refused', () => temporary(async root => {
  const { source, manifest, save } = await fixture(root);
  const first = manifest.packages[0];
  const second = manifest.packages[1];
  manifest.packages[1] = first;
  await save();
  await assert.rejects(verifyPackageAssets(source, expected), /duplicate/);
  manifest.packages[1] = second;
  first.file = '../outside.pkg.tar.zst';
  await save();
  await assert.rejects(verifyPackageAssets(source, expected), /identity/);
}));

test('mismatched checksum text and missing suite member cannot be published', () => temporary(async root => {
  const { source, manifest, save } = await fixture(root);
  await writeFile(join(source, 'PACKAGE-SHA256SUMS'), 'changed\n');
  await assert.rejects(verifyPackageAssets(source, expected), /checksum list/);
  manifest.packages.pop();
  await save();
  await assert.rejects(verifyPackageAssets(source, expected), /exact complete build/);
}));
