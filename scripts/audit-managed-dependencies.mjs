import fs from 'node:fs';
import path from 'node:path';
import {execFileSync} from 'node:child_process';
import {pathToFileURL} from 'node:url';

export function verifyAudit(value, expectedProject) {
  if (value?.version !== 1 || !Array.isArray(value.projects) || value.projects.length !== 1 ||
      path.resolve(value.projects[0].path ?? '') !== path.resolve(expectedProject)) throw Error('Missing or mismatched dependency audit coverage');
  function inspect(node) {
    if (!node || typeof node !== 'object') return;
    for (const [key, item] of Object.entries(node)) {
      if ((key === 'vulnerabilities' || key === 'problems') && (!Array.isArray(item) || item.length)) throw Error('Dependency advisories or audit failures require review');
      if (key === 'hasVulnerabilities' && item !== false) throw Error('Dependency advisories require review');
      inspect(item);
    }
  }
  inspect(value);
  return value;
}

function main() {
  const root = process.cwd();
  const projects = ['src/Aquarium.Linux/Aquarium.Linux.csproj', 'src/FishNet.Linux/FishNet.Linux.csproj',
    'src/FishTank.Linux/FishTank.Linux.csproj', 'src/Shoal.Utilities/Shoal.Utilities.csproj',
    'src/FishBowl.Corner.Core/FishBowl.Corner.Core.csproj', '.cache/fishbowl/FishBowl.Avalonia/FishBowl.Avalonia.csproj'];
  const pin = JSON.parse(fs.readFileSync('config/preview.json', 'utf8')).fishbowl.commit;
  if (execFileSync('git', ['-C', '.cache/fishbowl', 'rev-parse', 'HEAD'], {encoding: 'utf8'}).trim() !== pin) throw Error('FishBowl dependency audit requires the exact source pin');
  const dotnet = process.env.SHOAL_DOTNET || 'dotnet';
  const options = {encoding: 'utf8', timeout: 240000, maxBuffer: 16 * 1024 * 1024,
    env: {...process.env, DOTNET_CLI_UI_LANGUAGE: 'en', DOTNET_CLI_TELEMETRY_OPTOUT: '1', DOTNET_GENERATE_ASPNET_CERTIFICATE: 'false'}};
  const reports = [];
  for (const project of projects) {
    // An unavailable advisory service is a failed check, never a clean audit.
    execFileSync(dotnet, ['restore', project, '--force-evaluate', '-r', 'linux-x64', '--nologo',
      '-p:NuGetAudit=true', '-p:NuGetAuditMode=all', '-p:NuGetAuditLevel=low',
      '-p:TreatWarningsAsErrors=true'], options);
    const report = JSON.parse(execFileSync(dotnet, ['list', project, 'package', '--vulnerable', '--include-transitive', '--format', 'json'], options));
    reports.push(verifyAudit(report, path.join(root, project)));
    console.log('Audited managed dependencies: ' + project);
  }
  fs.mkdirSync('reports/security', {recursive: true});
  fs.writeFileSync('reports/security/managed-dependency-audit.json', JSON.stringify({reviewedUtc: new Date().toISOString(),
    scope: 'Known NuGet advisories for restored Linux managed/runtime dependencies; not an OS/native-package or application-security certification', reports}, null, 2) + '\n');
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) main();
