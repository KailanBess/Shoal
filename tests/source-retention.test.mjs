import {test} from 'node:test';import assert from 'node:assert/strict';
import {mkdtemp,writeFile,rm}from'node:fs/promises';import{tmpdir}from'node:os';import{join,dirname,basename,resolve}from'node:path';import{createHash}from'node:crypto';
import{validateSourcePlan,validateSourceMapping,checkSourceFile}from'../scripts/retain-system-sources.mjs';
const plan=()=>({schemaVersion:1,buildSource:'a'.repeat(40),buildRun:1,inventorySha256:'b'.repeat(64),completeCorrespondingSourceAudit:false,packages:[{base:'fixture',version:'1.0-1',packages:['fixture'],recipeRepository:'https://gitlab.archlinux.org/archlinux/packaging/packages/fixture.git',recipeCommit:'c'.repeat(40),sources:[{source:'https://example.invalid/fixture.tar.xz',checksums:{sha256sums:'d'.repeat(64)}}]}]});
test('source plan refuses moving recipe refs, escaped paths and unsupported complete-audit claims',()=>{
 const value=plan();assert.equal(validateSourcePlan(value),value);
 value.packages[0].recipeCommit='main';assert.throws(()=>validateSourcePlan(value),/identity/);
 value.packages[0].recipeCommit='c'.repeat(40);value.packages[0].recipeSubdirectory='../outside';assert.throws(()=>validateSourcePlan(value),/path/);
 delete value.packages[0].recipeSubdirectory;value.completeCorrespondingSourceAudit=true;assert.throws(()=>validateSourcePlan(value),/plan/);
});
test('source byte checks accept declared hashes and reject altered inputs',async()=>{
 const root=await mkdtemp(join(tmpdir(),'shoal-source-hash-'));try{
  const file=join(root,'source');const bytes=Buffer.from('generated source fixture\n');await writeFile(file,bytes);
  const expected=createHash('blake2b512').update(bytes).digest('hex');assert.deepEqual(await checkSourceFile(file,{b2sums:expected}),['b2sums']);
  await writeFile(file,'changed\n');await assert.rejects(checkSourceFile(file,{b2sums:expected}),/checksum mismatch/);
 }finally{assert.equal(dirname(resolve(root)),resolve(tmpdir()));assert.match(basename(root),/^shoal-source-hash-/);await rm(root,{recursive:true,force:true});}
});
test('fixed source groups must match actual installed package names, versions and bases',()=>{
 const value=plan();assert.doesNotThrow(()=>validateSourceMapping(value,[{name:'fixture',version:'1.0-1',base:'fixture'}]));
 assert.throws(()=>validateSourceMapping(value,[{name:'fixture',version:'2.0-1',base:'fixture'}]),/actual installed/);
 assert.throws(()=>validateSourceMapping(value,[{name:'fixture',version:'1.0-1',base:'foreign'}]),/actual installed/);
 assert.throws(()=>validateSourceMapping(value,[]),/actual installed/);
});
