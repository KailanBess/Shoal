import { createReadStream, constants } from 'node:fs';
import { lstat, readFile, copyFile } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { resolve, join } from 'node:path';
import { pathToFileURL } from 'node:url';

export const PACKAGE_NAMES = Object.freeze([
  'aquarium-shoal', 'aquarium-utilities-runtime-shoal', 'deviceinventory-shoal',
  'fileorganizer-shoal', 'fishbowl-shoal', 'fishnet-shoal', 'fishtank-shoal',
  'shoal-calamares', 'shoal-installer', 'shoal-system', 'workspacelauncher-shoal'
]);
const METADATA = ['PACKAGES.json', 'PACKAGE-SHA256SUMS', 'FISHBOWL-OVERLAY.json'];

async function regular(path, maximum) {
  const stat = await lstat(path);
  if (!stat.isFile() || stat.isSymbolicLink() || stat.size < 1 || stat.size > maximum) throw Error('Unsafe or oversized package asset');
  return stat;
}

export async function hashFile(path) {
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(path)) hash.update(chunk);
  return hash.digest('hex');
}

export async function verifyPackageAssets(directory, { buildSource, version } = {}) {
  const root = resolve(directory);
  for (const name of METADATA) await regular(join(root, name), 128 * 1024);
  const manifest = JSON.parse(await readFile(join(root, 'PACKAGES.json'), 'utf8'));
  if (manifest.schemaVersion !== 1 || manifest.sourceRepository !== 'https://github.com/KailanBess/Shoal' ||
      !/^[a-f0-9]{40}$/.test(manifest.sourceCommit ?? '') || !/^\d+\.\d+\.\d+-preview\.\d+$/.test(manifest.version ?? '') ||
      (buildSource !== undefined && manifest.sourceCommit !== buildSource) || (version !== undefined && manifest.version !== version) ||
      manifest.customRepository !== 'not-configured-no-update-channel-claim' || !Array.isArray(manifest.packages) || manifest.packages.length !== PACKAGE_NAMES.length)
    throw Error('Package manifest does not identify the exact complete build');
  const names = new Set();
  let total = 0;
  for (const item of manifest.packages) {
    if (!PACKAGE_NAMES.includes(item.name) || names.has(item.name) || !/^[A-Za-z0-9][A-Za-z0-9_.:+~-]{0,127}$/.test(item.version ?? '') ||
        !['any', 'x86_64'].includes(item.architecture) || item.file !== `${item.name}-${item.version}-${item.architecture}.pkg.tar.zst` ||
        item.signature !== 'not-provided-development-package' || !/^[a-f0-9]{64}$/.test(item.sha256 ?? '') ||
        !Number.isSafeInteger(item.bytes) || item.bytes < 1 || item.bytes > 512 * 1024 ** 2)
      throw Error('Invalid or duplicate package identity');
    names.add(item.name);
    total += item.bytes;
    if (total > 2 * 1024 ** 3) throw Error('Package assets exceed total bound');
    const path = join(root, item.file);
    if ((await regular(path, 512 * 1024 ** 2)).size !== item.bytes || await hashFile(path) !== item.sha256) throw Error('Package asset checksum mismatch');
  }
  const sums = manifest.packages.map(item => `${item.sha256}  ${item.file}\n`).join('');
  if (await readFile(join(root, 'PACKAGE-SHA256SUMS'), 'utf8') !== sums) throw Error('Package checksum list differs from manifest');
  const overlay = JSON.parse(await readFile(join(root, 'FISHBOWL-OVERLAY.json'), 'utf8'));
  const overlayFiles = ['FishBowl.Avalonia/MainWindow.cs', 'FishBowl.Avalonia/FishBowl.Avalonia.csproj', 'FishBowl.Avalonia/MainWindow.Corner.cs'];
  if (!/^[a-f0-9]{40}$/.test(overlay.baseCommit ?? '') || overlay.overlay !== 'Shoal native corner adapter' ||
      !overlay.files || Object.keys(overlay.files).length !== overlayFiles.length || overlayFiles.some(name => !/^[a-f0-9]{64}$/.test(overlay.files[name] ?? '')))
    throw Error('Missing exact FishBowl overlay record');
  return { manifest, files: [...METADATA, ...manifest.packages.map(item => item.file)] };
}

export async function stagePackageAssets(source, destination, expected) {
  if (!/^[a-f0-9]{40}$/.test(expected?.buildSource ?? '') || !/^\d+\.\d+\.\d+-preview\.\d+$/.test(expected?.version ?? '')) throw Error('Exact package build source and version are required');
  const verified = await verifyPackageAssets(source, expected);
  for (const name of verified.files) await copyFile(join(source, name), join(destination, name), constants.COPYFILE_EXCL);
  return verifyPackageAssets(destination, expected);
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  const result = await stagePackageAssets(process.argv[2], process.argv[3], { buildSource: process.argv[4], version: process.argv[5] });
  console.log(`Prepared ${result.manifest.packages.length} exact development packages; no repository or signature-policy changes.`);
}
