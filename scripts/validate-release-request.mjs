import { readFileSync, appendFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

export function validateReleaseRequest(request) {
  if (request.schemaVersion !== 1 || typeof request.enabled !== 'boolean' || !/^v\d+\.\d+\.\d+-preview\.\d+$/.test(request.tag ?? '') || !/^[a-f0-9]{40}$/.test(request.buildSource ?? '') || !Number.isSafeInteger(request.buildRun) || request.buildRun <= 0) throw Error('Invalid release request');
  if (!request.reviewed || ['desktop', 'aquarium', 'fishbowl'].some(key => typeof request.reviewed[key] !== 'boolean')) throw Error('Invalid desktop review record');
  for (const key of ['observationRun', 'preparedRun']) if (!Number.isSafeInteger(request[key]) || request[key] < 0) throw Error('Invalid evidence run');
  if (request.enabled && (request.observationRun === 0 || request.preparedRun === 0 || !Object.values(request.reviewed).every(value => value === true))) throw Error('Publication requires reviewed desktop and app evidence');
  return request;
}

export function checkPublicationRuns(request, api, ancestor) {
  validateReleaseRequest(request);
  if (!request.enabled) throw Error('Publication remains disabled');
  const workflows = [['buildRun', '.github/workflows/preview-iso.yml'], ['observationRun', '.github/workflows/observe-iso.yml'], ['preparedRun', '.github/workflows/prepare-download.yml']];
  for (const [key, workflow] of workflows) {
    const run = api(`repos/KailanBess/Shoal/actions/runs/${request[key]}`);
    if (run.status !== 'completed' || run.conclusion !== 'success' || run.path !== workflow || run.repository?.full_name !== 'KailanBess/Shoal' || !/^[a-f0-9]{40}$/.test(run.head_sha ?? '')) throw Error('Unqualified evidence run: ' + key);
    if (key === 'buildRun' && run.head_sha !== request.buildSource) throw Error('Build source mismatch');
    ancestor(run.head_sha);
    if (key !== 'buildRun') {
      const file = api(`repos/KailanBess/Shoal/contents/config/observation-request.json?ref=${run.head_sha}`);
      if (file.encoding !== 'base64') throw Error('Missing retained-build request');
      const retained = JSON.parse(Buffer.from(file.content, 'base64').toString('utf8'));
      if (retained.runId !== request.buildRun || retained.kind !== 'shoal') throw Error('Evidence refers to a different image');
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
