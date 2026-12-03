// Separate source-only prerelease. No API mutation ever targets the original image release.
import fs from 'node:fs/promises';
import {createReadStream} from 'node:fs';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {execFileSync} from 'node:child_process';
import {pathToFileURL} from 'node:url';
import {resolveRelease,validateReleaseIdentity,uploadAssetById} from './publication-release.mjs';
const REPOSITORY='KailanBess/Shoal', REQUEST='config/source-supplement-publication.json';
const HASH=/^[a-f0-9]{64}$/, SHA=/^[a-f0-9]{40}$/;
const stable=value=>JSON.stringify(value);
const sha=bytes=>createHash('sha256').update(bytes).digest('hex');

export function validateSupplementPublication(request) {
  if(request.schemaVersion!==1||typeof request.enabled!=='boolean'||request.tag!=='v0.1.0-preview.3-sources.1'||
    request.tagSourcePolicy!=='reviewed-main-ancestor-with-identical-supplement-request'||!SHA.test(request.buildSource??'')||
    !HASH.test(request.inventorySha256??'')||!HASH.test(request.sourceManifestSha256??'')||!SHA.test(request.evidenceSource??''))throw Error('Invalid source-only publication identity');
  for(const key of ['buildRun','sourceCollectionRun','evidenceRun'])if(!Number.isSafeInteger(request[key])||request[key]<=0)throw Error('Invalid fixed source evidence run');
  const a=request.artifact;
  if(!a||!Number.isSafeInteger(a.id)||a.id<=0||a.name!==`shoal-source-gitlink-supplement-${request.evidenceRun}`||!Number.isSafeInteger(a.bytes)||a.bytes<=0||a.bytes>32*1024**2||!HASH.test(a.sha256??''))throw Error('Invalid fixed source artifact');
  const protectedRelease=request.protectedRelease;
  if(protectedRelease?.id!==466776150||protectedRelease.tag!=='v0.1.0-preview.3'||protectedRelease.tagCommit!=='443456cf177e32f3599a0999c499710edd7d6ce8'||!Array.isArray(protectedRelease.assets)||protectedRelease.assets.length!==40)throw Error('Original image release identity differs');
  const validateAssets=assets=>{
    const names=new Set();
    for(const item of assets)if(!/^[A-Za-z0-9][A-Za-z0-9._+-]{0,200}$/.test(item.name??'')||names.has(item.name)||!Number.isSafeInteger(item.bytes)||item.bytes<=0||item.bytes>=2*1024**3||!HASH.test(item.sha256??''))throw Error('Invalid or duplicate bounded source asset');else names.add(item.name);
  };
  validateAssets(protectedRelease.assets);
  if(!Array.isArray(request.files)||request.files.length!==5)throw Error('Exactly five reviewed hosted source files required');
  validateAssets(request.files);
  const names=request.files.map(item=>item.name);
  if(!names.includes('SOURCE-GITLINK-SUPPLEMENT.json')||!names.includes('source-coverage.json')||names.filter(name=>/^source-gitlink-[a-f0-9]{40}\.tar\.gz$/.test(name)).length!==3)throw Error('Unexpected source-only file selection');
  for(const item of request.files)if(item.path!==(item.name==='source-coverage.json'?item.name:'source-gitlinks/'+item.name)||item.bytes>16*1024**2)throw Error('Unsafe source artifact path or size');
  if(request.releaseId!==undefined&&(!Number.isSafeInteger(request.releaseId)||request.releaseId<=0))throw Error('Invalid selected supplement release ID');
  const keys=['sourceBytes','supplementBoundaries','permanentDistribution'];
  if(!request.reviewed||Object.keys(request.reviewed).length!==keys.length||keys.some(key=>typeof request.reviewed[key]!=='boolean')||request.enabled&&keys.some(key=>request.reviewed[key]!==true))throw Error('Enabled publication requires all explicit source reviews');
  return request;
}

export function validateProtectedSourceRelease(request,release,assets,tagCommit) {
  if(release.id!==request.protectedRelease.id||release.tag_name!==request.protectedRelease.tag||release.draft!==false||release.prerelease!==true||tagCommit!==request.protectedRelease.tagCommit||assets.length!==40)throw Error('Original image release changed');
  const names=new Set();
  for(const asset of assets){const expected=request.protectedRelease.assets.find(item=>item.name===asset.name);
    if(!expected||names.has(asset.name)||asset.state!=='uploaded'||asset.size!==expected.bytes||asset.digest!=='sha256:'+expected.sha256)throw Error('Original image release asset changed');names.add(asset.name);}
  return assets.map(item=>({id:item.id,name:item.name,size:item.size,digest:item.digest})).sort((a,b)=>a.name<b.name?-1:a.name>b.name?1:0);
}

