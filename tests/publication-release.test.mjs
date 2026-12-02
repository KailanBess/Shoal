import {test} from 'node:test';
import assert from 'node:assert/strict';
import {mkdtemp,writeFile,unlink,rmdir} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {createHash} from 'node:crypto';
import {resolveRelease,uploadAssetById} from '../scripts/publication-release.mjs';

const draft={id:123,tag_name:'v0.1.0-preview.3',draft:true,prerelease:true};
test('reviewed explicit release ID bypasses ambiguous indexes and refuses a changed identity',async()=>{
  const forbidden=()=>{throw Error('Must not list, guess or create');};
  const input={tag:draft.tag_name,selectedId:123,list:forbidden,lookup:forbidden,create:forbidden};
  assert.equal((await resolveRelease({...input,lookupId:async id=>{assert.equal(id,123);return draft;}})).id,123);
  await assert.rejects(resolveRelease({...input,selectedId:0}),/Invalid explicitly/);
  await assert.rejects(resolveRelease({...input,lookupId:()=>({...draft,id:124})}),/ID differs/);
  await assert.rejects(resolveRelease({...input,lookupId:()=>({...draft,tag_name:'another'})}),/identity/);
});
test('new draft ID survives a stale empty release listing without a second lookup',async()=>{
  let lists=0,creates=0;
  const result=await resolveRelease({tag:draft.tag_name,list:()=>{lists++;return[];},lookup:()=>null,
    create:()=>{creates++;return draft;}});
  assert.equal(result.id,123);assert.equal(lists,1);assert.equal(creates,1);
});
test('authenticated tag lookup reuses an unindexed draft instead of creating another',async()=>{
  const result=await resolveRelease({tag:draft.tag_name,list:()=>[],lookup:()=>draft,
    create:()=>{throw Error('Must not create a duplicate');}});
  assert.equal(result.id,123);
});
test('ambiguous, mismatched and unexpectedly published creation responses are refused',async()=>{
  const run=(list,lookup,create)=>resolveRelease({tag:draft.tag_name,list:()=>list,lookup:()=>lookup,create:()=>create});
  await assert.rejects(run([draft,{...draft,id:124}],null,null),/Ambiguous/);
  await assert.rejects(run([],{...draft,tag_name:'another'},null),/identity/);
  await assert.rejects(run([],null,{...draft,draft:false}),/unpublished/);
  await assert.rejects(run([ {...draft,prerelease:false} ],null,null),/identity/);
});
test('asset upload streams to the selected release ID and checks server byte/digest acknowledgement',async()=>{
  const dir=await mkdtemp(join(tmpdir(),'shoal-release-upload-')),file=join(dir,'payload.pkg.tar.zst');
  const data=Buffer.alloc(128*1024,42),sha256=createHash('sha256').update(data).digest('hex');
  await writeFile(file,data);
  const input={repository:'KailanBess/Shoal',releaseId:123,file,name:'payload.pkg.tar.zst',bytes:data.length,sha256,token:'dummy-ci-token'};
  try{
    const fetcher=async(url,options)=>{
      assert.equal(url,'https://uploads.github.com/repos/KailanBess/Shoal/releases/123/assets?name=payload.pkg.tar.zst');
      assert.equal(options.redirect,'error');assert.equal(options.headers['Content-Length'],String(data.length));
      assert.equal(options.headers.Authorization,'Bearer dummy-ci-token');assert.equal(options.body.constructor.name,'ReadStream');
      const hash=createHash('sha256');let bytes=0;
      for await(const chunk of options.body){hash.update(chunk);bytes+=chunk.length;}
      assert.equal(bytes,data.length);assert.equal(hash.digest('hex'),sha256);
      return new Response(JSON.stringify({name:input.name,size:bytes,state:'uploaded',digest:'sha256:'+sha256}));
    };
    assert.equal((await uploadAssetById({...input,fetcher})).state,'uploaded');
    await assert.rejects(uploadAssetById({...input,fetcher:async()=>new Response(JSON.stringify({name:input.name,size:1,state:'uploaded',digest:'sha256:'+sha256}))}),/acknowledgement/);
    await assert.rejects(uploadAssetById({...input,fetcher:async()=>new Response('unavailable',{status:503})}),/HTTP 503/);
    await assert.rejects(uploadAssetById({...input,releaseId:-1,fetcher}),/Invalid bounded/);
  }finally{await unlink(file);await rmdir(dir);}
});
