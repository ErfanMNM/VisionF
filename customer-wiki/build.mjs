import { readFile, writeFile, mkdir, copyFile, stat, rm } from 'node:fs/promises';
import { dirname, resolve, extname, relative, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { renderSite } from './render.mjs';

export const root = dirname(fileURLToPath(import.meta.url));
const repo = resolve(root, '..');
export const dist = resolve(root, 'dist');
const exists = async p => { try { return (await stat(p)).isFile(); } catch { return false; } };
const json = async p => JSON.parse(await readFile(p, 'utf8'));
const base = await json(resolve(root, 'content/base-articles.json'));
const merged = new Map(base.articles.map(a => [a.id, a]));
const handbookPath = resolve(repo, 'docs/handbook/wiki-content.json');
let handbookCount = 0;
if (await exists(handbookPath)) {
  const handbook = await json(handbookPath);
  if (!Array.isArray(handbook.articles)) throw new Error('Handbook must contain articles[].');
  for (const a of handbook.articles) {
    if (!a.id || !a.title || !Array.isArray(a.sections)) throw new Error('Invalid handbook article schema.');
    merged.set(a.id, a);
    handbookCount++;
  }
}
const articles = [...merged.values()];
const ids = new Set();
for (const a of articles) {
  if (!/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(a.id) || ids.has(a.id)) throw new Error(`Invalid/duplicate article id: ${a.id}`);
  ids.add(a.id);
  if (!a.title || !a.summary || !a.category || !Array.isArray(a.sections) || !a.sections.length) throw new Error(`Incomplete article ${a.id}`);
  const sections = new Set();
  a.sections.forEach((s, i) => {
    s.id ||= `muc-${i + 1}`;
    if (!/^[a-z0-9-]+$/.test(s.id) || sections.has(s.id)) throw new Error(`Invalid/duplicate section ${a.id}/${s.id}`);
    sections.add(s.id);
  });
}
// Verified isolated output only; the simulator SOURCE is a sibling and is never removed.
if (dist !== resolve(repo, 'customer-wiki/dist') || !dist.startsWith(root + sep)) throw new Error('Unsafe build output.');
await rm(dist, { recursive: true, force: true });
await mkdir(dist, { recursive: true });
await mkdir(resolve(dist, 'assets'), { recursive: true });
for (const name of ['tokens.css', 'base.css', 'wiki.css', 'wiki.js', 'search.mjs', 'favicon.svg']) {
  await copyFile(resolve(root, 'assets', name), resolve(dist, 'assets', name));
}
// Only images explicitly referenced by approved articles can enter public output.
const imageRoots = [resolve(repo, 'docs/handbook'), resolve(root, 'content')];
for (const a of articles) for (const s of a.sections) if (s.image) {
  const img = typeof s.image === 'string' ? { src: s.image, alt: s.title } : s.image;
  const source = resolve(repo, img.src);
  if (!imageRoots.some(dir => source.startsWith(dir + sep)) || !['.png', '.jpg', '.jpeg', '.webp', '.svg'].includes(extname(source).toLowerCase())) throw new Error(`Unsafe image source in ${a.id}`);
  const name = `${a.id}-${s.id}${extname(source).toLowerCase()}`;
  await copyFile(source, resolve(dist, 'assets', name));
  s.image = { ...img, src: `/assets/${name}` };
}
const flags = { simulator: await exists(resolve(root, 'simulator/index.html')), pdf: await exists(resolve(repo, 'output/pdf/VisionF-Huong-dan-van-hanh.pdf')) };
const simulatorRuntime = ['index.html', 'engine.js', 'ui.js', 'simulator.css', 'tokens.css', 'base.css'];
if (flags.simulator) {
  await mkdir(resolve(dist, 'simulator'), { recursive: true });
  for (const name of simulatorRuntime) await copyFile(resolve(root, 'simulator', name), resolve(dist, 'simulator', name));
}
if (flags.pdf) {
  await mkdir(resolve(dist, 'downloads'), { recursive: true });
  await copyFile(resolve(repo, 'output/pdf/VisionF-Huong-dan-van-hanh.pdf'), resolve(dist, 'downloads/VisionF-Huong-dan-van-hanh.pdf'));
}
const files = renderSite(articles, flags);
for (const [path, html] of files) {
  const target = resolve(dist, path);
  await mkdir(dirname(target), { recursive: true });
  await writeFile(target, html, 'utf8');
}
// This index contains public prose only, never the original source/configuration files.
const index = articles.map(a => ({ id: a.id, title: a.title, category: a.category, summary: a.summary, roles: a.roles || [], keywords: a.keywords || [], text: a.sections.map(s => [s.title, ...(s.paragraphs || []), ...(s.steps || []), ...(s.bullets || []), s.note || '', s.warning || '', ...(s.table?.headers || []), ...(s.table?.rows || []).flat()].join(' ')).join(' ') }));
await writeFile(resolve(dist, 'assets/search-index.json'), JSON.stringify(index));
await writeFile(resolve(dist, '_headers'), '/*\n  X-Content-Type-Options: nosniff\n  Referrer-Policy: strict-origin-when-cross-origin\n  X-Frame-Options: DENY\n  Content-Security-Policy: default-src \'self\'; script-src \'self\'; style-src \'self\'; img-src \'self\' data:; font-src \'self\'; connect-src \'self\'; frame-ancestors \'none\'; base-uri \'self\'; form-action \'self\'\n/assets/*\n  Cache-Control: public, max-age=3600\n');
await writeFile(resolve(dist, 'robots.txt'), 'User-agent: *\nAllow: /\n');
const report = { generatedAt: new Date().toISOString(), articles: articles.length, handbookArticles: handbookCount, pages: files.size, ...flags, output: relative(repo, dist) };
await writeFile(resolve(root, 'build-report.json'), JSON.stringify(report, null, 2));
console.log(JSON.stringify(report, null, 2));
