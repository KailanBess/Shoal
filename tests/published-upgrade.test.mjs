import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {validatePublishedUpgrade} from '../scripts/download-published-upgrade-image.mjs';
const request=JSON.parse(fs.readFileSync(new URL('../config/published-kernel-upgrade.json',import.meta.url),'utf8'));
test('kernel qualification requires the exact verified public image',()=>{
  assert.equal(validatePublishedUpgrade(structuredClone(request)).sha256,request.sha256);
  for(const edit of [r=>r.tag='latest',r=>r.sha256='a'.repeat(64),r=>r.bytes++,r=>r.parts.reverse(),r=>r.parts[0].name='../outside',r=>r.parts[0].bytes++,r=>r.parts[0].sha256='invalid',r=>r.expectedBeforeKernel='current']){
    const bad=structuredClone(request);edit(bad);assert.throws(()=>validatePublishedUpgrade(bad));
  }
});
