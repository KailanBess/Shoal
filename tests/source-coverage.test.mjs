import {test} from 'node:test';
import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {auditSourceCoverage} from '../scripts/audit-source-coverage.mjs';

function fixture() {
  const binding = {buildSource: 'a'.repeat(40), buildRun: 1, inventorySha256: 'b'.repeat(64)};
  const group = {base: 'focused', version: '1-1', packages: ['focused'],
    recipeCommit: 'c'.repeat(40), recipeRepository: 'https://github.com/CachyOS/fixture',
    sources: [{source: 'https://example.invalid/source.tar.gz', checksums: {sha256sums: 'd'.repeat(64)}}]};
  const records = [{...group, sources: [{declaration: group.sources[0].source, status: 'retained'}]}];
  const mapping = {inventory: {...binding, packages: [
    {name: 'focused', version: '1-1', base: 'focused', repository: 'core', licenses: ['GPL-2.0-only']},
    {name: 'outside', version: '2-1', base: 'outside', repository: 'extra', licenses: ['BSD-3-Clause OR LGPL-2.1-only']},
    {name: 'custom', version: '1-1', status: 'custom-or-unmatched-actual-repository-record'}]},
    plan: {schemaVersion: 1, ...binding, completeCorrespondingSourceAudit: false, packages: [group]}, records};
  const manifest = {schemaVersion: 1, ...binding, collectionRun: 2, completeCorrespondingSourceAudit: false,
    records: structuredClone(records), unresolved: [], assets: []};
  return {mapping, manifest};
}
function encode({mapping, manifest}, bind = true) {
  const bytes = Buffer.from(JSON.stringify(mapping));
  if (bind) manifest.assets = [{name: 'source-system-package-mapping.json', bytes: bytes.length,
    sha256: createHash('sha256').update(bytes).digest('hex')}];
  return [Buffer.from(JSON.stringify(manifest)), bytes];
}

test('whole inventory reports unplanned and custom packages without selecting OR licenses', () => {
  const value = auditSourceCoverage(...encode(fixture()));
  assert.equal(value.completeCorrespondingSourceAudit, false);
  assert.deepEqual(value.summary, {inventoryPackages: 3, focusedRecipeGroups: 1, focusedPackages: 1,
    focusedInputs: 1, retainedFocusedInputs: 1, unresolvedFocusedReviewItems: 0, outsideFocusedPackages: 1,
    outsideFocusedPackagesWithReciprocalLicenseMarker: 1, customOrUnmatchedPackages: 1});
  assert.deepEqual(value.packages.find(item => item.name === 'outside').licenses, ['BSD-3-Clause OR LGPL-2.1-only']);
  assert.equal(value.outsideFocusedLicenseExpressions['BSD-3-Clause OR LGPL-2.1-only'], 1);
});

test('mapping must match retained manifest bytes and image provenance', () => {
  const data = fixture(); encode(data); data.mapping.inventory.packages[0].version = '9-1';
  assert.throws(() => auditSourceCoverage(...encode(data, false)), /size\/hash/);
  data.mapping.inventory.buildRun = 5;
  assert.throws(() => auditSourceCoverage(...encode(data)), /provenance/);
});

test('retained record drift, duplicate identities and source declaration drift are refused', () => {
  let data = fixture(); data.mapping.records[0].sources[0].status = 'unresolved';
  assert.throws(() => auditSourceCoverage(...encode(data)), /records differ/);
  data = fixture(); data.mapping.inventory.packages.push({...data.mapping.inventory.packages[0]});
  assert.throws(() => auditSourceCoverage(...encode(data)), /duplicate/);
  data = fixture(); data.mapping.records[0].sources[0].declaration = 'https://example.invalid/other';
  data.manifest.records = structuredClone(data.mapping.records);
  assert.throws(() => auditSourceCoverage(...encode(data)), /group differs/);
});

test('missing groups and orphan unresolved reviews cannot lower measured pending work', () => {
  let data = fixture(); data.mapping.records = []; data.manifest.records = [];
  assert.throws(() => auditSourceCoverage(...encode(data)), /group count/);
  data = fixture(); data.manifest.unresolved.push({base: 'absent', version: '1-1', reason: 'missing input'});
  assert.throws(() => auditSourceCoverage(...encode(data)), /no retained group/);
});

test('an entirely retained collection still cannot claim completed corresponding-source audit', () => {
  const data = fixture(); data.manifest.completeCorrespondingSourceAudit = true;
  assert.throws(() => auditSourceCoverage(...encode(data)), /audit manifest/);
});
