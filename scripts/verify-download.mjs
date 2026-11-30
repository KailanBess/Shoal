import { createReadStream } from 'node:fs';
import { lstat, readFile } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

export async function verifyDownload(directory) {
  const root = resolve(directory);
  const manifest = JSON.parse(await readFile(resolve(root, 'download.json'), 'utf8'));
  if (manifest.schemaVersion !== 1 || !/^shoal-\d{4}\.\d{2}\.\d{2}-x86_64\.iso$/.test(manifest.image ?? '') || !/^[a-f0-9]{64}$/.test(manifest.sha256 ?? '') || !Number.isSafeInteger(manifest.bytes) || manifest.bytes < 1 || !Array.isArray(manifest.parts) || manifest.parts.length < 1 || manifest.parts.length > 99) throw Error('Invalid download manifest');
  const combined = createHash('sha256');
  let total = 0;
  for (let index = 0; index < manifest.parts.length; index++) {
    const part = manifest.parts[index];
    const name = `${manifest.image}.part${String(index + 1).padStart(2, '0')}`;
    if (part.name !== name || !/^[a-f0-9]{64}$/.test(part.sha256 ?? '') || !Number.isSafeInteger(part.bytes) || part.bytes < 1 || part.bytes >= 2 * 1024 ** 3) throw Error('Invalid download part');
    const path = resolve(root, name);
    const stat = await lstat(path);
    if (!stat.isFile() || stat.isSymbolicLink() || stat.size !== part.bytes) throw Error('Wrong-size or linked download part');
    const hash = createHash('sha256');
    let count = 0;
    for await (const chunk of createReadStream(path)) {
      hash.update(chunk);
      combined.update(chunk);
      count += chunk.length;
    }
    if (count !== part.bytes || hash.digest('hex') !== part.sha256) throw Error('Download part checksum mismatch');
    total += count;
  }
  if (total !== manifest.bytes || combined.digest('hex') !== manifest.sha256) throw Error('Reconstructed ISO checksum mismatch');
  return manifest;
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  console.log(JSON.stringify(await verifyDownload(process.argv[2]), null, 2));
}
