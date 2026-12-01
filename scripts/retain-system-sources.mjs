// Retain data from fixed upstream source declarations. Never evaluates PKGBUILDs.
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import path from 'node:path';
import crypto from 'node:crypto';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {pathToFileURL} from 'node:url';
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
 for(const item of plan.packages){
  if(!LABEL.test(item.base??'')||!SHA.test(item.recipeCommit??'')||!/^https:\/\/(?:github\.com\/CachyOS\/[A-Za-z0-9_.-]+|gitlab\.archlinux\.org\/archlinux\/packaging\/packages\/[A-Za-z0-9_.+%-]+(?:\.git)?)$/.test(item.recipeRepository??'')||!Array.isArray(item.sources)||item.sources.length>100||!Array.isArray(item.packages)||item.packages.length<1||!item.packages.every(name=>LABEL.test(name))||!/^\d[^\s/\\]{0,100}$/.test(item.version??''))throw Error('Invalid fixed recipe identity');
  const key=item.base+'/'+item.version;if(identities.has(key))throw Error('Duplicate source group');identities.add(key);
  for(const name of[item.recipeSubdirectory??'',...(item.recipeArchivePaths??[])])if(name.startsWith('/')||name.includes('\\')||name.split('/').some(part=>part==='..'||part==='.')||/[^a-zA-Z0-9+_.\/-]/.test(name))throw Error('Unsafe recipe path');
  for(const source of item.sources){if(typeof source.source!=='string'||source.source.length>2048||/[\r\n\0]/.test(source.source)||!source.checksums||typeof source.checksums!=='object')throw Error('Invalid source declaration');}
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
 const split=source.split('#');if(split.length!==2)throw Error('Floating VCS source has no exact tag/commit');
 const url=split[0].replace(/^git\+/,'').replace(/\?signed$/,'');
 const selection=split[1].match(/^(tag|commit)=([A-Za-z0-9._+/-]+)$/);if(!selection)throw Error('Floating/unsupported VCS selection');
 if(!url.startsWith('https://'))throw Error('VCS source requires HTTPS');
 const repo=path.join(scratch,'upstream');await fsp.mkdir(repo);await command('git',['init','--quiet',repo]);
 const ref=selection[1]==='tag'?'refs/tags/'+selection[2]:selection[2];
 await git(repo,['fetch','--quiet','--depth','1',url,ref]);
 const commit=(await git(repo,['rev-parse','FETCH_HEAD^{commit}'])).stdout.trim();
 if(!SHA.test(commit)||(selection[1]==='commit'&&commit!==selection[2]))throw Error('VCS commit mismatch');
 const tree=(await git(repo,['ls-tree','-r',commit])).stdout;
 await git(repo,['archive','--format=tar.gz','--prefix=upstream/','--output',file,commit]);
 if((await fsp.stat(file)).size>MAX_FILE)throw Error('VCS archive exceeds 1GiB bound');
 return{repository:url,selection:split[1],commit,gitlinks:tree.split('\n').filter(line=>line.startsWith('160000 ')).map(line=>line.split('\t')[1]),declaredVcsChecksumVerification:'not-asserted; exact resolved commit and retained archive hash recorded'};
}
export async function collectSystemSources(project,plan,collectionRun){
 validateSourcePlan(plan);
 if(!Number.isSafeInteger(collectionRun)||collectionRun<=0)throw Error('A positive collection run is required');
 const build=path.join(project,'build/system-source-retention');const output=path.join(project,'out/system-sources');
 if(fs.existsSync(build)||fs.existsSync(output))throw Error('Requires fresh source-retention directories');
 await fsp.mkdir(build,{recursive:true});await fsp.mkdir(output,{recursive:true});
 const observedInventory=path.join(project,'reports/source-build-evidence/build/reports/iso-packages.txt');
 if(await hashFile(observedInventory)!==plan.inventorySha256)throw Error('Retained actual image inventory differs from plan');
 const parseFields=text=>{const fields={};let key;for(const line of text.split(/\r?\n/)){if(/^%[A-Z0-9_]+%$/.test(line)){key=line.slice(1,-1);fields[key]=[];}else if(line&&key)fields[key].push(line);}return fields;};
 const repoRecords=[];const includedMetadata=[];await fsp.mkdir(path.join(build,'actual-repository-metadata'));
 for(const repository of['cachyos','core','extra']){
  const file=path.join(project,'reports/source-build-evidence/build/reports/repository-databases',repository+'.db');
  const listing=(await command('tar',['-tf',file])).stdout.trim().split(/\r?\n/);
  if(listing.some(name=>name.startsWith('/')||name.split('/').includes('..')||(!name.endsWith('/')&&!name.endsWith('/desc'))))throw Error('Unexpected actual repository metadata layout');
  const text=(await command('tar',['-xOf',file],{maxBuffer:128*1024*1024})).stdout;
  for(const block of text.split(/(?=^%FILENAME%$)/m).filter(Boolean)){const fields=parseFields(block);if(fields.NAME?.length===1&&fields.VERSION?.length===1)repoRecords.push({repository,fields});}
  const relative='actual-repository-metadata/'+repository+'.db';await fsp.copyFile(file,path.join(build,relative),fs.constants.COPYFILE_EXCL);includedMetadata.push(relative);
 }
 const packages=(await fsp.readFile(observedInventory,'utf8')).trim().split(/\r?\n/).map(line=>{const[name,version]=line.split(' ');const record=repoRecords.find(r=>r.fields.NAME[0]===name&&r.fields.VERSION[0]===version);return{name,version,...(record?{repository:record.repository,base:record.fields.BASE?.[0]??name,licenses:record.fields.LICENSE??[],upstream:record.fields.URL??[],binarySha256:record.fields.SHA256SUM?.[0]}:{status:'custom-or-unmatched-actual-repository-record'})};});
 const inventory={buildSource:plan.buildSource,buildRun:plan.buildRun,inventorySha256:plan.inventorySha256,packages};
 validateSourceMapping(plan,packages);
 const epoch=(await command('git',['-C',project,'show','-s','--format=%ct',plan.buildSource])).stdout.trim();if(!/^\d+$/.test(epoch))throw Error('Missing fixed source epoch');
 const records=[];const unresolved=[];let index=0;
 async function worker(){while(index<plan.packages.length){const item=plan.packages[index++];
  const folder=path.join(build,label(item.base+'-'+item.version));await fsp.mkdir(folder);
  const record={base:item.base,version:item.version,packages:item.packages,packageLicenses:item.packageLicenses,recipeRepository:item.recipeRepository,recipeCommit:item.recipeCommit,sources:[]};
  try{
   const repo=path.join(folder,'recipe-git');await fetchRecipe(repo,item.recipeRepository,item.recipeCommit);
   const recipeFile=path.join(folder,'recipe.tar.gz');
   await git(repo,['archive','--format=tar.gz','--prefix=recipe/','--output',recipeFile,item.recipeCommit,...(item.recipeArchivePaths??[])]);
   record.recipeArchive={file:path.relative(build,recipeFile).replaceAll('\\','/'),sha256:await hashFile(recipeFile),bytes:(await fsp.stat(recipeFile)).size};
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
      const vcs=await retainVcs(declaration,target,temporary);Object.assign(sourceRecord,vcs);
      if(vcs.gitlinks.length)unresolved.push({base:item.base,version:item.version,source:entry.source,reason:'Retained VCS tree contains submodule gitlinks; corresponding nested source closure needs review.',gitlinks:vcs.gitlinks});
     }else if(/^https?:\/\//.test(declaration)){
      Object.assign(sourceRecord,await download(declaration,target));sourceRecord.verifiedChecksums=await checkSourceFile(target,entry.checksums);
      if(sourceRecord.verifiedChecksums.length===0&&!/\.(?:asc|sig|sign)$/.test(declaration))unresolved.push({base:item.base,version:item.version,source:entry.source,reason:'Observed HTTPS source bytes retained, but no precommitted expected source checksum was available for this conditional input; matching binary input remains unverified.'});
     }else{
      if(declaration.startsWith('/')||declaration.includes('\\')||declaration.split('/').includes('..'))throw Error('Unsafe local recipe source');
      const member=(item.recipeSubdirectory?item.recipeSubdirectory+'/':'')+declaration;
      // Preserve binary recipe-local inputs without text decoding.
      const raw=await execute('git',['-C',repo,'show',item.recipeCommit+':'+member],{encoding:'buffer',maxBuffer:MAX_FILE,timeout:30000});
      await fsp.writeFile(target,raw.stdout,{flag:'wx'});sourceRecord.verifiedChecksums=await checkSourceFile(target,entry.checksums);
     }
     Object.assign(sourceRecord,{status:'retained',file:path.relative(build,target).replaceAll('\\','/'),bytes:(await fsp.stat(target)).size,sha256:await hashFile(target)});
    }catch(error){sourceRecord.status='unresolved';sourceRecord.reason=String(error.message).slice(0,1500);unresolved.push({base:item.base,version:item.version,source:entry.source,reason:sourceRecord.reason});}
   }
   if(item.base.startsWith('linux-cachyos'))unresolved.push({base:item.base,version:item.version,reason:'Default and literal conditional NVIDIA-open/ZFS source inputs retained where downloads succeeded. Official script.sh changes build options; generated conditional checksums, PGO inputs and floating r8125 VCS revision were not recorded by default .SRCINFO, so exact split-module closure is not certified.'});
   if(item.base==='linux-firmware')unresolved.push({base:item.base,version:item.version,reason:'Firmware source/preferred-form obligations vary per WHENCE component; an aggregate license array does not establish corresponding source for each firmware binary.'});
  }catch(error){record.recipeStatus='unresolved';record.reason=String(error.message).slice(0,1500);unresolved.push({base:item.base,version:item.version,reason:record.reason});}
  records.push(record);await fsp.writeFile(path.join(folder,'RECORD.json'),JSON.stringify(record,null,2)+'\n');
  console.log(`Source record ${records.length}/${plan.packages.length}: ${item.base} ${item.version}; retained ${record.sources.filter(source=>source.status==='retained').length}/${record.sources.length} declared inputs.`);
 }}
 await Promise.all(Array.from({length:4},worker));
 const included=[...includedMetadata];
 for(const record of records){if(record.recipeArchive)included.push(record.recipeArchive.file);for(const source of record.sources)if(source.status==='retained')included.push(source.file);included.push(label(record.base+'-'+record.version)+'/RECORD.json');}
 const assets=[];let group=[];let size=0;let number=1;
 async function bundle(){if(!group.length)return;const list=path.join(build,'bundle-list-'+number);await fsp.writeFile(list,group.map(file=>file+'\0').join(''));
  const name='source-system-bundle-'+String(number++).padStart(2,'0')+'.tar.gz';const target=path.join(output,name);
  await command('tar',['--sort=name','--mtime=@'+epoch,'--owner=0','--group=0','--numeric-owner','-czf',target,'-C',build,'--null','-T',list],{timeout:300000});
  const bytes=(await fsp.stat(target)).size;if(bytes>=2*1024**3)throw Error('Source bundle exceeds GitHub bound');
  assets.push({name,bytes,sha256:await hashFile(target)});group=[];size=0;
 }
 for(const file of included.sort()){const bytes=(await fsp.stat(path.join(build,file))).size;if(size+bytes>MAX_BUNDLE)await bundle();group.push(file);size+=bytes;}await bundle();
 const indexName='source-system-package-mapping.json';await fsp.writeFile(path.join(output,indexName),JSON.stringify({inventory,plan,records},null,2)+'\n');assets.push({name:indexName,bytes:(await fsp.stat(path.join(output,indexName))).size,sha256:await hashFile(path.join(output,indexName))});
 const manifest={schemaVersion:1,buildSource:plan.buildSource,buildRun:plan.buildRun,collectionRun,inventorySha256:plan.inventorySha256,completeCorrespondingSourceAudit:false,scope:plan.scope,records,assets,unresolved};
 await fsp.writeFile(path.join(output,'SYSTEM-SOURCES.json'),JSON.stringify(manifest,null,2)+'\n');return manifest;
}
if(process.argv[1]&&import.meta.url===pathToFileURL(path.resolve(process.argv[1])).href){
 const project=path.resolve(import.meta.dirname,'..');const plan=validateSourcePlan(JSON.parse(await fsp.readFile(path.join(project,'config/source-retention-plan.json'),'utf8')));
 if(process.argv.includes('--check-plan'))console.log(`Validated ${plan.packages.length} fixed source recipe groups without downloading or executing them.`);
 else{const manifest=await collectSystemSources(project,plan,Number(process.env.GITHUB_RUN_ID));console.log(JSON.stringify({assets:manifest.assets.length,records:manifest.records.length,unresolved:manifest.unresolved.length,completeCorrespondingSourceAudit:false}));}
}
