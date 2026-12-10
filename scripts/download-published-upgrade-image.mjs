import fs from 'node:fs';
import fsp from 'node:fs/promises';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {Readable, Transform} from 'node:stream';
import {pipeline} from 'node:stream/promises';
import {pathToFileURL} from 'node:url';

export function validatePublishedUpgrade(r) {
  if(r?.schemaVersion!==1||r.tag!=='v0.1.0-preview.3'||r.image!=='shoal-2026.12.02-x86_64.iso'||
    r.bytes!==3960143872||r.sha256!=='060c528271baca97f599f7ffb4f6a732e236868607172a40743126e04316de9c'||
    r.expectedBeforeKernel!=='7.3.5-2-cachyos'||!Array.isArray(r.parts)||r.parts.length!==4)throw Error('Requires the exact previously verified public preview');
  for(const [index,p]of r.parts.entries())if(p.name!==r.image+'.part0'+(index+1)||
    !Number.isSafeInteger(p.bytes)||p.bytes<=0||p.bytes>1073741824||!/^[a-f0-9]{64}$/.test(p.sha256??''))throw Error('Unsafe or unordered public image part');
  if(r.parts.reduce((n,p)=>n+p.bytes,0)!==r.bytes)throw Error('Public image part total differs');
  return r;
}

async function download() {
  const r=validatePublishedUpgrade(JSON.parse(await fsp.readFile('config/published-kernel-upgrade.json','utf8')));
  await fsp.mkdir('out'); await fsp.mkdir('out/parts');
  const results=await Promise.all(r.parts.map(async p=>{
    const response=await fetch(`https://github.com/KailanBess/Shoal/releases/download/${r.tag}/${p.name}`,{signal:AbortSignal.timeout(900000)});
    if(!response.ok||!response.url.startsWith('https:'))throw Error('Public image part download failed');
    let bytes=0;const hash=createHash('sha256');
    const guard=new Transform({transform(chunk,encoding,done){bytes+=chunk.length;if(bytes>p.bytes){done(Error('Oversized public image part'));return;}hash.update(chunk);done(null,chunk);}});
    await pipeline(Readable.fromWeb(response.body),guard,fs.createWriteStream(path.join('out/parts',p.name),{flags:'wx'}));
    if(bytes!==p.bytes||hash.digest('hex')!==p.sha256)throw Error('Public image part bytes differ');
    console.log('Verified public part: '+p.name);return p;
  }));
  let total=0;const combined=createHash('sha256');
  async function* chunks(){for(const p of r.parts)for await(const chunk of fs.createReadStream(path.join('out/parts',p.name))){total+=chunk.length;combined.update(chunk);yield chunk;}}
  await pipeline(Readable.from(chunks()),fs.createWriteStream(path.join('out',r.image),{flags:'wx'}));
  if(total!==r.bytes||combined.digest('hex')!==r.sha256)throw Error('Reconstructed public image differs');
  await fsp.writeFile('out/SHA256SUMS',r.sha256+'  '+r.image+'\n',{flag:'wx'});
  await fsp.mkdir('reports',{recursive:true});
  await fsp.writeFile('reports/public-upgrade-image.json',JSON.stringify({schemaVersion:1,tag:r.tag,image:r.image,bytes:total,sha256:r.sha256,parts:results,scope:'Unauthenticated exact public image retrieval; no host disk or package changes'},null,2)+'\n');
  // Only the four exact verified intermediate files in the new output tree.
  for(const p of r.parts)await fsp.unlink(path.join('out/parts',p.name));
}
if(process.argv[1]&&pathToFileURL(path.resolve(process.argv[1])).href===import.meta.url)await download();
