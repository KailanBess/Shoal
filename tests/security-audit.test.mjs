import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import {verifyAudit} from '../scripts/audit-managed-dependencies.mjs';
const project = path.resolve('generated-audit.csproj');
test('audit requires coverage for the requested project', () => {
  assert.throws(() => verifyAudit({version: 1, projects: []}, project));
  assert.throws(() => verifyAudit({version: 1, projects: [{path: 'other.csproj'}]}, project));
  assert.throws(() => verifyAudit({projects: [{path: project}]}, project));
});
test('transitive advisories and unavailable audit sources cannot become a clean result', () => {
  for (const packageResult of [{vulnerabilities: [{severity: 'High', advisoryurl: 'https://example.invalid/advisory'}]}, {problems: ['advisory feed unavailable']}, {vulnerabilities: null}, {hasVulnerabilities: true}])
    assert.throws(() => verifyAudit({version: 1, projects: [{path: project, frameworks: [{transitivePackages: [packageResult]}]}]}, project));
});
test('an explicit successful no-advisory response is accepted', () => {
  const report = {version: 1, projects: [{path: project}]};
  assert.equal(verifyAudit(report, project), report);
});
