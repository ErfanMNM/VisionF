'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const { runInThisContext } = require('node:vm');
// The repository root declares type=module. Execute this browser-compatible UMD
// source with an explicit CommonJS module without changing shared package files.
const enginePath = join(__dirname, '..', 'engine.js');
const engineModule = { exports: {} };
runInThisContext('(function(module) {\n' + readFileSync(enginePath, 'utf8') + '\n})', { filename: enginePath })(engineModule);
const { Simulation, SCENARIOS, CODES, hasStructure, extractSerial } = engineModule.exports;

// These assertions describe visible business outcomes. No wall-clock timings,
// network requests, device connections, production files, or random data.
function finish(sim) {
  let steps = 0;
  while (!sim.isFinished()) {
    assert.ok(++steps <= 200, 'Scenario must finish in a bounded number of logical phases');
    assert.equal(sim.step(), true, 'Healthy scenario advances without an intake suspension');
  }
  return sim;
}

test('normal flow completes the synthetic PO and keeps Checkee ACK separate from legacy activation', () => {
  const sim = finish(new Simulation('normal'));
  assert.equal(sim.po.status, 'Completed');
  assert.deepEqual(sim.app, { total: 4, pass: 4, fail: 0 });
  assert.equal(sim.passWrites.length, 4);
  assert.equal(sim.history.length, 4);
  assert.equal(sim.counts().scanned, 4);
  assert.equal(sim.counts().activated, 0);
  assert.equal(sim.checkee.filter(q => q.status === 'Sent').length, 4);
  assert.equal(sim.suspended, false);
});

test('immediate duplicate is rejected before any database flush', () => {
  const sim = new Simulation();
  const first = sim.scan(CODES[0]);
  assert.equal(first.outcome, 'Pass');
  assert.equal(sim.counts().ram, 1);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.history.length, 0);
  assert.equal(sim.scan(CODES[0]).outcome, 'Duplicate');
  assert.equal(sim.passWrites.length, 1);
  assert.equal(sim.failWrites.length, 1);
  assert.deepEqual(sim.app, { total: 2, pass: 1, fail: 1 });
  assert.equal(sim.flush(), true);
  assert.equal(sim.history.length, 2, 'Every scan attempt has its own history event');
  assert.equal(sim.counts().processed, 1, 'Duplicate does not consume a second PO row');
  assert.equal(sim.checkee.length, 1, 'Only the accepted attempt becomes eligible to send');
});

test('full CodeContent is ordinal and case sensitive, rather than projected to its serial', () => {
  const sim = new Simulation();
  const caseVariant = CODES[0].replace('SIM-A01', 'SIM-a01');
  const originVariant = CODES[0].replace('example.com', 'other.example.com');
  assert.equal(hasStructure(caseVariant), true);
  assert.equal(hasStructure(originVariant), true);
  assert.equal(sim.scan(caseVariant).outcome, 'InvalidForOrder');
  assert.equal(sim.scan(originVariant).outcome, 'InvalidForOrder');
  assert.equal(sim.scan(CODES[0]).outcome, 'Pass');
  assert.equal(sim.po.rows[0].code, CODES[0]);
  assert.equal(sim.passWrites.length, 1);
});

test('the same exact CodeContent remains independently eligible in another PO simulation', () => {
  const first = new Simulation();
  first.scan(CODES[0]);
  first.flush();
  const other = new Simulation();
  other.po.orderNo = 'PO-MAU-OTHER';
  assert.equal(other.scan(CODES[0]).outcome, 'Pass');
  assert.equal(first.scan(CODES[0]).outcome, 'Duplicate');
});

test('invalid structure is distinct from valid code outside the PO and never consumes a row', () => {
  const sim = new Simulation();
  const invalid = sim.scan(CODES[0] + ' ');
  const outside = sim.scan('https://example.com/01/8931234567892/21/OUTSIDE');
  assert.equal(invalid.outcome, 'InvalidStructure');
  assert.equal(invalid.code, CODES[0] + ' ', 'Raw whitespace is preserved, not normalized away');
  assert.equal(outside.outcome, 'InvalidForOrder');
  sim.flush();
  assert.equal(sim.counts().ram, 0);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.passWrites.length, 0);
  assert.equal(sim.checkee.length, 0);
});

