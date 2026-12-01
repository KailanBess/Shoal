import { readFile, mkdir, writeFile } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { validateReleaseRequest } from './validate-release-request.mjs';
import { verifyDownload } from './verify-download.mjs';
import { verifyPackageAssets, hashFile } from './publication-packages.mjs';
import { join } from 'node:path';
import { verifySystemSources } from './publication-system-sources.mjs';

const request = validateReleaseRequest(JSON.parse(await readFile('config/release-request.json', 'utf8')));
if (!request.enabled) throw Error('No published preview requested');
const manifest = await verifyDownload(process.argv[2]);
const packages = await verifyPackageAssets(process.argv[2], { buildSource: request.buildSource, version: request.tag.slice(1) });
const systemSources = await verifySystemSources(process.argv[2], { buildSource: request.buildSource, buildRun: request.buildRun, sourceRun: request.sourceRun });
const base = `https://github.com/KailanBess/Shoal/releases/download/${request.tag}/`;
const combined = createHash('sha256');
const results = [];
async function publicFetch(url) {
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const response = await fetch(url, {signal: AbortSignal.timeout(300000)});
      if (response.ok || attempt === 2 || ![404, 429, 500, 502, 503, 504].includes(response.status)) return response;
      await response.body?.cancel();
    } catch (error) {
      if (attempt === 2) throw error;
    }
    await new Promise(resolve => setTimeout(resolve, 5000 * (attempt + 1)));
  }
  throw Error('Public download retry exhausted');
}
const publicManifest = await publicFetch(base + 'download.json');
if (!publicManifest.ok || Buffer.compare(Buffer.from(await publicManifest.arrayBuffer()), await readFile(`${process.argv[2]}/download.json`)) !== 0) throw Error('Public download manifest differs');
for (const part of manifest.parts) {
  const response = await publicFetch(base + part.name);
  if (!response.ok || !response.body) throw Error('Public part download failed');
  const hash = createHash('sha256');
  let bytes = 0;
  for await (const chunk of response.body) {
    bytes += chunk.length;
    if (bytes > part.bytes) throw Error('Oversized public download');
    hash.update(chunk);
    combined.update(chunk);
  }
  const digest = hash.digest('hex');
  if (bytes !== part.bytes || digest !== part.sha256) throw Error('Public part hash mismatch');
  results.push({ name: part.name, bytes, sha256: digest });
}
if (combined.digest('hex') !== manifest.sha256) throw Error('Public reconstructed image hash differs');
const assetResults = [];
for (const name of [...packages.files, ...systemSources.files]) {
  const localPath = join(process.argv[2], name);
  const expected = packages.manifest.packages.find(item => item.file === name) ?? systemSources.manifest.assets.find(item => item.name === name);
  const bytesExpected = expected?.bytes ?? (await readFile(localPath)).length;
  const hashExpected = expected?.sha256 ?? await hashFile(localPath);
  const response = await publicFetch(base + encodeURIComponent(name));
  if (!response.ok || !response.body) throw Error('Public package asset download failed');
  const hash = createHash('sha256');
  let bytes = 0;
  for await (const chunk of response.body) {
    bytes += chunk.length;
    if (bytes > bytesExpected) throw Error('Oversized public package asset');
    hash.update(chunk);
  }
  const sha256 = hash.digest('hex');
  if (bytes !== bytesExpected || sha256 !== hashExpected) throw Error('Public package asset hash mismatch');
  assetResults.push({ name, bytes, sha256 });
}
await mkdir('reports/publication', { recursive: true });
await writeFile('reports/publication/public-download.json', JSON.stringify({ verification: 'passed', tag: request.tag, imageSha256: manifest.sha256, parts: results, packageSource: packages.manifest.sourceCommit, packages: assetResults.filter(item => packages.files.includes(item.name)), sourceRun: request.sourceRun, systemSources: assetResults.filter(item => systemSources.files.includes(item.name)), completeCorrespondingSourceAudit: systemSources.manifest.completeCorrespondingSourceAudit }, null, 2) + '\n');
console.log('All public ISO parts, reconstructed image, native packages and retained system-source assets verified without authentication.');
