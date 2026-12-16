import {lstat,readFile} from 'node:fs/promises';
import {createHash} from 'node:crypto';
import path from 'node:path';

const order=['cachyos','core','extra','multilib','shoal-local'];
async function bytes(file,maximum){
  const stat=await lstat(file);
  if(!stat.isFile()||stat.isSymbolicLink()||stat.nlink!==1||stat.size<1||stat.size>maximum)throw Error('Unsafe repository evidence file');
  return readFile(file);
}

export async function repositoryEvidence(reports,source,inventorySha256){
  const root=path.join(reports,'image-repository-databases'),manifestPath=path.join(root,'manifest.json');
  try{const info=await lstat(root);if(!info.isDirectory()||info.isSymbolicLink())throw Error('Unsafe repository evidence directory');}catch(error){
    if(error.code!=='ENOENT')throw error;
    return {databases:['cachyos','core','extra'].map(repository=>({repository,file:path.join(reports,'repository-databases',repository+'.db')})),
      extraFiles:[],provenance:{kind:'legacy-builder-host-snapshot',scope:'Exact-version matches only; this is not a retained target transaction snapshot'}};
  }
  const raw=await bytes(manifestPath,65536);
  const manifest=JSON.parse(raw);
  if(manifest.schemaVersion!==1||manifest.kind!=='actual-image-transaction-before-cleanup'||manifest.sourceCommit!==source||
     manifest.inventorySha256!==inventorySha256||manifest.completeCorrespondingSourceAudit!==false||
     JSON.stringify(manifest.repositoryOrder)!==JSON.stringify(order)||!Array.isArray(manifest.files)||manifest.files.length>10)
    throw Error('Repository evidence selects a different image or contract');
  const files=new Map();let total=0;
  for(const item of manifest.files){
    if(!item||!order.some(name=>item.file===name+'.db'||item.file===name+'.db.sig')||files.has(item.file)||
       !Number.isSafeInteger(item.bytes)||item.bytes<1||item.bytes>(item.file.endsWith('.sig')?65536:128*1024**2)||
       !/^[a-f0-9]{64}$/.test(item.sha256??''))throw Error('Invalid repository evidence identity');
    total+=item.bytes;if(total>512*1024**2)throw Error('Repository evidence exceeds bound');
    const file=path.join(root,item.file),data=await bytes(file,item.bytes);
    if(data.length!==item.bytes||createHash('sha256').update(data).digest('hex')!==item.sha256)throw Error('Repository evidence bytes differ');
    files.set(item.file,file);
  }
  if(order.some(name=>!files.has(name+'.db')))throw Error('Missing image repository');
  return {databases:order.map(repository=>({repository,file:files.get(repository+'.db')})),
    extraFiles:[{file:manifestPath,name:'image-repository-manifest.json'},
      ...[...files].filter(([name])=>name.endsWith('.sig')).map(([name,file])=>({file,name}))],
    provenance:{kind:manifest.kind,sourceCommit:source,inventorySha256,repositoryOrder:order,
      manifestSha256:createHash('sha256').update(raw).digest('hex')}};
}