test('NoRead and FAIL recognition ignores case without rewriting original camera content', () => {
  const sim = new Simulation();
  for (const code of ['NoRead', 'noREAD', 'fail', ' FAIL ']) {
    const event = sim.scan(code);
    assert.equal(event.outcome, 'NoRead');
    assert.equal(event.code, code);
    assert.equal(sim.failWrites.at(-1).value, 0);
  }
  sim.flush();
  assert.equal(sim.app.fail, 4);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.passWrites.length, 0);
});

for (const ack of ['reject', 'unknown']) {
  test(`PLC ${ack} preserves local Pass and consumed identity without automatic Pass resend or halt`, () => {
    const sim = new Simulation();
    const event = sim.scan(CODES[0], { ack });
    assert.equal(event.outcome, 'Pass');
    assert.equal(event.accepted, true);
    assert.equal(event.route, 'hold', 'Physical product is held for reconciliation');
    assert.equal(sim.suspended, false, 'PLC ACK failure alone does not suspend persistence intake');
    assert.equal(sim.scan(CODES[0]).outcome, 'Duplicate');
    assert.equal(sim.scan(CODES[1]).outcome, 'Pass', 'Another eligible product can still be processed');
    sim.flush();
    sim.sync();
    assert.equal(sim.passWrites.filter(w => w.code === CODES[0]).length, 1);
    assert.equal(sim.history.find(h => h.code === CODES[0]).outcome, 'Pass');
    assert.equal(sim.history.find(h => h.code === CODES[0]).plc, ack === 'reject' ? 'Rejected' : 'Unknown');
    assert.equal(sim.counts().processed, 2);
    assert.equal(sim.counts().activated, 0);
  });
}

test('history/outbox durability precedes PO durability and Checkee eligibility', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  assert.equal(sim.sync(), 0);
  assert.equal(sim.checkee.length, 0);
  sim.flush('history');
  assert.equal(sim.history.length, 1);
  assert.equal(sim.outbox.filter(o => !o.applied).length, 1);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.sync(), 0);
  sim.flush('po');
  assert.equal(sim.counts().processed, 1);
  assert.equal(sim.outbox.filter(o => !o.applied).length, 0);
  assert.equal(sim.checkee[0].status, 'Pending');
  assert.equal(sim.sync(), 1);
  assert.equal(sim.checkee[0].status, 'Sent');
});

test('final PO auto-completion waits for the durable PO commit', () => {
  const sim = new Simulation();
  for (const code of CODES) sim.scan(code);
  assert.equal(sim.counts().ram, 4);
  assert.equal(sim.po.status, 'Running');
  sim.flush('history');
  assert.equal(sim.po.status, 'Running');
  sim.flush('po');
  assert.equal(sim.po.status, 'Completed');
  assert.equal(sim.sync(), 4, 'The admitted sending session includes the final accepted code');
});

test('offline Checkee leaves local camera/PLC processing usable and Pending recovers after network restoration', () => {
  const sim = finish(new Simulation('offline'));
  assert.equal(sim.app.pass, 2);
  assert.equal(sim.counts().processed, 2);
  assert.equal(sim.suspended, false);
  assert.equal(sim.checkee.every(q => q.status === 'Pending'), true);
  assert.equal(sim.checkee.every(q => q.attempts >= 1), true);
  const writes = sim.passWrites.length;
  sim.setNetwork(true);
  assert.equal(sim.sync(), 2);
  assert.equal(sim.checkee.every(q => q.status === 'Sent'), true);
  assert.equal(sim.passWrites.length, writes, 'Sending retry never sends another PLC Pass');
  assert.equal(sim.counts().activated, 0);
});

test('Checkee business rejection requires explicit retry and retains earlier attempt evidence', () => {
  const sim = new Simulation();
  sim.scan(CODES[0], { checkee: 'reject' });
  sim.flush();
  sim.sync();
  assert.equal(sim.checkee[0].status, 'Failed');
  assert.equal(sim.sync(), 0);
  assert.equal(sim.checkee[0].attempts, 1, 'Failed is not automatically retried');
  sim.retryCheckee();
  assert.equal(sim.sync(), 1);
  assert.equal(sim.checkee[0].attempts, 2);
  assert.deepEqual(sim.sendHistory.map(h => h.status), ['Failed', 'Sent']);
  assert.equal(sim.history[0].outcome, 'Pass');
  assert.equal(sim.passWrites.length, 1);
  assert.equal(sim.counts().activated, 0);
});

