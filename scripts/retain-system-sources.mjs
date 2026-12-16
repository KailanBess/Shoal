// Retain data from fixed upstream source declarations. Never evaluates PKGBUILDs.
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import path from 'node:path';
import crypto from 'node:crypto';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {pathToFileURL} from 'node:url';
import {repositoryEvidence} from './image-repository-evidence.mjs';
const execute=promisify(execFile);
const SHA=/^[a-f0-9]{40}$/;
const HASH=/^[a-f0-9]{64}$/;
const LABEL=/^[a-z0-9][a-z0-9+_.-]{0,100}$/;
const MAX_FILE=1024**3;
const MAX_BUNDLE=1536*1024**2;
const label=value=>value.replace(/[^a-zA-Z0-9+_.-]/g,'-').slice(0,150);

export function validateSourcePlan(plan){
 if(plan.schemaVersion!==1||!SHA.test(plan.buildSource??'')||!Number.isSafeInteger(plan.buildRun)||plan.buildRun<=0||!HASH.test(plan.inventorySha256??'')||plan.completeCorrespondingSourceAudit!==false||!Array.isArray(plan.packages)||plan.packages.length<1||plan.packages.length>100)throw Error('Invalid bounded source-retention plan');
 const identities=new Set();
 if(plan.reuseCollectionRun!==undefined&&(!Number.isSafeInteger(plan.reuseCollectionRun)||plan.reuseCollectionRun<=0))throw Error('Invalid source reuse run');
 if(plan.rebindFrom){const r=plan.rebindFrom;if(plan.reuseCollectionRun!==undefined||!Number.isSafeInteger(r.collectionRun)||r.collectionRun<=0||!Number.isSafeInteger(r.buildRun)||r.buildRun<=0||!SHA.test(r.buildSource??'')||!HASH.test(r.inventorySha256??'')||!HASH.test(r.manifestSha256??'')||(r.buildRun===plan.buildRun&&r.buildSource===plan.buildSource))throw Error('Invalid explicit cross-build rebind provenance');}
 for(const item of plan.packages){
  if(!LABEL.test(item.base??'')||!SHA.test(item.recipeCommit??'')||!/^https:\/\/(?:github\.com\/CachyOS\/[A-Za-z0-9_.-]+|gitlab\.archlinux\.org\/archlinux\/packaging\/packages\/[A-Za-z0-9_.+%-]+(?:\.git)?)$/.test(item.recipeRepository??'')||!Array.isArray(item.sources)||item.sources.length>100||!Array.isArray(item.packages)||item.packages.length<1||!item.packages.every(name=>LABEL.test(name))||!/^\d[^\s/\\]{0,100}$/.test(item.version??''))throw Error('Invalid fixed recipe identity');
  const key=item.base+'/'+item.version;if(identities.has(key))throw Error('Duplicate source group');identities.add(key);
  for(const name of[item.recipeSubdirectory??'',...(item.recipeArchivePaths??[])])if(name.startsWith('/')||name.includes('\\')||name.split('/').some(part=>part==='..'||part==='.')||/[^a-zA-Z0-9+_.\/-]/.test(name))throw Error('Unsafe recipe path');
  for(const source of item.sources){if(typeof source.source!=='string'||source.source.length<1||source.source.length>2048||/[\r\n\0]/.test(source.source)||!source.checksums||typeof source.checksums!=='object')throw Error('Invalid source declaration');if(source.fallbackUrls!==undefined&&(!Array.isArray(source.fallbackUrls)||source.fallbackUrls.length>3||source.fallbackUrls.some(url=>typeof url!=='string'||!url.startsWith('https://')||/[\r\n\0]/.test(url))))throw Error('Invalid fixed source fallback');if(source.resolvedGitlink){const r=source.resolvedGitlink;if(!SHA.test(r.parentCommit??'')||!SHA.test(r.commit??'')||typeof r.parentSource!=='string'||!r.path||/[^A-Za-z0-9._/-]/.test(r.path)||r.path.startsWith('/')||r.path.split('/').some(part=>part==='..'||part==='.'))throw Error('Invalid pinned submodule source proof');parseVcsSource(r.parentSource);}}
 }
 return plan;
}
export async function hashFile(file,algorithm='sha256'){
 const hash=crypto.createHash(algorithm);let bytes=0;
 for await(const chunk of fs.createReadStream(file)){bytes+=chunk.length;if(bytes>MAX_FILE*2)throw Error('Source asset exceeds bound');hash.update(chunk);}
 return hash.digest('hex');
}
export async function checkSourceFile(file,checksums){
 const names={b2sums:'blake2b512',sha256sums:'sha256',sha512sums:'sha512',sha1sums:'sha1',md5sums:'md5'};
 const verified=[];
 for(const[name,algorithm]of Object.entries(names)){
  const expected=checksums[name];if(expected===undefined||expected===null||expected==='SKIP')continue;
  if(!/^[a-f0-9]+$/.test(expected)||await hashFile(file,algorithm)!==expected)throw Error('Declared source checksum mismatch');
  verified.push(name);
 }
 return verified;
}
export function validateSourceMapping(plan,packages){
 for(const item of plan.packages)for(const name of item.packages){
  const observed=packages.find(record=>record.name===name);
  if(!observed||observed.version!==item.version||observed.base!==item.base)throw Error('Planned source group does not match actual installed package: '+name);
 }
}
export function parseVcsSource(source){
 const split=source.replace(/\?signed(?=#|$)/g,'').split('#');if(split.length!==2)throw Error('Floating VCS source has no exact tag/commit');
 const url=split[0].replace(/^git\+/,'');const selection=split[1].match(/^(tag|commit)=([A-Za-z0-9._+/-]+)$/);
 if(!selection)throw Error('Floating/unsupported VCS selection');if(!url.startsWith('https://'))throw Error('VCS source requires HTTPS');
 return{url,kind:selection[1],ref:selection[2],selection:split[1]};
}
export function recipeLocalMember(declaration,subdirectory,checksums){
 if(declaration.includes('\\')||declaration.split('/').some(part=>part==='..'||part==='.'))throw Error('Unsafe local recipe source');
 if(declaration.startsWith('/')){
  if(!/^\/[A-Za-z0-9_.+-]+$/.test(declaration)||!['sha256sums','sha512sums','b2sums'].some(key=>/^[a-f0-9]{64,128}$/.test(checksums[key]??'')))throw Error('Unsafe or unhashed absolute-looking recipe source');
  declaration=declaration.slice(1);
 }
 return(subdirectory?subdirectory+'/':'')+declaration;
}
async function command(program,args,options={}){
 return execute(program,args,{maxBuffer:16*1024*1024,timeout:180000,env:{...process.env,GIT_TERMINAL_PROMPT:'0',GIT_CONFIG_NOSYSTEM:'1'},...options});
}
async function git(repo,args){return command('git',['-c','credential.helper=','-c','core.hooksPath='+path.join(repo,'empty-hooks'),'-c','protocol.file.allow=never','-c','protocol.ext.allow=never','-C',repo,...args]);}
async function fetchRecipe(repo,url,commit){
 await fsp.mkdir(repo);await command('git',['init','--quiet',repo]);
 await git(repo,['fetch','--quiet','--depth','1',url,commit]);
 const actual=(await git(repo,['rev-parse','FETCH_HEAD^{commit}'])).stdout.trim();if(actual!==commit)throw Error('Fetched recipe commit differs');
}
async function download(url,file){
 const address=new URL(url.replace(/^http:/,'https:'));
 if(address.protocol!=='https:'||address.username||address.password)throw Error('Requires credential-free HTTPS source');
 const response=await fetch(address,{signal:AbortSignal.timeout(180000)});
 if(!response.ok||!response.body)throw Error('Source HTTP '+response.status);
 const descriptor=await fsp.open(file,'wx');let bytes=0;
 try{for await(const chunk of response.body){bytes+=chunk.length;if(bytes>MAX_FILE)throw Error('Source file exceeds 1GiB bound');await descriptor.write(chunk);}}finally{await descriptor.close();}
 return{transportUrl:address.href,bytes};
}
async function retainVcs(source,file,scratch){
 const{url,kind,ref:sourceRef,selection}=parseVcsSource(source);
 const repo=path.join(scratch,'upstream');await fsp.mkdir(repo);await command('git',['init','--quiet',repo]);
 const ref=kind==='tag'?'refs/tags/'+sourceRef:sourceRef;
 await git(repo,['fetch','--quiet','--depth','1',url,ref]);
 const commit=(await git(repo,['rev-parse','FETCH_HEAD^{commit}'])).stdout.trim();
 if(!SHA.test(commit)||(kind==='commit'&&commit!==sourceRef))throw Error('VCS commit mismatch');
 const tree=(await git(repo,['ls-tree','-r',commit])).stdout;
 await git(repo,['archive','--format=tar.gz','--prefix=upstream/','--output',file,commit]);
 if((await fsp.stat(file)).size>MAX_FILE)throw Error('VCS archive exceeds 1GiB bound');
 return{repository:url,selection,commit,gitlinks:tree.split('\n').filter(line=>line.startsWith('160000 ')).map(line=>line.split('\t')[1]),declaredVcsChecksumVerification:'not-asserted; exact resolved commit and retained archive hash recorded'};
}
async function verifyGitlink(proof,scratch){
 const parent=parseVcsSource(proof.parentSource);const repo=path.join(scratch,'gitlink-parent');await fetchRecipe(repo,parent.url,proof.parentCommit);
 const line=(await git(repo,['ls-tree',proof.parentCommit,'--',proof.path])).stdout.trim();
 if(line!==`160000 commit ${proof.commit}\t${proof.path}`)throw Error('Pinned source gitlink differs from actual parent tree');
 return{...proof,parentRepository:parent.url,verification:'Exact retained parent source commit gitlink matched before fetching child source.'};
}
export async function collectSystemSources(project,plan,collectionRun,options={}){
 validateSourcePlan(plan);
 if(!Number.isSafeInteger(collectionRun)||collectionRun<=0)throw Error('A positive collection run is required');
 const build=path.join(project,'build/system-source-retention');const output=path.join(project,'out/system-sources');
 if(fs.existsSync(build)||fs.existsSync(output))throw Error('Requires fresh source-retention directories');
 await fsp.mkdir(build,{recursive:true});await fsp.mkdir(output,{recursive:true});
 const observedInventory=path.join(project,'reports/source-build-evidence/build/reports/iso-packages.txt');
 if(await hashFile(observedInventory)!==plan.inventorySha256)throw Error('Retained actual image inventory differs from plan');
 const parseFields=text=>{const fields={};let key;for(const line of text.split(/\r?\n/)){if(/^%[A-Z0-9_]+%$/.test(line)){key=line.slice(1,-1);fields[key]=[];}else if(line&&key)fields[key].push(line);}return fields;};
 const repoRecords=[];const includedMetadata=[];await fsp.mkdir(path.join(build,'actual-repository-metadata'));
 const evidence=await repositoryEvidence(path.join(project,'reports/source-build-evidence/build/reports'),plan.buildSource,plan.inventorySha256);
 for(const {repository,file} of evidence.databases){
  const listing=(await command('tar',['-tf',file])).stdout.trim().split(/\r?\n/);
  if(listing.some(name=>name.startsWith('/')||name.split('/').includes('..')||(!name.endsWith('/')&&!name.endsWith('/desc'))))throw Error('Unexpected actual repository metadata layout');
  const text=(await command('tar',['-xOf',file],{maxBuffer:128*1024*1024})).stdout;
  for(const block of text.split(/(?=^%FILENAME%$)/m).filter(Boolean)){const fields=parseFields(block);if(fields.NAME?.length===1&&fields.VERSION?.length===1)repoRecords.push({repository,fields});}
  const relative='actual-repository-metadata/'+repository+'.db';await fsp.copyFile(file,path.join(build,relative),fs.constants.COPYFILE_EXCL);includedMetadata.push(relative);
 }
 for(const {file,name} of evidence.extraFiles){const relative='actual-repository-metadata/'+name;await fsp.copyFile(file,path.join(build,relative),fs.constants.COPYFILE_EXCL);includedMetadata.push(relative);}
 const packages=(await fsp.readFile(observedInventory,'utf8')).trim().split(/\r?\n/).map(line=>{const[name,version]=line.split(' ');const record=repoRecords.find(r=>r.fields.NAME[0]===name&&r.fields.VERSION[0]===version);return{name,version,...(record?{repository:record.repository,base:record.fields.BASE?.[0]??name,licenses:record.fields.LICENSE??[],upstream:record.fields.URL??[],binarySha256:record.fields.SHA256SUM?.[0]}:{status:'custom-or-unmatched-actual-repository-record'})};});
 const inventory={buildSource:plan.buildSource,buildRun:plan.buildRun,inventorySha256:plan.inventorySha256,repositoryEvidence:evidence.provenance,packages};
 validateSourceMapping(plan,packages);
 const epoch=(await command('git',['-C',project,'show','-s','--format=%ct',plan.buildSource])).stdout.trim();if(!/^\d+$/.test(epoch))throw Error('Missing fixed source epoch');
 const records=[];const unresolved=[];let index=0;
 async function worker(){while(index<plan.packages.length){const item=plan.packages[index++];
  const folder=path.join(build,label(item.base+'-'+item.version));await fsp.mkdir(folder);
  const record={base:item.base,version:item.version,packages:item.packages,packageLicenses:item.packageLicenses,recipeRepository:item.recipeRepository,recipeCommit:item.recipeCommit,sources:[]};
  try{
   const repo=path.join(folder,'recipe-git');await fetchRecipe(repo,item.recipeRepository,item.recipeCommit);
   if(options.priorRecipeArchives)record.recipeArchive=options.priorRecipeArchives[item.base+'/'+item.version];
   else{const recipeFile=path.join(folder,'recipe.tar.gz');await git(repo,['archive','--format=tar.gz','--prefix=recipe/','--output',recipeFile,item.recipeCommit,...(item.recipeArchivePaths??[])]);record.recipeArchive={file:path.relative(build,recipeFile).replaceAll('\\','/'),sha256:await hashFile(recipeFile),bytes:(await fsp.stat(recipeFile)).size};}
   const recipePath=(item.recipeSubdirectory?item.recipeSubdirectory+'/':'')+'PKGBUILD';
   const pkgbuild=(await git(repo,['show',item.recipeCommit+':'+recipePath])).stdout;
   if(/cargo\s+(fetch|build|vendor)|go\s+(build|mod)|npm\s|yarn\s/.test(pkgbuild))unresolved.push({base:item.base,version:item.version,reason:'Static language/dependency closure needs component review; recipe was not executed and no completeness claim is made.'});
   for(const[sourceIndex,entry]of item.sources.entries()){
    const sourceRecord={declaration:entry.source,checksums:entry.checksums,...(entry.declarationOrigin?{declarationOrigin:entry.declarationOrigin}:{})};record.sources.push(sourceRecord);
    try{
     const declaration=entry.source.includes('::')?entry.source.slice(entry.source.indexOf('::')+2):entry.source;
     const name='source-'+String(sourceIndex).padStart(3,'0')+(declaration.startsWith('git+')?'.tar.gz':'-'+label(declaration.split('/').at(-1).split('?')[0]||'input'));
     const target=path.join(folder,name);
     if(declaration.startsWith('git+')){
      const temporary=path.join(folder,'vcs-'+sourceIndex);await fsp.mkdir(temporary);
      let selected=declaration;if(entry.resolvedGitlink){sourceRecord.resolvedGitlink=await verifyGitlink(entry.resolvedGitlink,temporary);if(declaration.includes('#'))throw Error('Pinned submodule input must preserve its original unselected source declaration');selected=declaration+'#commit='+entry.resolvedGitlink.commit;}
      const vcs=await retainVcs(selected,target,temporary);Object.assign(sourceRecord,vcs);
      if(vcs.gitlinks.length)unresolved.push({base:item.base,version:item.version,source:entry.source,reason:'Retained VCS tree contains submodule gitlinks; corresponding nested source closure needs review.',gitlinks:vcs.gitlinks});
     }else if(/^https?:\/\//.test(declaration)){
      let failure;const attempts=[];
      for(const[attempt,url]of[declaration,...(entry.fallbackUrls??[])].entries()){
       try{if(attempt>0&&!['sha256sums','sha512sums','b2sums'].some(key=>/^[a-f0-9]{64,128}$/.test(entry.checksums[key]??'')))throw Error('Fixed mirror requires a declared strong source checksum');const temporary=target+'.attempt-'+attempt;const fetched=await download(url,temporary);const verified=await checkSourceFile(temporary,entry.checksums);await fsp.copyFile(temporary,target,fs.constants.COPYFILE_EXCL);Object.assign(sourceRecord,fetched,{verifiedChecksums:verified});failure=undefined;break;}catch(error){failure=error;attempts.push({url,reason:String(error.message)});}
      }
      if(failure)throw failure;if(attempts.length)sourceRecord.priorFailedTransports=attempts;
      if(sourceRecord.verifiedChecksums.length===0&&!/\.(?:asc|sig|sign)$/.test(declaration))unresolved.push({base:item.base,version:item.version,source:entry.source,reason:'Observed HTTPS source bytes retained, but no precommitted expected source checksum was available for this conditional input; matching binary input remains unverified.'});
     }else{
      const member=recipeLocalMember(declaration,item.recipeSubdirectory,entry.checksums);
      // Preserve binary recipe-local inputs without text decoding.
      const raw=await execute('git',['-C',repo,'show',item.recipeCommit+':'+member],{encoding:'buffer',maxBuffer:MAX_FILE,timeout:30000});
      await fsp.writeFile(target,raw.stdout,{flag:'wx'});sourceRecord.verifiedChecksums=await checkSourceFile(target,entry.checksums);sourceRecord.recipeMember=member;
     }
     Object.assign(sourceRecord,{status:'retained',file:path.relative(build,target).replaceAll('\\','/'),bytes:(await fsp.stat(target)).size,sha256:await hashFile(target)});
    }catch(error){sourceRecord.status='unresolved';sourceRecord.reason=String(error.message).slice(0,1500);unresolved.push({base:item.base,version:item.version,source:entry.source,reason:sourceRecord.reason});}
   }
   if(item.base.startsWith('linux-cachyos'))unresolved.push({base:item.base,version:item.version,reason:'Default and literal conditional NVIDIA-open/ZFS source inputs retained where downloads succeeded. Official script.sh changes build options; generated conditional checksums, PGO inputs and floating r8125 VCS revision were not recorded by default .SRCINFO, so exact split-module closure is not certified.'});
   if(item.base==='linux-firmware')unresolved.push({base:item.base,version:item.version,reason:'Firmware source/preferred-form obligations vary per WHENCE component; an aggregate license array does not establish corresponding source for each firmware binary.'});
  }catch(error){record.recipeStatus='unresolved';record.reason=String(error.message).slice(0,1500);unresolved.push({base:item.base,version:item.version,reason:record.reason});}
  records.push(record);await fsp.writeFile(path.join(folder,options.recordName??'RECORD.json'),JSON.stringify(record,null,2)+'\n');
  console.log(`Source record ${records.length}/${plan.packages.length}: ${item.base} ${item.version}; retained ${record.sources.filter(source=>source.status==='retained').length}/${record.sources.length} declared inputs.`);
 }}
 await Promise.all(Array.from({length:4},worker));
 const included=options.includeRepositoryMetadata===false?[]:[...includedMetadata];
 for(const record of records){if(record.recipeArchive&&options.includeRecipeArchives!==false)included.push(record.recipeArchive.file);for(const source of record.sources)if(source.status==='retained')included.push(source.file);included.push(label(record.base+'-'+record.version)+'/'+(options.recordName??'RECORD.json'));}
 const assets=[];let group=[];let size=0;let number=1;
 async function bundle(){if(!group.length)return;const list=path.join(build,'bundle-list-'+number);await fsp.writeFile(list,group.map(file=>file+'\0').join(''));
  const name=(options.bundlePrefix??'source-system-bundle-')+String(number++).padStart(2,'0')+'.tar.gz';const target=path.join(output,name);
  await command('tar',['--sort=name','--mtime=@'+epoch,'--owner=0','--group=0','--numeric-owner','-czf',target,'-C',build,'--null','-T',list],{timeout:300000});
  const bytes=(await fsp.stat(target)).size;if(bytes>=2*1024**3)throw Error('Source bundle exceeds GitHub bound');
  assets.push({name,bytes,sha256:await hashFile(target)});group=[];size=0;
 }
 for(const file of included.sort()){const bytes=(await fsp.stat(path.join(build,file))).size;if(size+bytes>MAX_BUNDLE)await bundle();group.push(file);size+=bytes;}await bundle();
 const indexName='source-system-package-mapping.json';await fsp.writeFile(path.join(output,indexName),JSON.stringify({inventory,plan,records},null,2)+'\n');assets.push({name:indexName,bytes:(await fsp.stat(path.join(output,indexName))).size,sha256:await hashFile(path.join(output,indexName))});
 const manifest={schemaVersion:1,buildSource:plan.buildSource,buildRun:plan.buildRun,collectionRun,inventorySha256:plan.inventorySha256,completeCorrespondingSourceAudit:false,scope:plan.scope,records,assets,unresolved};
 await fsp.writeFile(path.join(output,'SYSTEM-SOURCES.json'),JSON.stringify(manifest,null,2)+'\n');return manifest;
}
export async function supplementSystemSources(project,plan,collectionRun){
 validateSourcePlan(plan);if(!Number.isSafeInteger(plan.reuseCollectionRun)||plan.reuseCollectionRun<=0)throw Error('Requires explicit previous source collection');
 const priorRoot=path.join(project,'reports/source-prior');const priorPath=path.join(priorRoot,'SYSTEM-SOURCES.json');
 const prior=JSON.parse(await fsp.readFile(priorPath,'utf8'));
 if(prior.schemaVersion!==1||prior.collectionRun!==plan.reuseCollectionRun||prior.buildSource!==plan.buildSource||prior.buildRun!==plan.buildRun||prior.inventorySha256!==plan.inventorySha256||prior.completeCorrespondingSourceAudit!==false||!Array.isArray(prior.assets)||!Array.isArray(prior.records)||!Array.isArray(prior.unresolved))throw Error('Previous source collection provenance differs');
 const names=new Set(['SYSTEM-SOURCES.json']);let bytes=0;
 for(const asset of prior.assets){
  if(!/^source-system-[a-z0-9._-]+\.(?:tar\.gz|tar\.xz|tar\.zst|json|txt|asc)$/.test(asset.name??'')||names.has(asset.name)||!HASH.test(asset.sha256??'')||!Number.isSafeInteger(asset.bytes)||asset.bytes<=0||asset.bytes>=2*1024**3)throw Error('Invalid previous source asset');
  names.add(asset.name);bytes+=asset.bytes;if(bytes>32*1024**3)throw Error('Previous sources exceed bound');const file=path.join(priorRoot,asset.name);const status=await fsp.lstat(file);
  if(!status.isFile()||status.isSymbolicLink()||status.size!==asset.bytes||await hashFile(file)!==asset.sha256)throw Error('Previous source asset hash differs');
 }
 if((await fsp.readdir(priorRoot)).some(name=>!names.has(name)))throw Error('Unexpected previous source file');
 const pending=[];const archives={};
 for(const item of plan.packages){
  const record=prior.records.find(value=>value.base===item.base&&value.version===item.version);
  if(!record||record.recipeCommit!==item.recipeCommit||record.recipeRepository!==item.recipeRepository||!record.recipeArchive||!Array.isArray(record.sources)||record.sources.length!==item.sources.length||!item.sources.every(source=>record.sources.some(value=>value.declaration===source.source)))throw Error('Previous source group differs from fixed plan');
  archives[item.base+'/'+item.version]=record.recipeArchive;
  const sources=item.sources.filter(entry=>{
   if(record.sources.find(source=>source.declaration===entry.source)?.status!=='unresolved')return false;
   const declaration=entry.source.includes('::')?entry.source.slice(entry.source.indexOf('::')+2):entry.source;
   try{if(declaration.startsWith('git+')){if(entry.resolvedGitlink){const parent=record.sources.find(source=>source.declaration===entry.resolvedGitlink.parentSource);if(parent?.status!=='retained'||parent.commit!==entry.resolvedGitlink.parentCommit||!parent.gitlinks?.includes(entry.resolvedGitlink.path))throw Error('Pinned submodule parent differs from previous retained tree');return true;}parseVcsSource(declaration);return true;}if(/^https?:\/\//.test(declaration))return Boolean(entry.fallbackUrls?.length);recipeLocalMember(declaration,item.recipeSubdirectory,entry.checksums);return true;}catch{return false;}
  });
  if(sources.length)pending.push({...item,sources});
 }
 if(!pending.length)throw Error('No safely repairable source inputs selected');
 const supplement=await collectSystemSources(project,{...plan,reuseCollectionRun:undefined,packages:pending},collectionRun,{priorRecipeArchives:archives,includeRecipeArchives:false,includeRepositoryMetadata:false,recordName:'RECORD-SUPPLEMENT.json',bundlePrefix:'source-system-supplement-'});
 const output=path.join(project,'out/system-sources');const indexPath=path.join(output,'source-system-package-mapping.json');const freshIndex=JSON.parse(await fsp.readFile(indexPath,'utf8'));validateSourceMapping(plan,freshIndex.inventory.packages);
 const resolved=new Set();const records=structuredClone(prior.records);
 for(const extra of supplement.records){const record=records.find(value=>value.base===extra.base&&value.version===extra.version);for(const source of extra.sources){const index=record.sources.findIndex(value=>value.declaration===source.declaration);if(source.status==='retained'){resolved.add(record.base+'\n'+record.version+'\n'+source.declaration);record.sources[index]=source;}}}
 const closedGitlinks=new Set();
 for(const record of records)for(const source of record.sources){if(!source.gitlinks?.length)continue;const covered=record.sources.filter(child=>child.status==='retained'&&child.resolvedGitlink?.parentSource===source.declaration&&child.resolvedGitlink.parentCommit===source.commit);if(source.gitlinks.every(member=>covered.some(child=>child.resolvedGitlink.path===member))){source.retainedGitlinkSources=covered.map(child=>({path:child.resolvedGitlink.path,commit:child.commit,file:child.file,sha256:child.sha256}));closedGitlinks.add(record.base+'\n'+record.version+'\n'+source.declaration);}}
 const unresolved=[...prior.unresolved.filter(item=>!resolved.has(item.base+'\n'+item.version+'\n'+item.source)&&!(String(item.reason).startsWith('Retained VCS tree contains submodule gitlinks')&&closedGitlinks.has(item.base+'\n'+item.version+'\n'+item.source))),...supplement.unresolved];
 const unique=[...new Map(unresolved.map(item=>[JSON.stringify(item),item])).values()];
 const assets=[];
 for(const asset of prior.assets){if(asset.name==='source-system-package-mapping.json')continue;await fsp.copyFile(path.join(priorRoot,asset.name),path.join(output,asset.name),fs.constants.COPYFILE_EXCL);assets.push(asset);}
 for(const asset of supplement.assets)if(asset.name!=='source-system-package-mapping.json')assets.push(asset);
 const reuse={collectionRun:prior.collectionRun,manifestSha256:await hashFile(priorPath),resolvedInputCount:resolved.size,originalArchiveBytesPreserved:true};
 await fsp.writeFile(indexPath,JSON.stringify({inventory:freshIndex.inventory,plan,records,sourceReuse:reuse},null,2)+'\n');assets.push({name:'source-system-package-mapping.json',bytes:(await fsp.stat(indexPath)).size,sha256:await hashFile(indexPath)});
 const manifest={schemaVersion:1,buildSource:plan.buildSource,buildRun:plan.buildRun,collectionRun,inventorySha256:plan.inventorySha256,completeCorrespondingSourceAudit:false,scope:plan.scope,sourceReuse:reuse,records,assets,unresolved:unique};
 await fsp.writeFile(path.join(output,'SYSTEM-SOURCES.json'),JSON.stringify(manifest,null,2)+'\n');return manifest;
}
if(process.argv[1]&&import.meta.url===pathToFileURL(path.resolve(process.argv[1])).href){
 async function main(){
 const project=path.resolve(import.meta.dirname,'..');const plan=validateSourcePlan(JSON.parse(await fsp.readFile(path.join(project,'config/source-retention-plan.json'),'utf8')));
 if(process.argv.includes('--check-plan'))console.log(`Validated ${plan.packages.length} fixed source recipe groups without downloading or executing them.`);
 else{const collect=plan.rebindFrom?(await import('./rebind-system-sources.mjs')).rebindSystemSources:plan.reuseCollectionRun?supplementSystemSources:collectSystemSources;const manifest=await collect(project,plan,Number(process.env.GITHUB_RUN_ID));console.log(JSON.stringify({assets:manifest.assets.length,records:manifest.records.length,unresolved:manifest.unresolved.length,completeCorrespondingSourceAudit:false}));}
 }
 // Finish evaluating this module before the rebind helper imports its shared
 // functions. Awaiting that import at top level would form an ESM wait cycle.
 main().catch(error=>{console.error(error);process.exitCode=1;});
}
