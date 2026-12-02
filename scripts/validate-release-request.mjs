import { readFileSync, appendFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

export const REQUIRED_REVIEWS = Object.freeze(['desktop', 'aquarium', 'fishbowl', 'fishnet', 'fishtank',
  'fileOrganizer', 'deviceInventory', 'workspaceLauncher', 'installedSystem', 'calamaresInstaller']);

export function validateReleaseRequest(request) {
  if(request.releaseId!==undefined&&(!Number.isSafeInteger(request.releaseId)||request.releaseId<=0))throw Error('Invalid selected release ID');
  if (request.schemaVersion !== 1 || typeof request.enabled !== 'boolean' || !/^v\d+\.\d+\.\d+-preview\.\d+$/.test(request.tag ?? '') || !/^[a-f0-9]{40}$/.test(request.buildSource ?? '') || !Number.isSafeInteger(request.buildRun) || request.buildRun <= 0) throw Error('Invalid release request');
  if (request.tagSourcePolicy !== 'main-ancestor-with-identical-runtime-inputs') throw Error('Invalid release tag source policy');
  if (!request.reviewed || ['desktop', 'aquarium', 'fishbowl'].some(key => typeof request.reviewed[key] !== 'boolean')) throw Error('Invalid desktop review record');
  for (const key of ['observationRun', 'preparedRun']) if (!Number.isSafeInteger(request[key]) || request[key] < 0) throw Error('Invalid evidence run');
  for (const key of ['installedRun', 'installerRun', 'sourceRun', 'onlineRun']) if (request[key] !== undefined && (!Number.isSafeInteger(request[key]) || request[key] < 0)) throw Error('Invalid installed/source/online evidence run');
  if (request.enabled && request.onlineRun !== undefined && (request.onlineRun <= 0 || request.reviewed.onlineUpgrade !== true)) throw Error('Online upgrade publication requires reviewed successful evidence');
  if (request.enabled && (request.observationRun === 0 || request.preparedRun === 0 ||
      !Number.isSafeInteger(request.installedRun) || request.installedRun <= 0 || !Number.isSafeInteger(request.installerRun) || request.installerRun <= 0 ||
      !Number.isSafeInteger(request.sourceRun) || request.sourceRun <= 0 ||
      REQUIRED_REVIEWS.some(key => request.reviewed[key] !== true) || !Object.values(request.reviewed).every(value => value === true)))
    throw Error('Publication requires reviewed seven-app, installed-system and Calamares evidence plus same-image source collection');
  return request;
}

export function checkPublicationRuns(request, api, ancestor) {
  validateReleaseRequest(request);
  if (!request.enabled) throw Error('Publication remains disabled');
  const sameRunObservation = request.observationRun === request.buildRun;
  const workflows = [
    ['buildRun', '.github/workflows/preview-iso.yml', 'build', null],
    ['observationRun', sameRunObservation ? '.github/workflows/preview-iso.yml' : '.github/workflows/observe-iso.yml', sameRunObservation ? 'observe-uefi' : 'observe', sameRunObservation ? null : 'observation-request.json'],
    ['preparedRun', '.github/workflows/prepare-download.yml', 'prepare', 'observation-request.json'],
    ['installedRun', '.github/workflows/installed-system.yml', 'install', 'observation-request.json'],
    ['installerRun', '.github/workflows/calamares.yml', 'observe', 'calamares-request.json'],
    ['sourceRun', '.github/workflows/source-retention.yml', 'collect', 'source-retention-plan.json']
  ];
  if (request.onlineRun !== undefined) workflows.push(['onlineRun', '.github/workflows/calamares-online.yml', 'observe', 'calamares-request.json']);
  for (const [key, workflow, jobName, retainedRequest] of workflows) {
    const run = api(`repos/KailanBess/Shoal/actions/runs/${request[key]}`);
    // A separately corrected observer can qualify an unchanged retained ISO even
    // if its original downstream capture job failed. The actual build job must
    // still have succeeded; both the replacement observer and preparation must
    // be successful, not merely have produced partial artifacts.
    if (run.status !== 'completed' || (key !== 'buildRun' && run.conclusion !== 'success') || run.path !== workflow || run.repository?.full_name !== 'KailanBess/Shoal' || !/^[a-f0-9]{40}$/.test(run.head_sha ?? '')) throw Error('Unqualified evidence run: ' + key);
    if (key === 'buildRun' && run.head_sha !== request.buildSource) throw Error('Build source mismatch');
    const jobs = api(`repos/KailanBess/Shoal/actions/runs/${request[key]}/jobs?per_page=100`).jobs;
    if (!Array.isArray(jobs) || !jobs.some(job => job.name === jobName && job.status === 'completed' && job.conclusion === 'success')) throw Error('Evidence job did not complete successfully: ' + jobName);
    ancestor(run.head_sha);
    if (retainedRequest) {
      const file = api(`repos/KailanBess/Shoal/contents/config/${retainedRequest}?ref=${run.head_sha}`);
      if (file.encoding !== 'base64') throw Error('Missing retained-build request');
      const retained = JSON.parse(Buffer.from(file.content, 'base64').toString('utf8'));
      if (key === 'sourceRun' ? retained.buildRun !== request.buildRun || retained.buildSource !== request.buildSource : retained.runId !== request.buildRun || retained.kind !== 'shoal') throw Error('Evidence refers to a different image');
    }
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  const request = validateReleaseRequest(JSON.parse(readFileSync('config/release-request.json', 'utf8')));
  if (process.argv.includes('--check-runs')) {
    if (process.env.GITHUB_ACTIONS !== 'true' || process.env.GITHUB_REPOSITORY !== 'KailanBess/Shoal' || process.env.GITHUB_REF !== 'refs/heads/main') throw Error('Publishing requires the repository main workflow');
    const api = endpoint => JSON.parse(execFileSync('gh', ['api', endpoint], { encoding: 'utf8', maxBuffer: 4 * 1024 * 1024 }));
    checkPublicationRuns(request, api, sha => execFileSync('git', ['merge-base', '--is-ancestor', sha, 'HEAD']));
  }
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, `enabled=${request.enabled}\npreparedRun=${request.preparedRun}\ntag=${request.tag}\nbuildSource=${request.buildSource}\n`);
  console.log(JSON.stringify(request, null, 2));
}
