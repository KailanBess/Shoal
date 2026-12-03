// Report measured collection coverage, without turning license metadata into a legal verdict.
import fs from 'node:fs/promises';
import path from 'node:path';
import {createHash} from 'node:crypto';
import {pathToFileURL} from 'node:url';
import {validateSourcePlan, validateSourceMapping} from './retain-system-sources.mjs';

const digest = bytes => createHash('sha256').update(bytes).digest('hex');
const ordered = value => Array.isArray(value) ? value.map(ordered) : value && typeof value === 'object'
  ? Object.fromEntries(Object.keys(value).sort().map(key => [key, ordered(value[key])])) : value;
const same = (a, b) => JSON.stringify(ordered(a)) === JSON.stringify(ordered(b));

export function auditSourceCoverage(manifestBytes, mappingBytes) {
  const manifest = JSON.parse(manifestBytes), mapping = JSON.parse(mappingBytes);
  if (manifest.schemaVersion !== 1 || manifest.completeCorrespondingSourceAudit !== false ||
      !Array.isArray(manifest.records) || !Array.isArray(manifest.unresolved)) throw Error('Unsupported source audit manifest');
  validateSourcePlan(mapping.plan);
  for (const document of [mapping.inventory, mapping.plan]) for (const key of ['buildSource', 'buildRun', 'inventorySha256']) {
    if (document[key] !== manifest[key]) throw Error('Source audit image provenance differs');
  }
  const asset = manifest.assets?.filter(item => item.name === 'source-system-package-mapping.json');
  if (asset?.length !== 1 || asset[0].bytes !== Buffer.byteLength(mappingBytes) || asset[0].sha256 !== digest(mappingBytes)) {
    throw Error('Source mapping size/hash differs from manifest');
  }
  if (!same(manifest.records, mapping.records)) throw Error('Source mapping retained records differ');
  const packages = mapping.inventory.packages;
  if (!Array.isArray(packages) || !packages.length || packages.length > 10000) throw Error('Invalid source package inventory');
  const names = new Set();
  for (const item of packages) {
    if (typeof item.name !== 'string' || typeof item.version !== 'string' || names.has(item.name) ||
        (item.licenses !== undefined && (!Array.isArray(item.licenses) || item.licenses.some(value => typeof value !== 'string')))) {
      throw Error('Invalid or duplicate source inventory package');
    }
    names.add(item.name);
  }
  validateSourceMapping(mapping.plan, packages);
  if (manifest.records.length !== mapping.plan.packages.length) throw Error('Retained group count differs from plan');
  const groups = new Map();
  for (const group of mapping.plan.packages) {
    const records = manifest.records.filter(item => item.base === group.base && item.version === group.version);
    if (records.length !== 1 || !same(records[0].packages, group.packages) || records[0].recipeCommit !== group.recipeCommit ||
        records[0].recipeRepository !== group.recipeRepository || !Array.isArray(records[0].sources) ||
        !same(records[0].sources.map(item => item.declaration), group.sources.map(item => item.source))) throw Error('Retained source group differs from plan');
    for (const name of group.packages) {
      if (groups.has(name)) throw Error('Package occurs in multiple source groups');
      groups.set(name, records[0]);
    }
  }
  for (const item of manifest.unresolved) if (!manifest.records.some(record => record.base === item.base && record.version === item.version)) {
    throw Error('Unresolved source item has no retained group');
  }
  const rows = packages.map(item => {
    const record = groups.get(item.name);
    return {name: item.name, version: item.version, ...(item.base ? {base: item.base} : {}), licenses: item.licenses ?? [],
      coverage: record ? 'focused-retention-group' : item.repository ? 'outside-focused-retention-plan' : 'custom-or-unmatched',
      // This is a review queue based only on supplied strings, not an obligation or license-choice conclusion.
      reciprocalLicenseMarker: (item.licenses ?? []).some(value => /(?:\b[A-Z]*GPL|\bMPL|\bEPL|\bCDDL|\bCPL|\bOSL|\bSleepycat|\bArtistic)/i.test(value)),
      ...(record ? {sourceInputs: record.sources.length, retainedInputs: record.sources.filter(source => source.status === 'retained').length,
        unresolvedReviewItems: manifest.unresolved.filter(issue => issue.base === record.base && issue.version === record.version).length} : {})};
  }).sort((a, b) => a.name < b.name ? -1 : a.name > b.name ? 1 : 0);
  const outside = rows.filter(item => item.coverage === 'outside-focused-retention-plan');
  const expressions = new Map();
  for (const item of outside) for (const expression of item.licenses) expressions.set(expression, (expressions.get(expression) ?? 0) + 1);
  return {schemaVersion: 1, buildSource: manifest.buildSource, buildRun: manifest.buildRun, collectionRun: manifest.collectionRun,
    inventorySha256: manifest.inventorySha256, manifestSha256: digest(manifestBytes), mappingSha256: digest(mappingBytes),
    completeCorrespondingSourceAudit: false,
    scope: 'Collection metadata coverage only. Bundle bytes, cryptographic signatures, preferred form, build dependency closure and all component obligations require separate review. License strings are preserved without choosing an OR alternative.',
    summary: {inventoryPackages: rows.length, focusedRecipeGroups: manifest.records.length, focusedPackages: groups.size,
      focusedInputs: manifest.records.reduce((total, group) => total + group.sources.length, 0),
      retainedFocusedInputs: manifest.records.reduce((total, group) => total + group.sources.filter(source => source.status === 'retained').length, 0),
      unresolvedFocusedReviewItems: manifest.unresolved.length, outsideFocusedPackages: outside.length,
      outsideFocusedPackagesWithReciprocalLicenseMarker: outside.filter(item => item.reciprocalLicenseMarker).length,
      customOrUnmatchedPackages: rows.filter(item => item.coverage === 'custom-or-unmatched').length},
    outsideFocusedLicenseExpressions: Object.fromEntries([...expressions].sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0)),
    unresolved: manifest.unresolved, packages: rows};
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  const [root, output] = process.argv.slice(2);
  if (!root || !output || process.argv.length !== 4) throw Error('Usage: node scripts/audit-source-coverage.mjs SOURCE_DIRECTORY NEW_REPORT.json');
  const [manifest, mapping] = await Promise.all(['SYSTEM-SOURCES.json', 'source-system-package-mapping.json'].map(name => fs.readFile(path.join(root, name))));
  const report = auditSourceCoverage(manifest, mapping);
  await fs.writeFile(output, JSON.stringify(report, null, 2) + '\n', {flag: 'wx'});
  console.log(JSON.stringify(report.summary));
}
