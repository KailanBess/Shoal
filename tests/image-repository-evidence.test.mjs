import {test} from 'node:test';
import assert from 'node:assert/strict';
import {mkdtemp,mkdir,writeFile,readFile,rm} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {repositoryEvidence} from '../scripts/image-repository-evidence.mjs';
const order=['cachyos','core','extra','multilib','shoal-local'];
const source='a'.repeat(40),inventory='b'.repeat(64);

async function fixture(){
  const root=await mkdtemp(path.join(tmpdir(),'shoal-repo-evidence-'));
  const folder=path.join(root,'image-repository-databases');await mkdir(folder);
  const files=[];
  for(const repo of order){const data=Buffer.from('fixture '+repo);await writeFile(path.join(folder,repo+'.db'),data);files.push({file:repo+'.db',bytes:data.length,sha256:createHash('sha256').update(data).digest('hex')});}
  const manifest={schemaVersion:1,kind:'actual-image-transaction-before-cleanup',sourceCommit:source,inventorySha256:inventory,repositoryOrder:order,files,completeCorrespondingSourceAudit:false};
  const save=()=>writeFile(path.join(folder,'manifest.json'),JSON.stringify(manifest));await save();
  return {root,folder,manifest,save,close:()=>rm(root,{recursive:true,force:true})};
}

test('target transaction selection binds source, actual inventory, all repositories and bytes',async()=>{
  const f=await fixture();try{
    const result=await repositoryEvidence(f.root,source,inventory);
    assert.deepEqual(result.databases.map(x=>x.repository),order);
    assert.equal(result.provenance.kind,'actual-image-transaction-before-cleanup');
    assert.equal(result.extraFiles[0].name,'image-repository-manifest.json');
    await assert.rejects(repositoryEvidence(f.root,'c'.repeat(40),inventory),/different image/);
    await assert.rejects(repositoryEvidence(f.root,source,'d'.repeat(64)),/different image/);
    const file=path.join(f.folder,'extra.db'),before=await readFile(file);before[0]^=1;await writeFile(file,before);
    await assert.rejects(repositoryEvidence(f.root,source,inventory),/bytes differ/);
  }finally{await f.close();}
});

test('partial, duplicate and escaped target metadata never falls back to a host snapshot',async()=>{
  for(const change of [f=>f.manifest.files.push(f.manifest.files[0]),
    f=>f.manifest.files.pop(),f=>f.manifest.files[0].file='../outside.db']){
    const f=await fixture();try{change(f);await f.save();await assert.rejects(repositoryEvidence(f.root,source,inventory));}finally{await f.close();}
  }
  const f=await fixture();try{await rm(path.join(f.folder,'manifest.json'));await assert.rejects(repositoryEvidence(f.root,source,inventory));}finally{await f.close();}
});

test('legacy build evidence is explicitly labelled as a host snapshot',async()=>{
  const root=await mkdtemp(path.join(tmpdir(),'shoal-host-evidence-'));try{
    const result=await repositoryEvidence(root,source,inventory);
    assert.equal(result.provenance.kind,'legacy-builder-host-snapshot');
    assert.equal(result.databases.length,3);
  }finally{await rm(root,{recursive:true,force:true});}
});
