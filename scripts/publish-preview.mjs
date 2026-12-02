import { readFile, readdir, lstat, writeFile, mkdir } from 'node:fs/promises';
import { createReadStream } from 'node:fs';
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { resolve, join } from 'node:path';
import { validateReleaseRequest } from './validate-release-request.mjs';
import { verifyDownload } from './verify-download.mjs';
import {verifyImageSource, IMAGE_INPUTS} from './publication-source.mjs';
import { verifyPackageAssets } from './publication-packages.mjs';
import { verifySystemSources } from './publication-system-sources.mjs';
import {resolveRelease,validateReleaseIdentity,uploadAssetById} from './publication-release.mjs';

if (process.env.GITHUB_ACTIONS !== 'true' || process.env.GITHUB_REPOSITORY !== 'KailanBess/Shoal' || process.env.GITHUB_REF !== 'refs/heads/main') throw Error('Publication requires the repository main workflow');
const request = validateReleaseRequest(JSON.parse(await readFile('config/release-request.json', 'utf8')));
if (!request.enabled) throw Error('Publication disabled');
const root = resolve(process.argv[2]);
const manifest = await verifyDownload(root);
const packages = await verifyPackageAssets(root, { buildSource: request.buildSource, version: request.tag.slice(1) });
const systemSources = await verifySystemSources(root, { buildSource: request.buildSource, buildRun: request.buildRun, sourceRun: request.sourceRun });
const gh = args => execFileSync('gh', args, { encoding: 'utf8', maxBuffer: 8 * 1024 * 1024 });
const api = endpoint => JSON.parse(gh(['api', endpoint]));
const repository = 'KailanBess/Shoal';
const git = args => execFileSync('git', args, {encoding:'utf8',maxBuffer:4*1024*1024});
const publicationHead = git(['rev-parse','HEAD']).trim();
const mainHead = api(`repos/${repository}/git/ref/heads/main`).object.sha;
if (publicationHead !== mainHead) throw Error('Publication source must be the current reviewed main head');
let tagObject;
try {tagObject=api(`repos/${repository}/git/ref/tags/${request.tag}`).object;} catch(error) {
  if(!String(error.stderr??'').includes('404'))throw error;
}
for(let count=0;tagObject?.type==='tag'&&count<4;count++)tagObject=api(`repos/${repository}/git/tags/${tagObject.sha}`).object;
if(tagObject&&tagObject.type!=='commit')throw Error('Unsupported existing tag object');
const tagCommit=tagObject?.sha??publicationHead;
verifyImageSource(request.buildSource,tagCommit,publicationHead,git);
await writeFile(join(root,'SOURCE-METADATA.json'),JSON.stringify({schemaVersion:1,tag:request.tag,tagCommit,publicationCommit:publicationHead,buildSource:request.buildSource,buildRun:request.buildRun,observationRun:request.observationRun,preparedRun:request.preparedRun,sourceRun:request.sourceRun,installedRun:request.installedRun,installerRun:request.installerRun,onlineRun:request.onlineRun,reviewed:request.reviewed,imageSha256:manifest.sha256,runtimeInputsUnchanged:true,verifiedRuntimeInputPaths:IMAGE_INPUTS,documentationAndOrchestrationMayDiffer:true},null,2)+'\n');
const fixed = ['download.json', 'SHA256SUMS', 'ISO-SHA256SUMS', 'Join-ShoalIso.ps1', 'DOWNLOAD.md', 'THIRD-PARTY.md', 'BUILD-EVIDENCE.md', 'inventory.json', 'iso-notices.tar.gz', 'release-request.json', 'SOURCE-METADATA.json', 'SOURCE-NOTICE-SHA256SUMS', 'source-Shoal.tar.gz', 'source-CachyOS-Live-ISO.tar.gz', 'source-FishBowl.tar.gz'];
const expected = new Set([...fixed, ...manifest.parts.map(part => part.name), ...packages.files, ...systemSources.files]);
const files = await readdir(root);
if (files.length !== expected.size || files.some(name => !expected.has(name))) throw Error('Unexpected or missing publication asset');
const local = new Map();
for (const name of files) {
  const path = join(root, name);
  const stat = await lstat(path);
  if (!stat.isFile() || stat.isSymbolicLink() || stat.size >= 2 * 1024 ** 3) throw Error('Unsafe or oversized release asset');
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(path)) hash.update(chunk);
  local.set(name, { size: stat.size, digest: 'sha256:' + hash.digest('hex') });
}
const inventory = JSON.parse(await readFile(join(root, 'inventory.json'), 'utf8'));
if (!Array.isArray(inventory.packages) || inventory.packages.length < 1 || !Array.isArray(inventory.notices)) throw Error('Missing actual-image notice inventory');
if(!tagObject) {
  if(api(`repos/${repository}/git/ref/heads/main`).object.sha!==publicationHead)throw Error('Main advanced before tag creation; retry on its reviewed head');
  const created=JSON.parse(execFileSync('gh',['api','--method','POST',`repos/${repository}/git/refs`,'--input','-'],{encoding:'utf8',input:JSON.stringify({ref:'refs/tags/'+request.tag,sha:publicationHead})}));
  if(created.object?.sha!==tagCommit)throw Error('Tag creation source mismatch');
}
const lookupRelease=()=>{
  try{
    const value=JSON.parse(gh(['release','view',request.tag,'--repo',repository,'--json','databaseId,tagName,isDraft,isPrerelease,url']));
    return {id:value.databaseId,tag_name:value.tagName,draft:value.isDraft,prerelease:value.isPrerelease,html_url:value.url};
  }catch(error){
    if(/404|release not found/i.test(String(error.stderr??'')))return null;
    throw error;
  }
};
const createDraft=async()=>{
  const notes = `Development preview of Shoal OS for disposable UEFI virtual machines. Includes native Aquarium, FishBowl, FishNet, FishTank, File Organizer, Device Inventory and Workspace Launcher, plus Shoal Welcome and the standard pacman command line. These Linux editions have the scope documented in BUILD-EVIDENCE.md; full Windows feature parity is not claimed.\n\nBuild source: ${request.buildSource}\nBuild: https://github.com/${repository}/actions/runs/${request.buildRun}\nReviewed desktop/app observation: https://github.com/${repository}/actions/runs/${request.observationRun}\nPrepared exact assets/notices: https://github.com/${repository}/actions/runs/${request.preparedRun}\n\nDownload every numbered part and follow DOWNLOAD.md. Parts are not independently bootable. The Windows helper verifies each part and the joined ISO. No USB writing or installation is performed by these helpers.\n\nTen exact native package archives are also attached with PACKAGES.json, PACKAGE-SHA256SUMS and the FishBowl overlay record. They are unsigned development packages, not a configured custom update repository. Normal pacman signature policy is unchanged.\n\nUnsigned development image. Installation, updates and recovery are limited to the reviewed layouts and measured tests documented in BUILD-EVIDENCE.md. Physical hardware/controllers, Secure Boot and frozen package reproducibility remain unqualified. The live session uses local autologin and rescue sudo. No games, console firmware or keys are included by Shoal integration. Components retain their individual licenses; package notices, exact integration source archives and source-index documentation are attached.\n\nSee BUILD-EVIDENCE.md for results, limitations and prior diagnostic runs.`;
  const sourceNotes=`\n\nSYSTEM-SOURCES.json records the same-image source collection, exact retained sources/recipes, measured coverage and unresolved entries. Source collection: https://github.com/${repository}/actions/runs/${request.sourceRun}. Its coverage is preserved as recorded; this release does not turn a partial collection into a complete audit.`;
  const onlineNotes=request.onlineRun ? `\n\nReviewed disposable-VM native pacman full-upgrade and reboot evidence: https://github.com/${repository}/actions/runs/${request.onlineRun}. BUILD-EVIDENCE.md distinguishes a package/kernel transition from an already-current transaction.` : '';
  const detailedNotes=notes+sourceNotes+onlineNotes+`\n\nTag commit: ${tagCommit}. Publication/orchestration commit: ${publicationHead}. Exact ISO build source remains ${request.buildSource}; its full archive is attached. Runtime, package and profile source inputs are verified unchanged between these commits. Documentation and orchestration may differ; SOURCE-METADATA.json records these sources.`;
  await mkdir('reports/publication',{recursive:true});
  await writeFile('reports/publication/release-notes.md',detailedNotes+'\n');
  // Keep the mutation response's ID; a listing may not expose a new draft yet.
  return JSON.parse(execFileSync('gh',['api','--method','POST',`repos/${repository}/releases`,'--input','-'],{
    encoding:'utf8',maxBuffer:2*1024**2,input:JSON.stringify({tag_name:request.tag,target_commitish:tagCommit,
      name:`Shoal OS ${request.tag.slice(1)} — development live preview`,body:detailedNotes,draft:true,prerelease:true,make_latest:'false'})}));
};
let release=await resolveRelease({tag:request.tag,selectedId:request.releaseId,lookupId:id=>api(`repos/${repository}/releases/${id}`),
  list:()=>api(`repos/${repository}/releases?per_page=100`),lookup:lookupRelease,create:createDraft});