test('Checkee transport timeout retries Pending, while Unknown requires explicit reconciliation', () => {
  const sim = new Simulation();
  sim.scan(CODES[0], { checkee: 'timeout' });
  sim.scan(CODES[1], { checkee: 'unknown' });
  sim.flush();
  sim.sync();
  assert.deepEqual(sim.checkee.map(q => q.status), ['Pending', 'Unknown']);
  sim.retryCheckee();
  assert.equal(sim.checkee[1].status, 'Unknown', 'Routine retry does not release Unknown');
  assert.equal(sim.sync(), 1);
  assert.equal(sim.checkee[1].attempts, 1);
  sim.retryCheckee(true);
  assert.equal(sim.sync(), 1);
  assert.deepEqual(sim.checkee.map(q => q.status), ['Sent', 'Sent']);
  assert.equal(sim.history.every(h => h.outcome === 'Pass'), true);
});

test('Checkee payload projection decodes the serial once and leaves source CodeContent unchanged', () => {
  const raw = 'https://example.com/01/8931234567892/21/SIM-%2541?source=demo#camera';
  assert.equal(hasStructure(raw), true);
  assert.equal(extractSerial(raw), 'SIM-%41');
  const sim = new Simulation();
  sim.po.rows[0].code = raw;
  sim.scan(raw);
  sim.flush();
  sim.sync();
  assert.equal(sim.history[0].code, raw);
  assert.equal(sim.po.rows[0].code, raw);
  assert.equal(sim.sendHistory[0].serial, 'SIM-%41');
  assert.equal(sim.sendHistory[0].gtin, '8931234567892', 'Source GTIN is not padded');
  assert.equal(sim.sendHistory[0].fromIndex, 0);
  assert.equal(sim.sendHistory[0].toIndex, 0);
});

test('a historical Checkee queue cannot send without the matching admitted PO session', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  sim.flush();
  sim.sendingSession = null;
  assert.equal(sim.sync(), 0);
  assert.equal(sim.checkee[0].attempts, 0);
  sim.sendingSession = { orderNo: sim.po.orderNo, created: 'wrong-created-identity' };
  assert.equal(sim.sync(), 0);
  assert.equal(sim.checkee[0].status, 'Pending');
});

test('legacy ActivatedUtc blocks duplicate without inventing scan time or new Checkee eligibility', () => {
  const sim = new Simulation();
  sim.po.rows[0].activated = true;
  assert.equal(sim.counts().processed, 1);
  assert.equal(sim.counts().scanned, 0);
  assert.equal(sim.scan(CODES[0]).outcome, 'Duplicate');
  sim.flush();
  assert.equal(sim.counts().processed, 1);
  assert.equal(sim.counts().scanned, 0);
  assert.equal(sim.checkee.length, 0);
  assert.equal(sim.passWrites.length, 0);
});

test('a crash before the first durable commit can lose the accepted RAM tail', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  assert.equal(sim.counts().ram, 1);
  assert.equal(sim.history.length, 0);
  assert.equal(sim.passWrites.length, 1);
  assert.equal(sim.restart(true), true);
  assert.equal(sim.counts().ram, 0);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.history.length, 0);
  assert.equal(sim.buffer.length, 0);
  assert.deepEqual(sim.app, { total: 0, pass: 0, fail: 0 });
  assert.equal(sim.passWrites.length, 1, 'The physical attempt remains an observation to reconcile');
});

test('startup replays durable outbox before permitting the same code to Pass again', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  sim.flush('history');
  assert.equal(sim.counts().scanned, 0);
  assert.equal(sim.restart(true), true);
  assert.equal(sim.counts().scanned, 1);
  assert.equal(sim.outbox.every(o => o.applied), true);
  assert.equal(sim.checkee[0].status, 'Pending');
  assert.equal(sim.scan(CODES[0]).outcome, 'Duplicate');
  assert.equal(sim.passWrites.length, 1);
});

test('repeated replay preserves idempotent history, PO progress, and an existing Checkee Sent result', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  sim.flush();
  sim.sync();
  const sendEvidence = JSON.stringify(sim.sendHistory);
  assert.equal(sim.restart(), true);
  assert.equal(sim.restart(true), true);
  sim.flush();
  sim.sync();
  assert.equal(sim.history.length, 1);
  assert.equal(sim.counts().processed, 1);
  assert.equal(sim.checkee.length, 1);
  assert.equal(sim.checkee[0].status, 'Sent');
  assert.equal(JSON.stringify(sim.sendHistory), sendEvidence);
  assert.deepEqual(sim.app, { total: 0, pass: 0, fail: 0 });
});

