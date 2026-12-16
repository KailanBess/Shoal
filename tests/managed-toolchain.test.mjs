import {test} from 'node:test';
import assert from 'node:assert/strict';
import {verifyManagedToolchain} from '../scripts/check-managed-toolchain.mjs';

test('SDK upgrades cannot hide a missing runtime required by actual net10 checks',()=>{
  const only11='Microsoft.NETCore.App 11.0.1 [/usr/share/dotnet/shared/Microsoft.NETCore.App]\n';
  assert.throws(()=>verifyManagedToolchain('11.0.101',only11),/10 SDK/);
  assert.throws(()=>verifyManagedToolchain('10.0.116',only11),/10 runtime/);
  assert.throws(()=>verifyManagedToolchain('10.0.116-preview.1',only11),/stable/);
  const both=only11+'Microsoft.NETCore.App 10.0.16 [/usr/share/dotnet/shared/Microsoft.NETCore.App]\n';
  const result=verifyManagedToolchain('10.0.116\n',both);
  assert.deepEqual(result.compatibleTestRuntimes,['10.0.16']);
  assert.equal(result.unsupportedMajorRollForward,false);
  assert.equal(result.appDeployment,'self-contained-net10.0');
});