await mkdir('reports/publication',{recursive:true});
await writeFile('reports/publication/release-state.json',JSON.stringify({id:release.id,tag:request.tag,draft:release.draft,
  tagCommit,publicationCommit:publicationHead},null,2)+'\n');
console.log(JSON.stringify({selectedReleaseId:release.id,draft:release.draft,tag:request.tag}));
const releaseEndpoint=`repos/${repository}/releases/${release.id}`;
const readAssets = () => {
  const assets = [];
  for (let page = 1; page <= 32; page++) {
    const batch = api(`${releaseEndpoint}/assets?per_page=100&page=${page}`);
    if (!Array.isArray(batch)) throw Error('Invalid release asset listing');
    assets.push(...batch);
    if (batch.length < 100) return assets;
  }
  throw Error('Release asset listing exceeds supported bound');
};
release.assets = readAssets();
const missing = [];
for (const name of files) {
  const asset = release.assets.find(asset => asset.name === name);
  if (asset) {
    if (asset.size !== local.get(name).size || asset.digest !== local.get(name).digest) throw Error('Existing asset checksum mismatch; refusing overwrite');
  } else missing.push(name);
}
if (!release.draft && missing.length) throw Error('Published release is incomplete; refusing mutation');
if (release.assets.some(asset => !expected.has(asset.name))) throw Error('Existing release has unexpected assets');
for(const name of missing){
  const expectedAsset=local.get(name);
  await uploadAssetById({repository,releaseId:release.id,file:join(root,name),name,bytes:expectedAsset.size,
    sha256:expectedAsset.digest.slice(7),token:process.env.GH_TOKEN});
  console.log(JSON.stringify({uploadedAsset:name,bytes:expectedAsset.size}));
}
release = api(releaseEndpoint);
validateReleaseIdentity(release,request.tag);
release.assets = readAssets();
if (release.assets.length !== files.length || files.some(name => {
  const asset = release.assets.find(asset => asset.name === name);
  return !asset || asset.state !== 'uploaded' || asset.size !== local.get(name).size || asset.digest !== local.get(name).digest;
})) throw Error('Remote asset verification failed; preserving draft');
if (release.draft){
  const published=JSON.parse(execFileSync('gh',['api','--method','PATCH',releaseEndpoint,'--input','-'],{
    encoding:'utf8',input:JSON.stringify({draft:false,prerelease:true,make_latest:'false',
      body:(release.body??'')+`\n\nPublication completed from ${publicationHead}; tag commit remains ${tagCommit}. SOURCE-METADATA.json records the exact publication and build sources.`})}));
  validateReleaseIdentity(published,request.tag);
  if(published.draft)throw Error('Release remains a draft after publication request');
}
console.log(`Published verified development prerelease: https://github.com/${repository}/releases/tag/${request.tag}`);