test('missing captured PO row makes replay fail closed without enabling Checkee', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  sim.flush('history');
  sim.po.rows = sim.po.rows.filter(r => r.code !== CODES[0]);
  assert.equal(sim.restart(true), false);
  assert.equal(sim.suspended, true);
  assert.equal(sim.history.length, 1);
  assert.equal(sim.outbox.filter(o => !o.applied).length, 1);
  assert.equal(sim.checkee.length, 0);
  assert.equal(sim.scan(CODES[1]), null);
});

test('database fault retains admitted batch and recovery enables sending only after durable repair', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  sim.dbHealthy = false;
  assert.equal(sim.flush(), false);
  assert.equal(sim.suspended, true);
  assert.equal(sim.buffer.length, 1);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.scan(CODES[1]), null);
  assert.equal(sim.sync(), 0);
  assert.equal(sim.repairDb(), true);
  assert.equal(sim.suspended, false);
  assert.equal(sim.buffer.length, 0);
  assert.equal(sim.history.length, 1);
  assert.equal(sim.counts().processed, 1);
  assert.equal(sim.sync(), 1);
});

test('capacity one reserves the admitted product and blocks the next before any extra PLC command', () => {
  const sim = new Simulation('normal', { capacity: 1 });
  assert.equal(sim.scan(CODES[0]).outcome, 'Pass');
  assert.equal(sim.suspended, true);
  assert.equal(sim.scan(CODES[1]), null);
  assert.equal(sim.app.total, 1);
  assert.equal(sim.passWrites.length, 1);
  assert.equal(sim.po.rows[1].consumed, false);
  assert.equal(sim.flush(), true);
  assert.equal(sim.suspended, false);
  assert.equal(sim.scan(CODES[1]).outcome, 'Pass');
});

test('bounded capacity includes unpublished PLC callbacks and durable outbox awaiting the PO commit', () => {
  const sim = new Simulation('normal', { capacity: 1 });
  sim.step(); // Feed product.
  sim.step(); // RAM consumes, PLC callback has not completed.
  assert.equal(sim.counts().ram, 1);
  assert.equal(sim.passWrites.length, 0);
  assert.equal(sim.scan(CODES[1]), null, 'The unpublished reservation occupies the only slot');
  sim.step(); // The admitted callback can finish despite intake suspension.
  assert.equal(sim.passWrites.length, 1);
  sim.flush('history');
  assert.equal(sim.buffer.length, 0);
  assert.equal(sim.history.length, 1);
  assert.equal(sim.scan(CODES[1]), null, 'Commit 1 does not prematurely release the accepted outbox reservation');
  assert.equal(sim.checkee.length, 0);
  sim.flush('po');
  assert.equal(sim.suspended, false);
  assert.equal(sim.counts().processed, 1);
  assert.equal(sim.scan(CODES[1]).outcome, 'Pass');
});

test('no running PO skips ordinary PLC results but still classifies invalid structure and NoRead first', () => {
  const sim = new Simulation('no-po');
  assert.equal(sim.scan(CODES[0]).outcome, 'NoProductionOrder');
  assert.equal(sim.passWrites.length, 0);
  assert.equal(sim.failWrites.length, 0);
  assert.equal(sim.scan('plain-invalid').outcome, 'InvalidStructure');
  assert.equal(sim.failWrites.length, 0, 'Invalid structure without a running PO skips PLC');
  assert.equal(sim.scan('fail').outcome, 'NoRead');
  assert.equal(sim.failWrites.length, 1, 'Connected worker sends Fail for the explicit read-error token');
  sim.flush();
  assert.equal(sim.history.length, 3);
  assert.equal(sim.counts().processed, 0);
  assert.equal(sim.checkee.length, 0);
});

test('PLC connection guard precedes parsing and PO consumption', () => {
  const sim = new Simulation('plc-offline');
  assert.equal(sim.plc.snapshotAvailable, false);
  assert.equal(sim.plcDisplay(), null, 'Disconnected PLC has no valid display snapshot');
  assert.equal(sim.scan(CODES[0]).outcome, 'PlcError');
  assert.equal(sim.scan('plain-invalid').outcome, 'PlcError');
  assert.equal(sim.counts().ram, 0);
  assert.equal(sim.passWrites.length, 0);
  assert.equal(sim.failWrites.length, 0);
  sim.flush();
  assert.equal(sim.checkee.length, 0);
  assert.equal(sim.counts().processed, 0);
  sim.plcConnected = true;
  assert.equal(sim.scan(CODES[0]).outcome, 'Pass', 'Connection failure did not consume the original code');
});

