import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { checkPublicationRuns, validateReleaseRequest } from '../scripts/validate-release-request.mjs';

test('publication refuses unreviewed captures, mismatched image evidence and unsuccessful runs', () => {
  const request = JSON.parse(readFileSync(new URL('../config/release-request.json', import.meta.url)));
  request.enabled = false;
  request.observationRun = 0;
  request.preparedRun = 0;
  request.reviewed = {desktop: false, aquarium: false, fishbowl: false};
  assert.equal(validateReleaseRequest(request).enabled, false);
  request.enabled = true;
  assert.throws(() => validateReleaseRequest(request), /reviewed/);
  request.observationRun = 2;
  request.preparedRun = 3;
  request.reviewed = { desktop: true, aquarium: true, fishbowl: true };
  const paths = { [request.buildRun]: '.github/workflows/preview-iso.yml', 2: '.github/workflows/observe-iso.yml', 3: '.github/workflows/prepare-download.yml' };
  let image = request.buildRun;
  let conclusion = 'success';
  const api = endpoint => endpoint.includes('/contents/') ? { encoding: 'base64', content: Buffer.from(JSON.stringify({ runId: image, kind: 'shoal' })).toString('base64') } : endpoint.includes('/jobs?') ? { jobs: ['build', 'observe', 'observe-uefi', 'prepare'].map(name => ({name, status:'completed', conclusion})) } : { status: 'completed', conclusion, path: paths[endpoint.split('/').at(-1)], head_sha: request.buildSource, repository: { full_name: 'KailanBess/Shoal' } };
  const ancestors = [];
  checkPublicationRuns(request, api, sha => ancestors.push(sha));
  assert.equal(ancestors.length, 3);
  checkPublicationRuns(request, endpoint => {
    const value = api(endpoint);
    if (endpoint.endsWith('/' + request.buildRun)) return {...value, conclusion: 'failure'};
    return value;
  }, () => {});
  request.observationRun = request.buildRun;
  checkPublicationRuns(request, api, () => {});
  request.observationRun = 2;
  image = 99;
  assert.throws(() => checkPublicationRuns(request, api, () => {}), /different image/);
  conclusion = 'cancelled';
  assert.throws(() => checkPublicationRuns(request, api, () => {}), /Unqualified|Evidence job/);
});