export async function verifySourceSupplementFiles(root,request) {
  validateSupplementPublication(request); root=path.resolve(root);
  for(const directory of [root,path.join(root,'source-gitlinks')]){const stat=await fs.lstat(directory);if(!stat.isDirectory()||stat.isSymbolicLink())throw Error('Linked or invalid source artifact directory');}
  if(stable((await fs.readdir(root)).sort())!==stable(['source-coverage.json','source-gitlinks'])||stable((await fs.readdir(path.join(root,'source-gitlinks'))).sort())!==stable(request.files.filter(item=>item.path.startsWith('source-gitlinks/')).map(item=>item.name).sort()))throw Error('Unexpected or missing source artifact file');
  for(const item of request.files){const file=path.join(root,item.path),stat=await fs.lstat(file);if(!stat.isFile()||stat.isSymbolicLink()||stat.size!==item.bytes)throw Error('Source asset type/size differs');
    const hash=createHash('sha256');for await(const chunk of createReadStream(file))hash.update(chunk);if(hash.digest('hex')!==item.sha256)throw Error('Source asset SHA256 differs');}
  const receipt=JSON.parse(await fs.readFile(path.join(root,'source-gitlinks/SOURCE-GITLINK-SUPPLEMENT.json'),'utf8'));
  const coverage=JSON.parse(await fs.readFile(path.join(root,'source-coverage.json'),'utf8'));
  for(const [document,manifestField]of[[receipt,'sourceManifestSha256'],[coverage,'manifestSha256']]){
    if(document.buildSource!==request.buildSource||document.buildRun!==request.buildRun||document.inventorySha256!==request.inventorySha256||document[manifestField]!==request.sourceManifestSha256||document.completeCorrespondingSourceAudit!==false)throw Error('Supplement image/source provenance differs');}
  if(receipt.collectionRun!==request.sourceCollectionRun||receipt.originalFocusedReviewItems!==14||receipt.gitlinkReviewItemsAddressedBySupplement!==3||receipt.remainingFocusedReviewItemsAfterSupplement!==11||receipt.assets.length!==3||receipt.alternateVcsInputs?.length!==1||receipt.alternateVcsInputs[0].originalInputFailureResolved!==false||receipt.alternateVcsInputs[0].originalDeclaredChecksumMatched!==false)throw Error('Supplement measured review boundaries differ');
  for(const asset of receipt.assets){const expected=request.files.find(item=>item.name===asset.name);if(!expected||asset.bytes!==expected.bytes||asset.sha256!==expected.sha256)throw Error('Supplement archive mapping differs');}
  return {receipt,coverage};
}

