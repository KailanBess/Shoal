import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {validateGitlinkSupplement} from '../scripts/retain-source-gitlinks.mjs';

const config = JSON.parse(await readFile(new URL('../config/source-gitlink-supplement.json', import.meta.url)));
function fixture() {
  const plan = structuredClone(config);
  const records = plan.gitlinks.map(entry => ({base: entry.base, version: entry.version, sources: [
    {declaration: entry.parentSource, status: 'retained', commit: entry.parentCommit,
      gitlinks: [entry.path], repository: entry.base === 'git' ? 'https://github.com/git/git' : 'https://github.com/cachyos/zfs.git'}]}));
  records.push({base: 'libnewt', version: '0.52.25-2', sources: [{declaration: plan.alternateVcsInputs[0].declaration,
    status: 'unresolved', checksums: {b2sums: 'a'.repeat(128)}}]});
  return {plan, manifest: {collectionRun: plan.sourceCollectionRun, records}};
}

test('pinned supplement covers only the exact parent records and preserves alternate-source boundaries', () => {
  const {plan, manifest} = fixture();
  assert.equal(validateGitlinkSupplement(plan, manifest), plan);
  assert.match(plan.alternateVcsInputs[0].reviewBoundary, /does not establish original tarball byte equivalence/);
});

test('moving commits, insecure repositories, unsafe paths and repeated targets are refused', () => {
  for (const [field, value] of [['commit', 'main'], ['parentCommit', 'v1'], ['repository', 'file:///private'],
    ['repository', 'https://user:secret@github.com/org/repo'], ['path', '../outside']]) {
    const {plan, manifest} = fixture(); plan.gitlinks[0][field] = value;
    assert.throws(() => validateGitlinkSupplement(plan, manifest), /Invalid pinned/);
  }
  const {plan, manifest} = fixture(); plan.gitlinks.push(structuredClone(plan.gitlinks[0]));
  assert.throws(() => validateGitlinkSupplement(plan, manifest), /Invalid pinned/);
});

test('different collection, missing parent, unretained parent and changed parent commit are refused', () => {
  let {plan, manifest} = fixture(); plan.sourceCollectionRun++;
  assert.throws(() => validateGitlinkSupplement(plan, manifest), /bounded/);
  for (const change of [records => records.shift(), records => {records[0].sources[0].status = 'unresolved';},
    records => {records[0].sources[0].commit = 'f'.repeat(40);}, records => {records[0].sources[0].gitlinks = [];}]) {
    const data = fixture(); change(data.manifest.records);
    assert.throws(() => validateGitlinkSupplement(data.plan, data.manifest), /parent differs/);
  }
});

test('an alternate release cannot silently replace an already retained original input', () => {
  const {plan, manifest} = fixture(); manifest.records.at(-1).sources[0].status = 'retained';
  assert.throws(() => validateGitlinkSupplement(plan, manifest), /preserve an actual unresolved/);
});
