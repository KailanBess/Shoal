import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, writeFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, dirname, basename, resolve } from 'node:path';
import { createHash } from 'node:crypto';
import { verifyDownload } from '../scripts/verify-download.mjs';

test('publication verifier checks each part and the reconstructed ISO without trusting manifest paths', async () => {
  const root = await mkdtemp(join(tmpdir(), 'shoal-download-'));
  try {
    const digest = data => createHash('sha256').update(data).digest('hex');
    const image = 'shoal-2026.11.30-x86_64.iso';
    const bytes = [Buffer.from('first'), Buffer.from('second')];
    const manifest = { schemaVersion: 1, image, bytes: 11, sha256: digest(Buffer.concat(bytes)), parts: bytes.map((b, i) => ({ name: `${image}.part0${i + 1}`, bytes: b.length, sha256: digest(b) })) };
    for (let i = 0; i < bytes.length; i++) await writeFile(join(root, manifest.parts[i].name), bytes[i]);
    const save = () => writeFile(join(root, 'download.json'), JSON.stringify(manifest));
    await save();
    assert.equal((await verifyDownload(root)).sha256, manifest.sha256);
    manifest.sha256 = '0'.repeat(64);
    await save();
    await assert.rejects(verifyDownload(root), /Reconstructed/);
    manifest.parts[0].name = '../outside';
    await save();
    await assert.rejects(verifyDownload(root), /Invalid download part/);
  } finally {
    assert.equal(dirname(resolve(root)), resolve(tmpdir()));
    assert.match(basename(root), /^shoal-download-/);
    await rm(root, { recursive: true, force: true });
  }
});