export async function publishSourceSupplement(input,request) {
  validateSupplementPublication(request);
  if(!request.enabled)throw Error('Source supplement publication disabled');
  if(process.env.GITHUB_ACTIONS!=='true'||process.env.GITHUB_REPOSITORY!==REPOSITORY||process.env.GITHUB_REF!=='refs/heads/main')throw Error('Source publication requires reviewed repository main workflow');
  await verifySourceSupplementFiles(input,request);
  const git=args=>execFileSync('git',args,{encoding:'utf8',maxBuffer:8*1024**2});
  const call=(endpoint,method,body)=>JSON.parse(execFileSync('gh',['api',...(method?['--method',method]:[]),endpoint,...(body?['--input','-']:[])],{encoding:'utf8',maxBuffer:8*1024**2,...(body?{input:JSON.stringify(body)}:{})}));
  const lookup=endpoint=>{try{return call(endpoint);}catch(error){if(/HTTP 404/.test(String(error.stderr??'')))return null;throw error;}};
  const head=git(['rev-parse','HEAD']).trim(),currentMain=()=>call(`repos/${REPOSITORY}/git/ref/heads/main`).object.sha;
  if(head!==currentMain())throw Error('Publication checkout must be current reviewed main');
  git(['merge-base','--is-ancestor',request.evidenceSource,'HEAD']);
  const run=call(`repos/${REPOSITORY}/actions/runs/${request.evidenceRun}`);
  if(run.path!=='.github/workflows/source-gitlink-supplement.yml'||run.status!=='completed'||run.conclusion!=='success'||run.head_sha!==request.evidenceSource||run.repository?.full_name!==REPOSITORY)throw Error('Unqualified source supplement evidence run');
  const artifact=call(`repos/${REPOSITORY}/actions/artifacts/${request.artifact.id}`);
  if(artifact.name!==request.artifact.name||artifact.size_in_bytes!==request.artifact.bytes||artifact.expired!==false||artifact.workflow_run?.id!==request.evidenceRun)throw Error('Exact source artifact provenance differs');
  const dereference=object=>{for(let count=0;object?.type==='tag'&&count<4;count++)object=call(`repos/${REPOSITORY}/git/tags/${object.sha}`).object;if(object?.type!=='commit')throw Error('Unsupported source tag object');return object.sha;};
  const assets=id=>{const values=call(`repos/${REPOSITORY}/releases/${id}/assets?per_page=100`);if(!Array.isArray(values)||values.length>=100)throw Error('Unbounded source release assets');return values;};
  const original=()=>validateProtectedSourceRelease(request,call(`repos/${REPOSITORY}/releases/${request.protectedRelease.id}`),assets(request.protectedRelease.id),dereference(call(`repos/${REPOSITORY}/git/ref/tags/${request.protectedRelease.tag}`).object));
  const before=original();
  let tag=lookup(`repos/${REPOSITORY}/git/ref/tags/${request.tag}`),tagCommit=tag?dereference(tag.object):head;
  if(tag){git(['merge-base','--is-ancestor',tagCommit,'HEAD']);if(stable(JSON.parse(git(['show',tagCommit+':'+REQUEST])))!==stable(request))throw Error('Existing source tag request differs');}
  const root=path.resolve('out/source-supplement-publication');await fs.mkdir(root,{recursive:false});
  const local=[];
  for(const item of request.files){await fs.copyFile(path.join(input,item.path),path.join(root,item.name),fs.constants.COPYFILE_EXCL);local.push({...item,file:path.join(root,item.name)});}
  const provenance={schemaVersion:1,tag:request.tag,tagCommit,publicationCommit:head,buildSource:request.buildSource,buildRun:request.buildRun,
    sourceCollectionRun:request.sourceCollectionRun,sourceManifestSha256:request.sourceManifestSha256,inventorySha256:request.inventorySha256,
    evidenceRun:request.evidenceRun,evidenceSource:request.evidenceSource,artifact:request.artifact,files:request.files,
    originalReleasePreserved:request.protectedRelease.tag,completeCorrespondingSourceAudit:false};
  const readme=`Shoal preview.3 source supplement\n\nThis source-only development prerelease supplements v0.1.0-preview.3. It contains no ISO or program package and does not replace the original forty release assets or tag.\n\nThe three archives retain exact Git/ZFS gitlink sources and a separately labeled libnewt alternative. Three focused gitlink reviews are addressed; eleven focused entries remain. The libnewt original archive checksum failure remains unresolved. The whole-image source-coverage.json preserves the broader queue: 939 official packages outside the initial plan, including 554 reciprocal-license metadata markers; those strings require individual review. completeCorrespondingSourceAudit remains false.\n\nOriginal image: https://github.com/${REPOSITORY}/releases/tag/${request.protectedRelease.tag}\nVerified collection: https://github.com/${REPOSITORY}/actions/runs/${request.evidenceRun}\n\nSOURCE-SUPPLEMENT-PROVENANCE.json records exact image/source/run identities and asset hashes. Individual upstream licenses apply; this supplement selects no owner-code license or OR-license alternative.\n`;
  for(const[name,bytes]of[['SOURCE-SUPPLEMENT-PROVENANCE.json',Buffer.from(JSON.stringify(provenance,null,2)+'\n')],['SOURCE-SUPPLEMENT-README.txt',Buffer.from(readme)]]){await fs.writeFile(path.join(root,name),bytes,{flag:'wx'});local.push({name,file:path.join(root,name),bytes:bytes.length,sha256:sha(bytes)});}
  if(!tag){if(currentMain()!==head)throw Error('Main advanced before source tag creation');const created=call(`repos/${REPOSITORY}/git/refs`,'POST',{ref:'refs/tags/'+request.tag,sha:head});if(created.object?.sha!==head)throw Error('Source tag creation differs');}
  const release=await resolveRelease({tag:request.tag,selectedId:request.releaseId,lookupId:id=>call(`repos/${REPOSITORY}/releases/${id}`),list:()=>call(`repos/${REPOSITORY}/releases?per_page=100`),lookup:()=>lookup(`repos/${REPOSITORY}/releases/tags/${request.tag}`),
    create:()=>call(`repos/${REPOSITORY}/releases`,'POST',{tag_name:request.tag,target_commitish:tagCommit,name:'Shoal preview.3 — supplementary source archives',body:readme,draft:true,prerelease:true,make_latest:'false'})});
  await fs.mkdir('reports/source-supplement-publication',{recursive:true});
  await fs.writeFile('reports/source-supplement-publication/release-state.json',JSON.stringify({id:release.id,tag:request.tag,draft:release.draft,tagCommit,publicationCommit:head},null,2)+'\n',{flag:'wx'});
  console.log(JSON.stringify({selectedSourceReleaseId:release.id,draft:release.draft,tag:request.tag}));
  const endpoint=`repos/${REPOSITORY}/releases/${release.id}`,existing=assets(release.id),expected=new Set(local.map(item=>item.name));
  if(existing.some(item=>!expected.has(item.name))||new Set(existing.map(item=>item.name)).size!==existing.length)throw Error('Unexpected or duplicate source release assets; preserving draft');
  const missing=[];for(const item of local){const found=existing.find(asset=>asset.name===item.name);if(found){if(found.size!==item.bytes||found.digest!=='sha256:'+item.sha256||found.state!=='uploaded')throw Error('Existing source asset differs; refusing overwrite');}else missing.push(item);}
  if(!release.draft&&missing.length)throw Error('Published source release incomplete; refusing mutation');
  for(const item of missing)await uploadAssetById({repository:REPOSITORY,releaseId:release.id,file:item.file,name:item.name,bytes:item.bytes,sha256:item.sha256,token:process.env.GH_TOKEN});
  const uploaded=assets(release.id);if(uploaded.length!==local.length||local.some(item=>!uploaded.some(asset=>asset.name===item.name&&asset.state==='uploaded'&&asset.size===item.bytes&&asset.digest==='sha256:'+item.sha256)))throw Error('Source upload verification differs; preserving draft');
  if(stable(original())!==stable(before))throw Error('Original release changed during source publication; preserving draft');
  if(currentMain()!==head)throw Error('Main advanced before source publication; preserving draft');
  const published=release.draft?call(endpoint,'PATCH',{draft:false,prerelease:true,make_latest:'false'}):call(endpoint);
  validateReleaseIdentity(published,request.tag);if(published.draft!==false)throw Error('Source release remains unpublished');
  if(stable(original())!==stable(before))throw Error('Original release changed during final verification');
  const publicFiles=[];for(const item of local){let response;for(let attempt=0;attempt<3;attempt++){
    response=await fetch(`https://github.com/${REPOSITORY}/releases/download/${request.tag}/${encodeURIComponent(item.name)}`,{signal:AbortSignal.timeout(60000)});
    if(response.ok||attempt===2||![404,429,500,502,503,504].includes(response.status))break;
    await response.body?.cancel();await new Promise(resolve=>setTimeout(resolve,5000));}
    if(!response.ok||!response.body)throw Error('Public source download failed');const digest=createHash('sha256');let bytes=0;for await(const chunk of response.body){bytes+=chunk.length;if(bytes>item.bytes)throw Error('Public source download exceeds expected size');digest.update(chunk);}if(bytes!==item.bytes||digest.digest('hex')!==item.sha256)throw Error('Public source download differs');publicFiles.push({name:item.name,bytes:item.bytes,sha256:item.sha256});}
  const result={verification:'passed',releaseId:release.id,tag:request.tag,publicationCommit:head,protectedOriginalRelease:request.protectedRelease.tag,originalAssetsUnchanged:true,publicFiles,completeCorrespondingSourceAudit:false};
  await fs.mkdir('reports/source-supplement-publication',{recursive:true});await fs.writeFile('reports/source-supplement-publication/verification.json',JSON.stringify(result,null,2)+'\n',{flag:'wx'});return result;
}

if(process.argv[1]&&import.meta.url===pathToFileURL(path.resolve(process.argv[1])).href){
  const request=validateSupplementPublication(JSON.parse(await fs.readFile(REQUEST,'utf8'))),mode=process.argv[2];
  if(mode==='--check-config'){if(process.env.GITHUB_OUTPUT)await fs.appendFile(process.env.GITHUB_OUTPUT,`enabled=${request.enabled}\n`);console.log(JSON.stringify({enabled:request.enabled,tag:request.tag,evidenceRun:request.evidenceRun}));}
  else if(mode==='--verify-files'){await verifySourceSupplementFiles(process.argv[3],request);console.log('Verified five exact source-only input files without publishing.');}
  else if(mode==='--publish')console.log(JSON.stringify(await publishSourceSupplement(process.argv[3],request)));
  else throw Error('Usage: node scripts/publish-source-supplement.mjs --check-config|--verify-files INPUT|--publish INPUT');
}
