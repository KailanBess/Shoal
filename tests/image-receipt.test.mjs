import {test} from 'node:test';
import assert from 'node:assert/strict';
import {mkdtemp,writeFile,rm,symlink} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import {join,dirname,resolve} from 'node:path';
import {createHash} from 'node:crypto';
import {verifyImageMetadata,buildReceipt} from '../scripts/write-image-receipt.mjs';

test('small evidence receipt binds actual bytes without inventing acceptance',async()=>{
  const root=await mkdtemp(join(tmpdir(),'shoal-image-receipt-'));
  const filename='shoal-2026.12.15-x86_64.iso', bytes=Buffer.from('generated image integrity fixture\n');
  const sha=createHash('sha256').update(bytes).digest('hex');
  const sums=`${sha}  ${filename}\n`;
  try {
    await writeFile(join(root,filename),bytes);await writeFile(join(root,'SHA256SUMS'),sums);
    const image=await verifyImageMetadata(root);
    assert.deepEqual(image,{file:filename,bytes:bytes.length,sha256:sha});
    const receipt=buildReceipt('0.1.0-preview.3','a'.repeat(40),image);
    assert.equal(receipt.vmBoot,'not-tested');assert.equal(receipt.installedSystem,'not-tested');
    assert.equal(receipt.hardware,'not-tested');assert.equal(receipt.signing,'unsigned');
    await writeFile(join(root,filename),'altered image bytes');
    await assert.rejects(verifyImageMetadata(root),/differ/);
    await writeFile(join(root,filename),bytes);
    for(const invalid of [sums+sums,sums.replace(filename,'../'+filename),sums.replace(sha,'0'.repeat(64))]) {
      await writeFile(join(root,'SHA256SUMS'),invalid);await assert.rejects(verifyImageMetadata(root));
    }
    await writeFile(join(root,'SHA256SUMS'),sums);
    if(process.platform!=='win32') {
      await rm(join(root,filename));await symlink('SHA256SUMS',join(root,filename));
      await assert.rejects(verifyImageMetadata(root),/Unsafe/);
    }
    assert.throws(()=>buildReceipt('preview','main',image));
  } finally {
    assert.equal(dirname(resolve(root)),resolve(tmpdir()));
    await rm(root,{recursive:true,force:true});
  }
});
