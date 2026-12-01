// Reuse immutable source bundles only after comparing both actual inventories
// against their independently retained authoritative repository descriptors.
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import path from 'node:path';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {hashFile,validateSourcePlan,validateSourceMapping} from './retain-system-sources.mjs';
const execute=promisify(execFile), HASH=/^[a-f0-9]{64}$/;
const ordered=value=>value&&typeof value==='object'?Array.isArray(value)?value.map(ordered):Object.fromEntries(Object.keys(value).sort().map(k=>[k,ordered(value[k])])):value;
const stable=value=>JSON.stringify(ordered(value));
async function command(args){return(await execute('tar',args,{encoding:'utf8',timeout:30000,maxBuffer:128*1024**2})).stdout;}
function fields(text){const out={};let key;for(const line of text.split(/\r?\n/)){if(/^%[A-Z0-9_]+%$/.test(line)){key=line.slice(1,-1);out[key]=[];}else if(line&&key)out[key].push(line);}return out;}
export async function readActualSourceInventory(evidence,binding){
 const file=path.join(evidence,'iso-packages.txt');if(await hashFile(file)!==binding.inventorySha256)throw Error('Actual inventory digest differs');
 const config=await fsp.readFile(path.join(evidence,'iso-build-pacman.conf'),'utf8');
 const order=[...config.matchAll(/^\[([^\]]+)\]\s*$/gm)].map(m=>m[1]).filter(n=>n!=='options');
 if(stable(order)!==stable(['cachyos','core','extra','multilib','shoal-local']))throw Error('Actual image repository precedence differs');
 const descriptors=[];
 for(const repository of ['cachyos','core','extra']){
  const db=path.join(evidence,'repository-databases',repository+'.db');
  const entries=(await command(['-tf',db])).trim().split(/\r?\n/);
  if(entries.some(n=>n.startsWith('/')||n.split('/').includes('..')||(!n.endsWith('/')&&!n.endsWith('/desc'))))throw Error('Unsafe retained database');
  for(const text of(await command(['-xOf',db])).split(/(?=^%FILENAME%$)/m).filter(Boolean)){const f=fields(text);if(f.NAME?.length===1&&f.VERSION?.length===1)descriptors.push({repository,fields:f});}
 }
 const seen=new Set();const packages=(await fsp.readFile(file,'utf8')).trim().split(/\r?\n/).map(line=>{
  const match=/^([a-z0-9][a-z0-9+_.-]*) ([^\s]+)$/.exec(line);if(!match||seen.has(match[1]))throw Error('Invalid actual package identity');const[,name,version]=match;seen.add(name);
  const records=descriptors.filter(r=>r.fields.NAME[0]===name&&r.fields.VERSION[0]===version);
  // Preserve the collector's explicit CachyOS/core/extra precedence. Lower
  // priority repositories can carry a different build at the same version;
  // duplicates inside the selected repository remain ambiguous and rejected.
  if(records.length&&records.filter(r=>r.repository===records[0].repository).length!==1)throw Error('Ambiguous authoritative package descriptor');
  const r=records[0];return{name,version,...(r?{repository:r.repository,base:r.fields.BASE?.[0]??name,licenses:r.fields.LICENSE??[],upstream:r.fields.URL??[],binarySha256:r.fields.SHA256SUM?.[0]}:{status:'custom-or-unmatched-actual-repository-record'})};
 });return{buildSource:binding.buildSource,buildRun:binding.buildRun,inventorySha256:binding.inventorySha256,packages};
}
export function validateRebindComparison(plan,prior,priorIndex,oldInventory,newInventory){
 validateSourcePlan(plan);const from=plan.rebindFrom;if(!from)throw Error('Explicit rebind provenance required');
 if(prior.schemaVersion!==1||prior.collectionRun!==from.collectionRun||prior.buildSource!==from.buildSource||prior.buildRun!==from.buildRun||prior.inventorySha256!==from.inventorySha256||prior.completeCorrespondingSourceAudit!==false||!Array.isArray(prior.unresolved)||!Array.isArray(prior.records))throw Error('Prior manifest provenance/audit differs');
 validateSourcePlan(priorIndex.plan);
 for(const [observed,expected]of [[oldInventory,from],[newInventory,plan],[priorIndex.inventory,from],[priorIndex.plan,from]])for(const key of ['buildSource','buildRun','inventorySha256'])if(observed[key]!==expected[key])throw Error('Inventory provenance differs');
 if(stable(priorIndex.inventory.packages)!==stable(oldInventory.packages))throw Error('Prior classifier differs from authoritative old descriptors');
 if(stable(priorIndex.plan.packages)!==stable(plan.packages)||stable(priorIndex.records)!==stable(prior.records))throw Error('Recipe/declaration or retained-record drift');
 validateSourceMapping(plan,newInventory.packages);validateSourceMapping(priorIndex.plan,oldInventory.packages);
 const compared=[];
 for(const group of plan.packages)for(const name of group.packages){
  const old=oldInventory.packages.find(p=>p.name===name),fresh=newInventory.packages.find(p=>p.name===name);
  if(!old||!fresh||!HASH.test(old.binarySha256??'')||!HASH.test(fresh.binarySha256??'')||stable(old)!==stable(fresh))throw Error('Actual reused package version/base/binary hash or descriptor drift: '+name);
  compared.push({name,base:fresh.base,version:fresh.version,binarySha256:fresh.binarySha256});
 }return compared;
}
export async function verifyPriorSourceAssets(root,manifest){
 if(!Array.isArray(manifest.assets)||manifest.assets.length<1||manifest.assets.length>2000)throw Error('Invalid source assets');
 const names=new Set(['SYSTEM-SOURCES.json']);let total=0;
 for(const a of manifest.assets){if(!/^source-system-[a-z0-9._-]+\.(?:tar\.gz|tar\.xz|tar\.zst|json|txt|asc)$/.test(a.name??'')||names.has(a.name)||!HASH.test(a.sha256??'')||!Number.isSafeInteger(a.bytes)||a.bytes<=0||a.bytes>=2*1024**3)throw Error('Invalid prior asset');names.add(a.name);total+=a.bytes;if(total>32*1024**3)throw Error('Source assets exceed bound');const file=path.join(root,a.name),s=await fsp.lstat(file);if(!s.isFile()||s.isSymbolicLink()||s.size!==a.bytes||await hashFile(file)!==a.sha256)throw Error('Missing/different prior source bytes');}
 if((await fsp.readdir(root)).some(n=>!names.has(n)))throw Error('Unexpected prior source file');
}
export async function rebindSystemSources(project,plan,collectionRun){
 validateSourcePlan(plan);if(!Number.isSafeInteger(collectionRun)||collectionRun<=0)throw Error('Invalid collection run');
 const priorRoot=path.join(project,'reports/source-prior'),manifestPath=path.join(priorRoot,'SYSTEM-SOURCES.json');
 if(await hashFile(manifestPath)!==plan.rebindFrom.manifestSha256)throw Error('Prior manifest digest differs');
 const prior=JSON.parse(await fsp.readFile(manifestPath));await verifyPriorSourceAssets(priorRoot,prior);
 const priorIndex=JSON.parse(await fsp.readFile(path.join(priorRoot,'source-system-package-mapping.json')));
 const oldEvidence=path.join(project,'reports/source-prior-build-evidence/build/reports'),newEvidence=path.join(project,'reports/source-build-evidence/build/reports');
 const oldInventory=await readActualSourceInventory(oldEvidence,plan.rebindFrom),inventory=await readActualSourceInventory(newEvidence,plan);
 const compared=validateRebindComparison(plan,prior,priorIndex,oldInventory,inventory);
 const output=path.join(project,'out/system-sources'),build=path.join(project,'build/source-rebind');if(fs.existsSync(output)||fs.existsSync(build))throw Error('Requires fresh rebind directories');await fsp.mkdir(output,{recursive:true});await fsp.mkdir(build,{recursive:true});
 const evidenceFiles=['iso-packages.txt','iso-build-pacman.conf','repository-databases/cachyos.db','repository-databases/core.db','repository-databases/extra.db'];
 const evidenceDigests=[];for(const file of evidenceFiles)evidenceDigests.push({file,priorSha256:await hashFile(path.join(oldEvidence,file)),currentSha256:await hashFile(path.join(newEvidence,file))});
 const sourceReuse={collectionRun:prior.collectionRun,buildRun:prior.buildRun,buildSource:prior.buildSource,inventorySha256:prior.inventorySha256,manifestSha256:plan.rebindFrom.manifestSha256,originalArchiveBytesPreserved:true,comparison:'Exact actual name/version/base and authoritative retained repository descriptors including binary SHA256; unchanged fixed recipe/source declarations',comparedPackages:compared,evidenceDigests};
 const assets=[];
 for(const a of prior.assets){if(a.name==='source-system-package-mapping.json')continue;await fsp.copyFile(path.join(priorRoot,a.name),path.join(output,a.name),fs.constants.COPYFILE_EXCL);assets.push(a);}
 for(const [source,label]of [['SYSTEM-SOURCES.json','manifest'],['source-system-package-mapping.json','mapping']]){const name='source-system-prior-'+label+'-'+prior.collectionRun+'.json';await fsp.copyFile(path.join(priorRoot,source),path.join(output,name),fs.constants.COPYFILE_EXCL);assets.push({name,bytes:(await fsp.stat(path.join(output,name))).size,sha256:await hashFile(path.join(output,name))});}
 // Keep new actual repo evidence in a distinct bundle; old evidence inside
 // original bundles remains explicitly historical and is never rewritten.
 for(const name of evidenceFiles){const dest=path.join(build,name);await fsp.mkdir(path.dirname(dest),{recursive:true});await fsp.copyFile(path.join(newEvidence,name),dest,fs.constants.COPYFILE_EXCL);}
 await fsp.writeFile(path.join(build,'SOURCE-REBIND.json'),JSON.stringify(sourceReuse,null,2)+'\n');
 const name='source-system-rebind-'+collectionRun+'.tar.gz';await execute('tar',['--sort=name','--mtime=@0','--owner=0','--group=0','--numeric-owner','-czf',path.join(output,name),'-C',build,'iso-packages.txt','iso-build-pacman.conf','repository-databases','SOURCE-REBIND.json'],{timeout:30000});
 assets.push({name,bytes:(await fsp.stat(path.join(output,name))).size,sha256:await hashFile(path.join(output,name))});
 const index='source-system-package-mapping.json';await fsp.writeFile(path.join(output,index),JSON.stringify({inventory,plan,records:prior.records,sourceReuse},null,2)+'\n');assets.push({name:index,bytes:(await fsp.stat(path.join(output,index))).size,sha256:await hashFile(path.join(output,index))});
 const manifest={schemaVersion:1,buildSource:plan.buildSource,buildRun:plan.buildRun,collectionRun,inventorySha256:plan.inventorySha256,completeCorrespondingSourceAudit:false,scope:plan.scope,sourceReuse,records:prior.records,assets,unresolved:prior.unresolved};
 await verifyPriorSourceAssets(output,manifest);await fsp.writeFile(path.join(output,'SYSTEM-SOURCES.json'),JSON.stringify(manifest,null,2)+'\n');return manifest;
}
