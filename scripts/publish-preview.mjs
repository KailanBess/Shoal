import { readFile, readdir, lstat } from 'node:fs/promises';
import { createReadStream } from 'node:fs';
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { resolve, join } from 'node:path';
import { validateReleaseRequest } from './validate-release-request.mjs';
import { verifyDownload } from './verify-download.mjs';

if (process.env.GITHUB_ACTIONS !== 'true' || process.env.GITHUB_REPOSITORY !== 'KailanBess/Shoal' || process.env.GITHUB_REF !== 'refs/heads/main') throw Error('Publication requires the repository main workflow');
const request = validateReleaseRequest(JSON.parse(await readFile('config/release-request.json', 'utf8')));
if (!request.enabled) throw Error('Publication disabled');
const root = resolve(process.argv[2]);
const manifest = await verifyDownload(root);
const gh = args => execFileSync('gh', args, { encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 });
const api = endpoint => JSON.parse(gh(['api', endpoint]));
const repository = 'KailanBess/Shoal';
const endpoint = `repos/${repository}/releases/tags/${request.tag}`;
const fixed = ['download.json', 'SHA256SUMS', 'ISO-SHA256SUMS', 'Join-ShoalIso.ps1', 'DOWNLOAD.md', 'THIRD-PARTY.md', 'BUILD-EVIDENCE.md', 'inventory.json', 'iso-notices.tar.gz', 'release-request.json', 'SOURCE-NOTICE-SHA256SUMS', 'source-Shoal.tar.gz', 'source-CachyOS-Live-ISO.tar.gz', 'source-FishBowl.tar.gz'];
const expected = new Set([...fixed, ...manifest.parts.map(part => part.name)]);
const files = await readdir(root);
if (files.length !== expected.size || files.some(name => !expected.has(name))) throw Error('Unexpected or missing publication asset');
const local = new Map();
for (const name of files) {
  const path = join(root, name);
  const stat = await lstat(path);
  if (!stat.isFile() || stat.isSymbolicLink() || stat.size >= 2 * 1024 ** 3) throw Error('Unsafe or oversized release asset');
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(path)) hash.update(chunk);
  local.set(name, { size: stat.size, digest: 'sha256:' + hash.digest('hex') });
}
const inventory = JSON.parse(await readFile(join(root, 'inventory.json'), 'utf8'));
if (!Array.isArray(inventory.packages) || inventory.packages.length < 1 || !Array.isArray(inventory.notices)) throw Error('Missing actual-image notice inventory');
let release;
try { release = api(endpoint); } catch (error) {
  if (!String(error.stderr ?? '').includes('404')) throw error;
  const notes = `Development live preview of Shoal OS for disposable UEFI virtual machines. Includes FishBowl, Shoal Welcome and the initial native Aquarium Linux subset. Five other Linux suite apps and full Aquarium parity remain open.\n\nBuild source: ${request.buildSource}\nBuild: https://github.com/${repository}/actions/runs/${request.buildRun}\nReviewed desktop/app observation: https://github.com/${repository}/actions/runs/${request.observationRun}\nPrepared exact assets/notices: https://github.com/${repository}/actions/runs/${request.preparedRun}\n\nDownload every numbered part and follow DOWNLOAD.md. Parts are not independently bootable. The Windows helper verifies each part and the joined ISO. No USB writing or installation is performed by these helpers.\n\nUnsigned development image; installed-system persistence, physical hardware/controllers, Secure Boot, update/recovery and frozen package reproducibility remain unqualified. The live session uses local autologin and rescue sudo. No games, console firmware or keys are included by Shoal integration. Components retain their individual licenses; package notices, exact integration source archives and source-index documentation are attached.\n\nSee BUILD-EVIDENCE.md for measured results, limitations and prior failed/canceled diagnostic runs.`;
  gh(['release', 'create', request.tag, '--repo', repository, '--target', request.buildSource, '--title', `Shoal OS ${request.tag.slice(1)} — development live preview`, '--notes', notes, '--draft', '--prerelease']);
  release = api(endpoint);
}
let tagObject = api(`repos/${repository}/git/ref/tags/${request.tag}`).object;
for (let count = 0; tagObject.type === 'tag' && count < 4; count++) tagObject = api(`repos/${repository}/git/tags/${tagObject.sha}`).object;
if (tagObject.type !== 'commit' || tagObject.sha !== request.buildSource || !release.prerelease) throw Error('Existing release/tag differs from this exact development build');
const missing = [];
for (const name of files) {
  const asset = release.assets.find(asset => asset.name === name);
  if (asset) {
    if (asset.size !== local.get(name).size || asset.digest !== local.get(name).digest) throw Error('Existing asset checksum mismatch; refusing overwrite');
  } else missing.push(join(root, name));
}
if (!release.draft && missing.length) throw Error('Published release is incomplete; refusing mutation');
if (release.assets.some(asset => !expected.has(asset.name))) throw Error('Existing release has unexpected assets');
if (missing.length) gh(['release', 'upload', request.tag, '--repo', repository, ...missing]);
release = api(endpoint);
if (release.assets.length !== files.length || files.some(name => {
  const asset = release.assets.find(asset => asset.name === name);
  return !asset || asset.state !== 'uploaded' || asset.size !== local.get(name).size || asset.digest !== local.get(name).digest;
})) throw Error('Remote asset verification failed; preserving draft');
if (release.draft) gh(['release', 'edit', request.tag, '--repo', repository, '--draft=false', '--prerelease', '--latest=false']);
console.log(`Published verified development prerelease: https://github.com/${repository}/releases/tag/${request.tag}`);