test('same order number with another CreatedUtc is excluded from both sending and manual retry', () => {
  const sim = new Simulation();
  sim.scan(CODES[0]);
  sim.flush();
  const stale = { ...sim.checkee[0], id: 'STALE-OTHER-CREATED', created: '2025-01-01T00:00:00Z' };
  sim.checkee.push(stale);
  assert.equal(sim.sync(), 1);
  assert.equal(stale.status, 'Pending');
  assert.equal(stale.attempts, 0);
  stale.status = 'Failed';
  sim.retryCheckee();
  assert.equal(stale.status, 'Failed');
  stale.status = 'Unknown';
  sim.retryCheckee(true);
  assert.equal(stale.status, 'Unknown');
  assert.equal(sim.sendHistory.some(h => h.id === stale.id), false);
});

test('graceful restart drains each in-flight phase without losing or duplicating a PLC Pass', () => {
  for (let phase = 0; phase <= 7; phase++) {
    const sim = new Simulation();
    for (let step = 0; step < phase; step++) assert.equal(sim.step(), true);
    assert.equal(sim.restart(), true, `Drain at phase ${phase}`);
    finish(sim);
    assert.equal(sim.passWrites.length, 4, `Exactly one Pass per product after restart at phase ${phase}`);
    assert.equal(sim.history.length, 4, `No missing or duplicate durable attempt at phase ${phase}`);
    assert.equal(sim.counts().processed, 4);
    assert.equal(sim.po.status, 'Completed');
  }
});

test('restart of a completed PO does not automatically resume its historical Pending Checkee queue', () => {
  const sim = new Simulation();
  for (const code of CODES) sim.scan(code);
  sim.flush();
  assert.equal(sim.po.status, 'Completed');
  assert.equal(sim.checkee.every(q => q.status === 'Pending'), true);
  assert.equal(sim.restart(), true);
  assert.equal(sim.sendingSession, null);
  assert.equal(sim.sync(), 0);
  assert.equal(sim.checkee.every(q => q.attempts === 0), true);
  assert.equal(sim.counts().processed, 4);
  assert.equal(sim.counts().activated, 0);
});

test('PLC, App and PO counter sources stay independent and missing PLC snapshots remain unavailable', () => {
  const sim = new Simulation();
  const pass = sim.scan(CODES[0]);
  sim.route(pass);
  const noread = sim.scan('NoRead');
  sim.route(noread);
  sim.flush();
  assert.deepEqual(sim.plcDisplay(), { total: 2, pass: 1, fail: 1, timeout: 1 });
  assert.equal(sim.plcDisplay(true).fail, 0, 'Flag suppresses adding Timeout to the raw fail register');
  assert.deepEqual(sim.app, { total: 2, pass: 1, fail: 1 });
  assert.equal(sim.counts().processed, 1);
  sim.plc.snapshotAvailable = false;
  assert.equal(sim.plcDisplay(), null, 'UI can show — rather than substitute App/PO totals');
  const app = { ...sim.app };
  const po = sim.counts().processed;
  sim.resetPlc();
  assert.deepEqual(sim.app, app);
  assert.equal(sim.counts().processed, po);
  assert.equal(sim.plc.total, 0);
  assert.equal(sim.plcDisplay(), null, 'Reset does not fabricate a successful PLC read');
});

test('all required teaching scenarios run deterministically; DB fault pauses and resumes explicitly', () => {
  const required = ['normal', 'duplicate', 'not-in-po', 'invalid', 'noread', 'plc-reject', 'ack-unknown', 'offline', 'checkee-retry', 'db-fault', 'no-po', 'plc-offline'];
  for (const key of required) assert.ok(SCENARIOS[key], `Missing scenario ${key}`);
  for (const key of required.filter(k => k !== 'db-fault')) {
    const first = finish(new Simulation(key));
    const second = finish(new Simulation(key));
    assert.deepEqual(first.history, second.history, `${key} deterministic history`);
    assert.deepEqual(first.sendHistory, second.sendHistory, `${key} deterministic sends`);
  }
  const fault = new Simulation('db-fault');
  let steps = 0;
  while (fault.step()) assert.ok(++steps < 50);
  assert.equal(fault.suspended, true);
  assert.equal(fault.history.length, 1);
  assert.equal(fault.counts().processed, 0);
  assert.equal(fault.repairDb(), true);
  finish(fault);
  assert.equal(fault.counts().processed, 2);
});
