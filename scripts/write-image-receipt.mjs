import {constants, existsSync, createReadStream} from 'node:fs';
import {lstat, readFile, writeFile} from 'node:fs/promises';
import {createHash} from 'node:crypto';
import {execFileSync} from 'node:child_process';
import {resolve, join} from 'node:path';
import {pathToFileURL} from 'node:url';

export async function verifyImageMetadata(directory) {
  const root=resolve(directory), sumsPath=join(root,'SHA256SUMS');
  const sumsStat=await lstat(sumsPath);
  if(!sumsStat.isFile()||sumsStat.isSymbolicLink()||sumsStat.size>4096)throw Error('Unsafe checksum record');
  const sums=await readFile(sumsPath,'ascii');
  const match=/^([a-f0-9]{64})  (shoal-\d{4}\.\d{2}\.\d{2}-x86_64\.iso)\n$/.exec(sums);
  if(!match)throw Error('Expected one exact Shoal image checksum');
  const filename=match[2], file=join(root,filename), stat=await lstat(file);
  if(!stat.isFile()||stat.isSymbolicLink()||!Number.isSafeInteger(stat.size)||stat.size<1||stat.size>16*1024**3)throw Error('Unsafe image file');
  const hash=createHash('sha256'); let bytes=0;
  for await(const chunk of createReadStream(file,{flags:constants.O_RDONLY|(constants.O_NOFOLLOW??0)})) {
    bytes+=chunk.length;
    if(bytes>stat.size)throw Error('Image size changed while verifying');
    hash.update(chunk);
  }
  const sha256=hash.digest('hex'), after=await lstat(file);
  if(bytes!==stat.size||sha256!==match[1]||after.isSymbolicLink()||after.size!==stat.size||after.ino!==stat.ino||after.dev!==stat.dev||after.mtimeMs!==stat.mtimeMs)throw Error('Image bytes differ from checksum record');
  return {file:filename,bytes,sha256};
}

export function buildReceipt(version,source,image) {
  if(!/^\d+\.\d+\.\d+-preview\.\d+$/.test(version)||!/^([a-f0-9]{40})$/.test(source))throw Error('Invalid exact build identity');
  return {schemaVersion:1,version,sourceCommit:source,image,isoBuild:'completed',
    vmBoot:'not-tested',installedSystem:'not-tested',hardware:'not-tested',signing:'unsigned',
    packageInputs:'rolling-repositories-recorded-not-frozen'};
}

if(process.argv[1]&&import.meta.url===pathToFileURL(resolve(process.argv[1])).href) {
  const project=resolve('.');
  if(project!=='/work'||process.getuid?.()!==0||process.env.SHOAL_EPHEMERAL_BUILDER!=='yes'||!existsSync('/.dockerenv'))throw Error('Only the disposable image builder is supported');
  const image=await verifyImageMetadata(join(project,'out'));
  const version=JSON.parse(await readFile(join(project,'config/preview.json'),'utf8')).version;
  const source=execFileSync('git',['rev-parse','HEAD'],{encoding:'utf8'}).trim();
  await writeFile(join(project,'build/reports/result.json'),JSON.stringify(buildReceipt(version,source,image),null,2)+'\n',{flag:'wx'});
  console.log('Retained verified image identity; installation and hardware qualification remain separate.');
}
