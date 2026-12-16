import {execFileSync} from 'node:child_process';
import {resolve} from 'node:path';
import {pathToFileURL} from 'node:url';

export function verifyManagedToolchain(sdk, runtimes) {
  const version=sdk.trim();
  if(!/^10\.0\.\d+$/.test(version))throw Error('A stable .NET 10 SDK is required; observed '+version);
  const installed=runtimes.split(/\r?\n/).flatMap(line=>{
    const match=/^Microsoft\.NETCore\.App (10\.0\.\d+) \[[^\r\n]+\]$/.exec(line.trim());
    return match?[match[1]]:[];
  });
  if(!installed.length)throw Error('The .NET 10 runtime required by build-time checks is unavailable');
  return {schemaVersion:1,sdkVersion:version,compatibleTestRuntimes:[...new Set(installed)],
    appDeployment:'self-contained-net10.0',unsupportedMajorRollForward:false};
}

if(process.argv[1]&&import.meta.url===pathToFileURL(resolve(process.argv[1])).href) {
  const options={encoding:'utf8',timeout:30000,maxBuffer:64*1024,
    env:{...process.env,DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'}};
  const sdk=execFileSync('dotnet',['--version'],options);
  const runtimes=execFileSync('dotnet',['--list-runtimes'],options);
  console.log(JSON.stringify(verifyManagedToolchain(sdk,runtimes),null,2));
}
