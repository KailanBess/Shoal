import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { checkPublicationRuns, validateReleaseRequest, REQUIRED_REVIEWS } from '../scripts/validate-release-request.mjs';

function onlineRequest() {
  return {schemaVersion:1, enabled:true, tag:'v0.1.0-preview.3',
    tagSourcePolicy:'main-ancestor-with-identical-runtime-inputs', buildSource:'a'.repeat(40),
    buildRun:1, observationRun:2, preparedRun:3, installedRun:4, installerRun:5,
    sourceRun:6, onlineRun:7,
    reviewed:{...Object.fromEntries(REQUIRED_REVIEWS.map(key => [key,true])), onlineUpgrade:true}};
}

test('optional online qualification requires a reviewed positive run identity', () => {
  const request=onlineRequest();
  assert.equal(validateReleaseRequest({...request,releaseId:123}).releaseId,123);
  for(const releaseId of [0,-1,1.5,'123',Number.MAX_SAFE_INTEGER+1])
    assert.throws(()=>validateReleaseRequest({...request,releaseId}),/selected release ID/);
  assert.equal(validateReleaseRequest(request).onlineRun,7);
  request.reviewed.onlineUpgrade=false;
  assert.throws(()=>validateReleaseRequest(request),/Online upgrade/);
  request.reviewed.onlineUpgrade=true;
  request.onlineRun=0;
  assert.throws(()=>validateReleaseRequest(request),/Online upgrade/);
  request.onlineRun=-1;
  assert.throws(()=>validateReleaseRequest(request),/Invalid.*online/);
});

test('online qualification binds successful workflow/job, exact image and merged source', () => {
  const request=onlineRequest(), onlineHead='b'.repeat(40);
  const paths=['preview-iso','observe-iso','prepare-download','installed-system','calamares','source-retention','calamares-online'];
  const api=endpoint=> {
    if(endpoint.includes('/contents/')) return {encoding:'base64',content:Buffer.from(JSON.stringify({runId:1,kind:'shoal',buildRun:1,buildSource:request.buildSource})).toString('base64')};
    if(endpoint.includes('/jobs?')) return {jobs:['build','observe','prepare','install','collect'].map(name=>({name,status:'completed',conclusion:'success'}))};
    const id=Number(endpoint.split('/').at(-1));
    return {status:'completed',conclusion:'success',path:'.github/workflows/'+paths[id-1]+'.yml',head_sha:id===7?onlineHead:request.buildSource,repository:{full_name:'KailanBess/Shoal'}};
  };
  const ancestors=[];
  checkPublicationRuns(request,api,sha=>ancestors.push(sha));
  assert.equal(ancestors.length,7);
  assert.equal(ancestors.at(-1),onlineHead);
  for(const conclusion of ['failure','cancelled']) assert.throws(()=>checkPublicationRuns(request,endpoint=>endpoint.endsWith('/7')?{...api(endpoint),conclusion}:api(endpoint),()=>{}),/Unqualified/);
  assert.throws(()=>checkPublicationRuns(request,endpoint=>endpoint.endsWith('/7')?{...api(endpoint),path:'.github/workflows/calamares.yml'}:api(endpoint),()=>{}),/Unqualified/);
  assert.throws(()=>checkPublicationRuns(request,endpoint=>endpoint.includes('/7/jobs?')?{jobs:[{name:'observe',status:'completed',conclusion:'failure'}]}:api(endpoint),()=>{}),/Evidence job/);
  assert.throws(()=>checkPublicationRuns(request,endpoint=>endpoint.includes('/contents/')&&endpoint.includes('ref='+onlineHead)?{encoding:'base64',content:Buffer.from(JSON.stringify({runId:99,kind:'shoal'})).toString('base64')}:api(endpoint),()=>{}),/different image/);
  assert.throws(()=>checkPublicationRuns(request,api,sha=>{if(sha===onlineHead)throw Error('outside main');}),/outside main/);
});

test('publication refuses unreviewed captures, mismatched image evidence and unsuccessful runs', () => {
  const request = JSON.parse(readFileSync(new URL('../config/release-request.json', import.meta.url)));
  delete request.onlineRun;
  request.enabled = false;
  request.observationRun = 0;
  request.preparedRun = 0;
  request.reviewed = {desktop: false, aquarium: false, fishbowl: false};
  assert.equal(validateReleaseRequest(request).enabled, false);
  request.enabled = true;
  assert.throws(() => validateReleaseRequest(request), /reviewed/);
  request.observationRun = 2;
  request.preparedRun = 3;
  request.reviewed = Object.fromEntries(REQUIRED_REVIEWS.map(key => [key, true]));
  request.installedRun = 4;
  request.installerRun = 5;
  request.sourceRun = 6;
  const paths = { [request.buildRun]: '.github/workflows/preview-iso.yml', 2: '.github/workflows/observe-iso.yml', 3: '.github/workflows/prepare-download.yml', 4: '.github/workflows/installed-system.yml', 5: '.github/workflows/calamares.yml', 6: '.github/workflows/source-retention.yml' };
  let image = request.buildRun;
  let conclusion = 'success';
  const api = endpoint => endpoint.includes('/contents/') ? { encoding: 'base64', content: Buffer.from(JSON.stringify({ runId: image, kind: 'shoal', buildRun: image, buildSource: request.buildSource })).toString('base64') } : endpoint.includes('/jobs?') ? { jobs: ['build', 'observe', 'observe-uefi', 'prepare', 'install', 'collect'].map(name => ({name, status:'completed', conclusion})) } : { status: 'completed', conclusion, path: paths[endpoint.split('/').at(-1)], head_sha: request.buildSource, repository: { full_name: 'KailanBess/Shoal' } };
  const ancestors = [];
  checkPublicationRuns(request, api, sha => ancestors.push(sha));
  assert.equal(ancestors.length, 6);
  request.reviewed.calamaresInstaller = false;
  assert.throws(() => validateReleaseRequest(request), /Calamares/);
  request.reviewed.calamaresInstaller = true;
  assert.throws(() => checkPublicationRuns(request, endpoint => endpoint.endsWith('/5') ? { ...api(endpoint), conclusion: 'failure' } : api(endpoint), () => {}), /Unqualified/);
  assert.throws(() => checkPublicationRuns(request, endpoint => endpoint.includes('calamares-request.json') ? { encoding: 'base64', content: Buffer.from(JSON.stringify({ runId: 99, kind: 'shoal' })).toString('base64') } : api(endpoint), () => {}), /different image/);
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
