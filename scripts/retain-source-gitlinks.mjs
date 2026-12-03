// Separate immutable supplement: never rewrites an existing source collection.
import fs from 'node:fs/promises';
import path from 'node:path';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {createHash} from 'node:crypto';
import {pathToFileURL} from 'node:url';
import {auditSourceCoverage} from './audit-source-coverage.mjs';
import {checkSourceFile} from './retain-system-sources.mjs';
const execute = promisify(execFile), SHA = /^[a-f0-9]{40}$/, HASH = /^[a-f0-9]{64}$/;
const repository = value => typeof value === 'string' && /^https:\/\/(?:github\.com|gitlab\.com)\/[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+(?:\.git)?$/.test(value);
const hash = bytes => createHash('sha256').update(bytes).digest('hex');

export function validateGitlinkSupplement(plan, manifest) {
  if (plan.schemaVersion !== 1 || !HASH.test(plan.sourceManifestSha256 ?? '') || !Array.isArray(plan.gitlinks) ||
      !Number.isSafeInteger(plan.sourceCollectionRun) || plan.sourceCollectionRun <= 0 || plan.sourceCollectionRun !== manifest.collectionRun ||
      !plan.gitlinks.length || plan.gitlinks.length > 16 || !Array.isArray(plan.alternateVcsInputs) || plan.alternateVcsInputs.length > 8) throw Error('Invalid bounded gitlink supplement');
  const seen = new Set();
  for (const entry of plan.gitlinks) {
    if (!SHA.test(entry.parentCommit ?? '') || !SHA.test(entry.commit ?? '') || !repository(entry.repository) ||
        !/^[A-Za-z0-9_-]+(?:\/[A-Za-z0-9_-]+)*$/.test(entry.path ?? '') || seen.has(entry.base + '/' + entry.version + '/' + entry.path)) throw Error('Invalid pinned gitlink input');
    seen.add(entry.base + '/' + entry.version + '/' + entry.path);
    const records = manifest.records.filter(record => record.base === entry.base && record.version === entry.version);
    const sources = records[0]?.sources.filter(source => source.declaration === entry.parentSource);
    if (records.length !== 1 || sources?.length !== 1 || sources[0].status !== 'retained' || sources[0].commit !== entry.parentCommit || !sources[0].gitlinks?.includes(entry.path) || !repository(sources[0].repository)) throw Error('Gitlink parent differs from retained source');
  }
  for (const entry of plan.alternateVcsInputs) {
    if (!SHA.test(entry.commit ?? '') || !repository(entry.repository) || !/^[A-Za-z0-9._-]+$/.test(entry.tag ?? '')) throw Error('Invalid alternate VCS source');
    const source = manifest.records.find(record => record.base === entry.base && record.version === entry.version)?.sources.find(item => item.declaration === entry.declaration);
    if (source?.status !== 'unresolved' || !source.checksums || !entry.reviewBoundary) throw Error('Alternate input must preserve an actual unresolved original input');
  }
  return plan;
}

export async function retainGitlinkSupplement(sourceRoot, plan, output) {
  const [manifestBytes, mappingBytes] = await Promise.all(['SYSTEM-SOURCES.json', 'source-system-package-mapping.json'].map(name => fs.readFile(path.join(sourceRoot, name))));
  const coverage = auditSourceCoverage(manifestBytes, mappingBytes), manifest = JSON.parse(manifestBytes);
  if (hash(manifestBytes) !== plan.sourceManifestSha256) throw Error('Supplement source manifest digest differs');
  validateGitlinkSupplement(plan, manifest);
  output = path.resolve(output);
  await fs.mkdir(output); // Fresh destination, including refusal to overwrite an older receipt.
  const scratch = await fs.mkdtemp(path.join(path.dirname(output), '.source-gitlink-scratch-'));
  async function git(repo, args, raw = false) {
    const result = await execute('git', ['-c', 'credential.helper=', '-c', 'core.hooksPath=' + path.join(scratch, 'empty-hooks'),
      '-c', 'protocol.file.allow=never', '-c', 'protocol.ext.allow=never', '-C', repo, ...args],
      {encoding: 'utf8', maxBuffer: 16 * 1024 ** 2, timeout: 180000, env: {...process.env, GIT_TERMINAL_PROMPT: '0', GIT_CONFIG_NOSYSTEM: '1'}});
    return raw ? result.stdout : result.stdout.trim();
  }
  const fetched = new Map(), assets = [];
  async function fetchCommit(url, commit) {
    const key = url + '#' + commit;
    if (fetched.has(key)) return fetched.get(key);
    const repo = path.join(scratch, String(fetched.size));
    await fs.mkdir(repo); await git(repo, ['init', '--quiet']);
    await git(repo, ['fetch', '--quiet', '--depth', '1', url, commit]);
    if (await git(repo, ['rev-parse', 'FETCH_HEAD^{commit}']) !== commit) throw Error('Fetched source commit differs');
    fetched.set(key, repo); return repo;
  }
  const archived = new Map();
  async function archive(url, commit) {
    const key = url + '#' + commit;
    if (archived.has(key)) return archived.get(key);
    const repo = await fetchCommit(url, commit);
    const gitlinks = (await git(repo, ['ls-tree', '-r', commit])).split('\n').filter(line => line.startsWith('160000 '));
    if (gitlinks.length) throw Error('Supplement child has nested unretained gitlinks');
    const name = 'source-gitlink-' + commit + '.tar.gz';
    if (assets.some(asset => asset.name === name)) throw Error('Duplicate supplement archive identity');
    await git(repo, ['archive', '--format=tar.gz', '--prefix=upstream/', '--output=' + path.join(output, name), commit]);
    const archivePath = path.join(output, name);
    const metadata = await fs.lstat(archivePath);
    if (!metadata.isFile() || metadata.isSymbolicLink() || metadata.size > 1024 ** 3) throw Error('Supplement archive exceeds bound');
    const bytes = await fs.readFile(archivePath);
    const result = {repository: url, commit, gitlinks: [], name, bytes: bytes.length, sha256: hash(bytes)};
    assets.push(result); archived.set(key, result); return result;
  }
  try {
    const gitlinks = [];
    for (const entry of plan.gitlinks) {
      const parent = manifest.records.find(record => record.base === entry.base && record.version === entry.version).sources.find(source => source.declaration === entry.parentSource);
      const repo = await fetchCommit(parent.repository, entry.parentCommit);
      const treeLine = await git(repo, ['ls-tree', entry.parentCommit, '--', entry.path]);
      if (treeLine !== `160000 commit ${entry.commit}\t${entry.path}`) throw Error('Exact parent tree gitlink differs');
      const modulePath = await git(repo, ['config', '--blob=' + entry.parentCommit + ':.gitmodules', '--get', 'submodule.' + entry.path + '.path']);
      const moduleUrl = await git(repo, ['config', '--blob=' + entry.parentCommit + ':.gitmodules', '--get', 'submodule.' + entry.path + '.url']);
      if (modulePath !== entry.path || moduleUrl !== entry.repository) throw Error('Exact parent .gitmodules differs');
      gitlinks.push({...entry, parentRepository: parent.repository, verifiedParentTreeLine: treeLine,
        parentGitmodulesSha256: hash(await git(repo, ['show', entry.parentCommit + ':.gitmodules'], true)), archive: await archive(entry.repository, entry.commit)});
    }
    const alternateVcsInputs = [];
    for (const entry of plan.alternateVcsInputs) {
      const repo = await fetchCommit(entry.repository, entry.commit);
      await git(repo, ['fetch', '--quiet', '--depth', '1', entry.repository, 'refs/tags/' + entry.tag]);
      if (await git(repo, ['rev-parse', 'FETCH_HEAD^{commit}']) !== entry.commit) throw Error('Alternate source release tag differs');
      const retained = await archive(entry.repository, entry.commit);
      const original = manifest.records.find(record => record.base === entry.base && record.version === entry.version).sources.find(source => source.declaration === entry.declaration);
      let originalDeclaredChecksumMatched = false;
      try { originalDeclaredChecksumMatched = (await checkSourceFile(path.join(output, retained.name), original.checksums)).length > 0; }
      catch (error) { if (error.message !== 'Declared source checksum mismatch') throw error; }
      alternateVcsInputs.push({...entry, originalDeclaredChecksums: original.checksums, originalDeclaredChecksumMatched,
        originalInputFailureResolved: false, archive: retained});
    }
    const covered = new Set();
    for (const entry of gitlinks) {
      const parent = manifest.records.find(record => record.base === entry.base && record.version === entry.version).sources.find(source => source.declaration === entry.parentSource);
      if (parent.gitlinks.every(member => gitlinks.some(child => child.base === entry.base && child.version === entry.version && child.parentSource === entry.parentSource && child.path === member))) covered.add(entry.base + '\n' + entry.version + '\n' + entry.parentSource);
    }
    const remaining = manifest.unresolved.filter(item => !(String(item.reason).startsWith('Retained VCS tree contains submodule gitlinks') && covered.has(item.base + '\n' + item.version + '\n' + item.source)));
    const receipt = {schemaVersion: 1, buildSource: manifest.buildSource, buildRun: manifest.buildRun, collectionRun: manifest.collectionRun,
      sourceManifestSha256: plan.sourceManifestSha256, inventorySha256: manifest.inventorySha256, completeCorrespondingSourceAudit: false,
      scope: 'Locally verified supplementary archives and exact parent gitlink proofs. Original collection bytes and historical unresolved entries are unchanged. No published-asset or binary-rebuild equivalence claim.',
      originalFocusedReviewItems: manifest.unresolved.length, gitlinkReviewItemsAddressedBySupplement: manifest.unresolved.length - remaining.length,
      remainingFocusedReviewItemsAfterSupplement: remaining.length, wholeInventoryCoverage: coverage.summary, gitlinks, alternateVcsInputs, assets, unresolved: remaining};
    await fs.writeFile(path.join(output, 'SOURCE-GITLINK-SUPPLEMENT.json'), JSON.stringify(receipt, null, 2) + '\n', {flag: 'wx'});
    return receipt;
  } finally {
    if (path.dirname(scratch) !== path.dirname(output) || !path.basename(scratch).startsWith('.source-gitlink-scratch-')) throw Error('Unsafe scratch cleanup path');
    await fs.rm(scratch, {recursive: true, force: true});
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const [sourceRoot, planPath, output] = process.argv.slice(2);
  if (!sourceRoot || !planPath || !output || process.argv.length !== 5) throw Error('Usage: node scripts/retain-source-gitlinks.mjs SOURCE_DIRECTORY PLAN.json NEW_OUTPUT_DIRECTORY');
  const receipt = await retainGitlinkSupplement(sourceRoot, JSON.parse(await fs.readFile(planPath, 'utf8')), output);
  console.log(JSON.stringify({assets: receipt.assets.length, gitlinkReviewItemsAddressedBySupplement: receipt.gitlinkReviewItemsAddressedBySupplement,
    remainingFocusedReviewItemsAfterSupplement: receipt.remainingFocusedReviewItemsAfterSupplement, completeCorrespondingSourceAudit: false}));
}
