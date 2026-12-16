import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export function validateNativeInventoryRequest(value) {
  if (!value || Array.isArray(value) || typeof value !== 'object' ||
      Object.keys(value).sort().join(',') !== 'inventorySha256,kind,runId,schemaVersion' ||
      value.schemaVersion !== 1 || value.kind !== 'retained-image-advisory-inventory-only' ||
      !Number.isSafeInteger(value.runId) || value.runId <= 0 ||
      typeof value.inventorySha256 !== 'string' || !/^[a-f0-9]{64}$/.test(value.inventorySha256)) {
    throw Error('Select one retained build and its exact lowercase SHA-256 package inventory');
  }
  return { runId: value.runId, inventorySha256: value.inventorySha256 };
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const request = validateNativeInventoryRequest(JSON.parse(fs.readFileSync('config/native-inventory-request.json', 'utf8')));
  if (process.env.GITHUB_OUTPUT) fs.appendFileSync(process.env.GITHUB_OUTPUT,
    `run=${request.runId}\nsha256=${request.inventorySha256}\n`);
  console.log(JSON.stringify(request));
}
