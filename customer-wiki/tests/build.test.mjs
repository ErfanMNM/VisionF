import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile, readdir, stat } from 'node:fs/promises';
import { resolve, dirname, extname, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
const dist=resolve(dirname(fileURLToPath(import.meta.url)),'../dist');
const walk=async p=>(await Promise.all((await readdir(p,{withFileTypes:true})).map(async e=>e.isDirectory()?walk(resolve(p,e.name)):resolve(p,e.name)))).flat();
test('all generated HTML links, hashes, local scripts and images resolve', async () => {
  const pdfSource=resolve(dist,'../../output/pdf/VisionF-Huong-dan-van-hanh.pdf');
  const hasPdf=await stat(pdfSource).then(s=>s.isFile()).catch(()=>false);
  if(process.env.WIKI_RELEASE==='1')assert.ok(hasPdf,'Final PDF is required for a release build');
  if(hasPdf){
    const source=await readFile(pdfSource), published=await readFile(resolve(dist,'downloads/VisionF-Huong-dan-van-hanh.pdf'));
    assert.equal(source.subarray(0,5).toString(),'%PDF-','Final artifact must be a PDF');
    assert.ok(source.equals(published),'Published PDF must match the latest approved artifact byte-for-byte');
    const resource=await readFile(resolve(dist,'tai-nguyen/index.html'),'utf8');
    assert.match(resource,/href="\/downloads\/VisionF-Huong-dan-van-hanh\.pdf"/,'Resource page must link the final PDF');
  }
  const files=(await walk(dist)).filter(p=>extname(p)==='.html'&&!p.includes(`${sep}simulator${sep}`));
  assert.ok(files.length>=20);
  for(const p of files) {
    const html=await readFile(p,'utf8');
    assert.match(html,/<html lang="vi">/);assert.match(html,/<title>[^<]+<\/title>/);assert.match(html,/<main id="main"/);
    const ids=[...html.matchAll(/\bid="([^"]+)"/g)].map(m=>m[1]);
    assert.equal(ids.length,new Set(ids).size,`Duplicate ids in ${p}`);
    for(const [,raw] of html.matchAll(/(?:href|src)="([^"]+)"/g)) {
      if(/^(https?:|mailto:|data:)/.test(raw))continue;
      const [path,hash]=raw.split('#');
      if(!path){assert.ok(ids.includes(hash),`Missing hash ${raw} in ${p}`);continue;}
      const pathname=decodeURIComponent(path.split('?')[0]);
      const target=resolve(pathname.startsWith('/')?dist:dirname(p),'.'+(pathname.startsWith('/')?pathname:'/'+pathname));
      assert.ok(target.startsWith(dist+sep)||target===dist,raw);
      const s=await stat(target).catch(()=>null);assert.ok(s,`Missing ${raw} in ${p}`);
      if(s.isDirectory())assert.ok(await stat(resolve(target,'index.html')).catch(()=>null),`Missing index ${raw}`);
    }
  }
});
test('public output excludes raw docs, office, credentials and build sources', async()=>{
  const files=await walk(dist);
  for(const p of files){
    assert.doesNotMatch(p,/appsettings|\.visionf-office|CONTEXT\.md|build\.mjs|wiki-content\.json|base-articles\.json|\.db$|\.jsonl$/i);
    if(['.html','.js','.mjs','.json'].includes(extname(p))){
      const text=await readFile(p,'utf8');
      assert.doesNotMatch(text,/SeedAdminPassword|BEGIN (RSA |EC )?PRIVATE KEY|[0-9]{8,12}:[A-Za-z0-9_-]{30,}|D:\\\\DuAn/i,`Forbidden public material ${p}`);
    }
  }
});
