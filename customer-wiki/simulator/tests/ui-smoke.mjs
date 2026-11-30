import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '..');
let puppeteer;
for (const base of [join(root, 'noop.cjs'), process.env.APPDATA && join(process.env.APPDATA, 'npm', 'noop.cjs')].filter(Boolean)) {
  try { const require = createRequire(base); puppeteer = (await import(pathToFileURL(require.resolve('puppeteer-core')).href)).default; break; } catch (_) {}
}
if (process.env.SIM_PUPPETEER_MODULE) puppeteer = (await import(pathToFileURL(resolve(process.env.SIM_PUPPETEER_MODULE)).href)).default;
assert(puppeteer, 'Install puppeteer-core locally, or set SIM_PUPPETEER_MODULE to its module file.');
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe', '/usr/bin/chromium', '/usr/bin/google-chrome'].find(existsSync);
assert(chrome, 'Set CHROME_PATH to an installed Chromium browser.');
const browser = await puppeteer.launch({ executablePath: chrome, headless: true });
const results = []; const errors = []; const remote = [];
const evidence = join(root, '.hallmark', 'verification'); mkdirSync(evidence, { recursive: true });
try {
  const page = await browser.newPage(); await page.setViewport({ width: 1440, height: 1000 });
  page.on('pageerror', e => errors.push(e.message));
  page.on('request', r => { if (/^https?:/.test(r.url()) && !r.url().startsWith('http://127.0.0.1:8766/')) remote.push(r.url()); });
  await page.goto(pathToFileURL(join(root, 'index.html')).href, { waitUntil: 'load' });
  await page.waitForFunction(() => !!window.simulatorDebug);
  const snapshot = () => page.evaluate(() => window.simulatorDebug.snapshot());
  const click = id => page.click('#' + id);
  const scenario = async name => { await page.select('#scenario', name); };
  const finish = () => page.evaluate(() => { let n = 0; while (!document.querySelector('#step').disabled && n++ < 200) document.querySelector('#step').click(); if (n >= 200) throw new Error('Scenario did not terminate'); });
  await finish(); let state = await snapshot();
  assert.deepEqual(state.app, { total: 4, pass: 4, fail: 0 }); assert.equal(state.po.status, 'Completed'); assert(state.checkee.every(q => q.status === 'Sent')); results.push('normal: local Pass, durable completion, separate Checkee Sent');
  await scenario('duplicate'); await finish(); state = await snapshot(); assert.equal(state.app.fail, 1); assert.equal(state.passWrites.length, 2); results.push('duplicate: no second Pass datagram');
  for (const name of ['not-in-po', 'invalid', 'noread']) { await scenario(name); await finish(); state = await snapshot(); assert(state.app.fail >= 1); results.push(name + ': rejected outcome and App counters'); }
  for (const name of ['plc-reject', 'ack-unknown']) { await scenario(name); await finish(); state = await snapshot(); assert.equal(state.app.pass, 2); assert.equal(state.passWrites.length, 2); assert.equal(state.suspended, false); assert.equal(state.app.fail, 1); results.push(name + ': local Pass consumed, duplicate, no auto halt'); }
  await scenario('offline'); await finish(); state = await snapshot(); assert(state.checkee.every(q => q.status === 'Pending')); await click('network'); await click('sync'); state = await snapshot(); assert(state.checkee.every(q => q.status === 'Sent')); results.push('offline: Pending recovers on explicit network and send cycle');
  await scenario('checkee-retry'); await finish(); state = await snapshot(); assert(state.checkee.some(q => q.status === 'Failed')); assert(state.checkee.some(q => q.status === 'Unknown')); await click('retry'); page.once('dialog', d => d.accept()); await click('unknown-retry'); state = await snapshot(); assert(state.checkee.every(q => q.status === 'Sent')); assert.equal(state.app.pass, 3); results.push('Checkee Failed/Unknown recovery does not resend PLC or change Pass');
  await scenario('db-fault'); await finish(); state = await snapshot(); assert(state.suspended); assert.equal(state.po.rows.filter(r => r.scanned).length, 0); await click('repair'); await finish(); state = await snapshot(); assert.equal(state.suspended, false); assert.equal(state.po.rows.filter(r => r.scanned).length, 2); results.push('DB fault: suspended intake, replay, resume without duplicate Pass');
  for (const name of ['no-po', 'plc-offline']) { await scenario(name); await finish(); state = await snapshot(); assert.equal(state.app.pass, 0); assert.equal(state.passWrites.length, 0); results.push(name + ': no Pass'); }
  await scenario('normal'); await finish(); const before = await snapshot(); await click('reset-plc'); state = await snapshot(); assert.equal(state.plc.total, 0); assert.deepEqual(state.app, before.app); assert.deepEqual(state.po, before.po); await click('plc-snapshot'); assert.equal(await page.$eval('#plc-total', e => e.textContent), '—'); results.push('PLC reset/snapshot do not alter App or PO');
  await click('restart'); state = await snapshot(); assert.equal(state.app.total, 0); assert.equal(state.po.rows.filter(r => r.scanned).length, 4); results.push('graceful restart resets App and retains durable PO');
  await scenario('duplicate'); assert.equal(await page.$eval('#plc-snapshot', e => e.checked), true); assert.equal(await page.$eval('#plc-total', e => e.textContent), '0'); await click('plc-snapshot'); await click('reset'); assert.equal(await page.$eval('#plc-snapshot', e => e.checked), true); assert.equal(await page.$eval('#plc-total', e => e.textContent), '0'); results.push('scenario/reset keep PLC snapshot checkbox and displayed snapshot synchronized');
  await scenario('normal'); await click('start'); await page.waitForFunction(() => document.querySelector('#pause').disabled === false); await click('pause'); const paused = await snapshot(); await new Promise(r => setTimeout(r, 950)); assert.deepEqual(await snapshot(), paused); results.push('start/pause freezes logical state');
  await page.$eval('#speed', e => { e.value = '3'; e.dispatchEvent(new Event('input')); }); assert.equal(await page.$eval('#speed-value', e => e.textContent), '3×'); results.push('speed control updates');
  await page.type('#inject-code', '<img src=x onerror=alert(1)>'); await page.$eval('#inject-form', f => f.requestSubmit()); await finish(); assert.equal(await page.$eval('#current-code', e => e.textContent), '<img src=x onerror=alert(1)>'); assert.equal(await page.$eval('#current-code img', e => e).catch(() => null), null); results.push('raw input rendered as text, no injected HTML');
  for (const width of [320, 375, 768, 1280, 1440, 1920]) { await page.setViewport({ width, height: 1000 }); assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'overflow at ' + width); } results.push('responsive: no horizontal overflow at 320–1920');
  await page.setViewport({ width:320,height:900 }); assert(await page.$eval('.mobile-production-line .machine-label', e => parseFloat(getComputedStyle(e).fontSize) * e.getScreenCTM().a >= 11)); results.push('mobile conveyor has readable station labels at 320px');
  await page.emulateMediaFeatures([{ name: 'prefers-reduced-motion', value: 'reduce' }]); assert(await page.$eval('#product', e => parseFloat(getComputedStyle(e).transitionDuration) <= 0.00001)); results.push('reduced motion removes perceptible product animation');
  await scenario('ack-unknown'); await finish(); await page.setViewport({width:1440,height:1000}); await page.screenshot({path:join(evidence,'simulator-desktop.png'),fullPage:true}); await page.setViewport({width:375,height:900}); await page.screenshot({path:join(evidence,'simulator-mobile.png'),fullPage:true});
  await page.setOfflineMode(true); await page.reload({ waitUntil:'load' }); await page.waitForFunction(() => !!window.simulatorDebug); results.push('file:// page reloads with browser offline');
  assert.deepEqual(errors, []); assert.deepEqual(remote, []); results.push('zero page exceptions and zero external HTTP requests');
  const report = { timestamp: new Date().toISOString(), passed: results.length, checks: results, errors, remoteRequests: remote };
  writeFileSync(join(evidence,'ui-results.json'), JSON.stringify(report,null,2)); console.log(JSON.stringify(report,null,2));
} finally { await browser.close(); }
