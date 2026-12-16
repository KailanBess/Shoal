import assert from 'node:assert/strict';
import test from 'node:test';
import { validateNativeInventoryRequest } from '../scripts/validate-native-inventory-request.mjs';

test('retained native inventory binds its build and exact input hash', () => {
  const valid = { schemaVersion: 1, runId: 49340509797, kind: 'retained-image-advisory-inventory-only', inventorySha256: 'a'.repeat(64) };
  assert.deepEqual(validateNativeInventoryRequest(valid), { runId: valid.runId, inventorySha256: valid.inventorySha256 });
  for (const change of [{ runId: 0 }, { runId: -1 }, { runId: '49340509797' }, { runId: 1.5 }, { runId: Number.MAX_SAFE_INTEGER + 1 },
    { inventorySha256: null }, { inventorySha256: 'A'.repeat(64) }, { inventorySha256: 'a'.repeat(63) },
    { inventorySha256: 'a'.repeat(64) + '\nrun=another' }, { schemaVersion: 2 }, { kind: 'release-approved' }, { extra: 'ignored' }]) {
    assert.throws(() => validateNativeInventoryRequest({ ...valid, ...change }));
  }
  for (const invalid of [null, [], {}, { ...valid, inventorySha256: undefined }]) assert.throws(() => validateNativeInventoryRequest(invalid));
});
