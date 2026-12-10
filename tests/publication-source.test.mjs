import {test} from 'node:test';
import assert from 'node:assert/strict';
import {mkdtempSync, mkdirSync, writeFileSync, rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join, dirname, basename, resolve} from 'node:path';
import {execFileSync} from 'node:child_process';
import {verifyImageSource} from '../scripts/publication-source.mjs';

test('publication tag permits later documentation but refuses changed image code', () => {
  const root=mkdtempSync(join(tmpdir(),'shoal-source-'));
  const git=args=>execFileSync('git',['-c','safe.directory='+root.replaceAll('\\','/'),'-c','user.name=Fixture','-c','user.email=fixture@example.invalid',...args],{cwd:root,encoding:'utf8',stdio:['ignore','pipe','pipe']});
  try {
    git(['init']);
    mkdirSync(join(root,'src'));
    writeFileSync(join(root,'src/app.txt'),'image code\n');
    git(['add','.']);git(['commit','-m','Build source']);
    const built=git(['rev-parse','HEAD']).trim();
    writeFileSync(join(root,'README.md'),'Reviewed evidence\n');
    git(['add','.']);git(['commit','-m','Document evidence']);
    const documented=git(['rev-parse','HEAD']).trim();
    verifyImageSource(built,documented,documented,git);
    mkdirSync(join(root,'scripts'));
    for (const file of ['LICENSE','LICENSING.md','scripts/audit-managed-dependencies.mjs']) {
      const previous=git(['rev-parse','HEAD']).trim();
      writeFileSync(join(root,file),'different packaged grant or build security gate\n');
      git(['add','.']);git(['commit','-m','Change packaged license or security input']);
      const current=git(['rev-parse','HEAD']).trim();
      assert.throws(()=>verifyImageSource(previous,current,current,git));
    }
    const beforeOverlay=git(['rev-parse','HEAD']).trim();
    writeFileSync(join(root,'scripts/apply-fishbowl-corner.py'),'different runtime overlay\n');
    git(['add','.']);git(['commit','-m','Changed runtime overlay verifier']);
    const overlayChanged=git(['rev-parse','HEAD']).trim();
    assert.throws(()=>verifyImageSource(beforeOverlay,overlayChanged,overlayChanged,git));
    writeFileSync(join(root,'src/app.txt'),'changed code\n');
    git(['add','.']);git(['commit','-m','Different image']);
    const changed=git(['rev-parse','HEAD']).trim();
    assert.throws(()=>verifyImageSource(built,changed,changed,git));
    assert.throws(()=>verifyImageSource(built,changed,documented,git));
  } finally {
    assert.equal(dirname(resolve(root)),resolve(tmpdir()));
    assert.match(basename(root),/^shoal-source-/);
    rmSync(root,{recursive:true,force:true});
  }
});

