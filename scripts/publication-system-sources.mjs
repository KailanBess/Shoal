import { constants } from 'node:fs';
import { lstat, readFile, copyFile } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { hashFile } from './publication-packages.mjs';

export async function verifySystemSources(directory, { buildSource, buildRun, sourceRun } = {}) {
  const root = resolve(directory);
  const metadata = join(root, 'SYSTEM-SOURCES.json');
  const stat = await lstat(metadata);
  if (!stat.isFile() || stat.isSymbolicLink() || stat.size < 1 || stat.size > 16 * 1024 ** 2) throw Error('Invalid system-source manifest');
  const manifest = JSON.parse(await readFile(metadata, 'utf8'));
  if (manifest.schemaVersion !== 1 || !/^[a-f0-9]{40}$/.test(manifest.buildSource ?? '') ||
      !Number.isSafeInteger(manifest.buildRun) || manifest.buildRun <= 0 || !/^[a-f0-9]{64}$/.test(manifest.inventorySha256 ?? '') ||
      !Number.isSafeInteger(manifest.collectionRun) || manifest.collectionRun <= 0 || manifest.collectionRun !== sourceRun ||
      manifest.buildSource !== buildSource || manifest.buildRun !== buildRun || typeof manifest.completeCorrespondingSourceAudit !== 'boolean' ||
      !Array.isArray(manifest.unresolved) || !Array.isArray(manifest.assets) || manifest.assets.length < 1 || manifest.assets.length > 2000)
    throw Error('System sources do not identify the selected image and measured coverage');
  const names = new Set();
  let total = 0;
  for (const asset of manifest.assets) {
    if (!/^source-system-[a-z0-9][a-z0-9._-]{0,150}\.(?:tar\.(?:gz|xz|zst)|json|txt|asc)$/.test(asset.name ?? '') || names.has(asset.name) ||
        !Number.isSafeInteger(asset.bytes) || asset.bytes < 1 || asset.bytes >= 2 * 1024 ** 3 || !/^[a-f0-9]{64}$/.test(asset.sha256 ?? ''))
      throw Error('Unsafe or duplicate system-source asset');
    names.add(asset.name);
    total += asset.bytes;
    if (total > 32 * 1024 ** 3) throw Error('System-source assets exceed supported preparation bound');
    const path = join(root, asset.name);
    const entry = await lstat(path);
    if (!entry.isFile() || entry.isSymbolicLink() || entry.size !== asset.bytes || await hashFile(path) !== asset.sha256)
      throw Error('System-source asset checksum mismatch');
  }
  return { manifest, files: ['SYSTEM-SOURCES.json', ...manifest.assets.map(asset => asset.name)] };
}

export async function stageSystemSources(source, destination, expected) {
  const result = await verifySystemSources(source, expected);
  for (const name of result.files) await copyFile(join(source, name), join(destination, name), constants.COPYFILE_EXCL);
  return verifySystemSources(destination, expected);
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  const result = await stageSystemSources(process.argv[2], process.argv[3], { buildSource: process.argv[4], buildRun: Number(process.argv[5]), sourceRun: Number(process.argv[6]) });
  console.log(JSON.stringify({ verification: 'passed', buildSource: result.manifest.buildSource,
    buildRun: result.manifest.buildRun, sourceRun: result.manifest.collectionRun,
    inventorySha256: result.manifest.inventorySha256, verifiedAssets: result.manifest.assets.length,
    verifiedBytes: result.manifest.assets.reduce((sum, asset) => sum + asset.bytes, 0),
    completeCorrespondingSourceAudit: result.manifest.completeCorrespondingSourceAudit,
    unresolvedEntries: result.manifest.unresolved.length }, null, 2));
}
