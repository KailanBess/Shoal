import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, mkdir, writeFile, readFile, readdir, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, dirname, basename, resolve } from 'node:path';
import { createHash } from 'node:crypto';
import { verifySystemSources, stageSystemSources } from '../scripts/publication-system-sources.mjs';

const expected = { buildSource: 'a'.repeat(40), buildRun: 33, sourceRun: 44 };
async function fixture(callback) {
  const root = await mkdtemp(join(tmpdir(), 'shoal-system-sources-'));
  try {
    const source = join(root, 'source');
    const destination = join(root, 'download');
    await mkdir(source); await mkdir(destination);
    const bytes = Buffer.from('generated source fixture');
    const name = 'source-system-kernel.tar.gz';
    await writeFile(join(source, name), bytes);
    const manifest = { schemaVersion: 1, buildSource: expected.buildSource, buildRun: expected.buildRun, collectionRun: expected.sourceRun,
      inventorySha256: 'b'.repeat(64), completeCorrespondingSourceAudit: false, unresolved: [{ package: 'example', reason: 'Not reviewed' }],
      assets: [{ name, bytes: bytes.length, sha256: createHash('sha256').update(bytes).digest('hex') }] };
    const save = () => writeFile(join(source, 'SYSTEM-SOURCES.json'), JSON.stringify(manifest));
    await save();
    await callback({ source, destination, manifest, save });
  } finally {
    assert.equal(dirname(resolve(root)), resolve(tmpdir()));
    assert.match(basename(root), /^shoal-system-sources-/);
    await rm(root, { recursive: true, force: true });
  }
}

test('exact retained sources preserve measured partial coverage and refuse overwrite', () => fixture(async ({ source, destination, manifest }) => {
  const result = await stageSystemSources(source, destination, expected);
  assert.equal(result.manifest.completeCorrespondingSourceAudit, false);
  assert.deepEqual(result.manifest.unresolved, manifest.unresolved);
  assert.equal(await readFile(join(source, 'SYSTEM-SOURCES.json'), 'utf8'), await readFile(join(destination, 'SYSTEM-SOURCES.json'), 'utf8'));
  await assert.rejects(stageSystemSources(source, destination, expected), /EEXIST/);
}));

test('wrong source collection and altered bytes cannot be staged as current evidence', () => fixture(async ({ source, destination, manifest }) => {
  await assert.rejects(stageSystemSources(source, destination, { ...expected, sourceRun: 45 }), /selected image/);
  assert.deepEqual(await readdir(destination), []);
  await writeFile(join(source, manifest.assets[0].name), Buffer.alloc(manifest.assets[0].bytes));
  await assert.rejects(verifySystemSources(source, expected), /checksum mismatch/);
}));

test('escaped and duplicate source names are refused', () => fixture(async ({ source, manifest, save }) => {
  manifest.assets.push({ ...manifest.assets[0] });
  await save();
  await assert.rejects(verifySystemSources(source, expected), /duplicate/);
  manifest.assets.pop(); manifest.assets[0].name = '../outside.tar.gz';
  await save();
  await assert.rejects(verifySystemSources(source, expected), /Unsafe/);
}));
