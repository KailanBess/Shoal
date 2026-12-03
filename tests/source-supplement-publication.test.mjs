import {test} from 'node:test';import assert from 'node:assert/strict';
import fs from 'node:fs/promises';import path from 'node:path';import os from 'node:os';import{createHash}from'node:crypto';
import{validateSupplementPublication,validateProtectedSourceRelease,verifySourceSupplementFiles,publishSourceSupplement}from'../scripts/publish-source-supplement.mjs';
const configured=JSON.parse(await fs.readFile(new URL('../config/source-supplement-publication.json',import.meta.url),'utf8'));
validateSupplementPublication(configured);
// Requests may be enabled after actual byte review. Refusal tests use an
// explicitly disabled fixture rather than preventing reviewed publication.
const config={...configured,enabled:false,reviewed:{sourceBytes:false,supplementBoundaries:false,permanentDistribution:false}};
test('disabled fixture requires every explicit source review before publication is enabled',()=>{
 assert.equal(validateSupplementPublication(structuredClone(config)).enabled,false);
 const request=structuredClone(config);request.enabled=true;assert.throws(()=>validateSupplementPublication(request),/explicit source reviews/);
 for(const key of Object.keys(request.reviewed))request.reviewed[key]=true;
 assert.equal(validateSupplementPublication(request).enabled,true);
});
test('disabled request stops before any filesystem or API mutation',async()=>{
 await assert.rejects(publishSourceSupplement('does-not-exist',config),/publication disabled/);
 const request=structuredClone(config);request.enabled=true;for(const key of Object.keys(request.reviewed))request.reviewed[key]=true;
 if(process.env.GITHUB_ACTIONS!=='true')await assert.rejects(publishSourceSupplement('does-not-exist',request),/main workflow/);
});
test('original release/tag, unsafe paths, duplicate identities and non-source assets are refused',()=>{
 for(const mutate of [r=>{r.tag='v0.1.0-preview.3';},r=>{r.protectedRelease.id++;},r=>{r.protectedRelease.tagCommit='a'.repeat(40);},r=>{r.files[0].path='../outside';},r=>{r.files[0].name='payload.iso';},r=>{r.files.push(r.files[0]);},r=>{r.protectedRelease.assets[1]=r.protectedRelease.assets[0];},r=>{r.artifact.bytes=64*1024**2;}]){
  const request=structuredClone(config);mutate(request);assert.throws(()=>validateSupplementPublication(request));
 }
});
test('protected original snapshot verifies all forty hashes and refuses altered or duplicate assets',()=>{
 const release={id:config.protectedRelease.id,tag_name:config.protectedRelease.tag,draft:false,prerelease:true};
 const assets=config.protectedRelease.assets.map((item,index)=>({id:index+1,name:item.name,size:item.bytes,digest:'sha256:'+item.sha256,state:'uploaded'}));
 assert.equal(validateProtectedSourceRelease(config,release,assets,config.protectedRelease.tagCommit).length,40);
 for(const alter of [a=>{a[0].digest='sha256:'+'0'.repeat(64);},a=>{a[0].size++;},a=>{a[0].state='new';},a=>{a[1]={...a[0]};},a=>{a.pop();}]){
  const copy=structuredClone(assets);alter(copy);assert.throws(()=>validateProtectedSourceRelease(config,release,copy,config.protectedRelease.tagCommit),/changed/);
 }
});
test('local source verification rejects altered input bytes and unknown files before publication',async()=>{
 const root=await fs.mkdtemp(path.join(os.tmpdir(),'shoal-supplement-publication-'));
 try{
  await fs.mkdir(path.join(root,'source-gitlinks'));
  for(const item of config.files)await fs.writeFile(path.join(root,item.path),Buffer.alloc(item.bytes));
  await assert.rejects(verifySourceSupplementFiles(root,config),/SHA256 differs/);
  await fs.writeFile(path.join(root,'unexpected'),'fixture');
  await assert.rejects(verifySourceSupplementFiles(root,config),/Unexpected or missing/);
 }finally{assert.equal(path.dirname(root),os.tmpdir());assert.match(path.basename(root),/^shoal-supplement-publication-/);await fs.rm(root,{recursive:true,force:true});}
});
