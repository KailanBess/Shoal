import {createReadStream} from 'node:fs';
import {finished} from 'node:stream/promises';

export function validateReleaseIdentity(value,tag){
  if(!value||!Number.isSafeInteger(value.id)||value.id<=0||value.tag_name!==tag||value.prerelease!==true||typeof value.draft!=='boolean')
    throw Error('Release identity or development prerelease state differs');
  return value;
}

// A draft creation response is authoritative even while list/tag indexes lag.
// Retain its ID and use by-ID operations for the rest of the transaction.
export async function resolveRelease({tag,list,lookup,create,selectedId,lookupId}){
  if(selectedId!==undefined){
    if(!Number.isSafeInteger(selectedId)||selectedId<=0)throw Error('Invalid explicitly selected release ID');
    const selected=validateReleaseIdentity(await lookupId(selectedId),tag);
    if(selected.id!==selectedId)throw Error('Selected release ID differs from response');
    return selected;
  }
  const values=await list();
  if(!Array.isArray(values))throw Error('Invalid release listing');
  const matches=values.filter(value=>value.tag_name===tag);
  if(matches.length>1)throw Error('Ambiguous existing releases; preserving all drafts');
  if(matches.length)return validateReleaseIdentity(matches[0],tag);
  const known=await lookup();
  if(known)return validateReleaseIdentity(known,tag);
  const created=validateReleaseIdentity(await create(),tag);
  if(!created.draft)throw Error('Creation must return an unpublished development draft');
  return created;
}

export async function uploadAssetById({repository,releaseId,file,name,bytes,sha256,token,fetcher=fetch}){
  if(!/^[A-Za-z0-9_-]+\/[A-Za-z0-9_.-]+$/.test(repository)||repository.split('/').includes('..')||
     !Number.isSafeInteger(releaseId)||releaseId<=0||!Number.isSafeInteger(bytes)||bytes<=0||bytes>=2*1024**3||
     !/^[A-Za-z0-9][A-Za-z0-9._+-]{0,200}$/.test(name)||!/^[a-f0-9]{64}$/.test(sha256)||
     typeof token!=='string'||!token||/[\r\n]/.test(token))throw Error('Invalid bounded release upload');
  const body=createReadStream(file);
  try{
    const response=await fetcher(`https://uploads.github.com/repos/${repository}/releases/${releaseId}/assets?name=${encodeURIComponent(name)}`,{
      method:'POST',redirect:'error',duplex:'half',body,signal:AbortSignal.timeout(15*60*1000),
      headers:{Authorization:`Bearer ${token}`,Accept:'application/vnd.github+json','Content-Type':'application/octet-stream',
        'Content-Length':String(bytes),'User-Agent':'Shoal-reviewed-preview-publication','X-GitHub-Api-Version':'2022-11-28'}});
    if(!response.ok){await response.body?.cancel();throw Error('Release asset upload failed with HTTP '+response.status+'; draft preserved');}
    const chunks=[];let total=0;
    for await(const chunk of response.body){total+=chunk.length;if(total>2*1024**2)throw Error('Oversized release upload response');chunks.push(chunk);}
    const value=JSON.parse(Buffer.concat(chunks).toString('utf8'));
    if(value.name!==name||value.size!==bytes||value.state!=='uploaded'||value.digest!=='sha256:'+sha256)
      throw Error('Uploaded release asset acknowledgement differs; draft preserved');
    return value;
  }finally{
    // An early HTTP rejection can arrive before the file descriptor opens.
    // Wait for close before callers release their input file or temporary folder.
    const closed=finished(body);
    body.destroy();
    await closed.catch(()=>{});
  }
}
