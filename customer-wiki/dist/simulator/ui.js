(function () {
  'use strict';
  const { Simulation, SCENARIOS } = window.VisionFSimulation;
  const $ = id => document.getElementById(id);
  const statusNames = { Pass: 'Pass', Duplicate: 'Trùng mã', InvalidStructure: 'Sai cấu trúc', InvalidForOrder: 'Không thuộc PO', NoRead: 'NoRead', NoProductionOrder: 'Chưa chạy PO', PlcError: 'PLC chưa kết nối' };
  let engine = new Simulation(); let timer = null; let lastEvent = null;
  const selectedScenario = new URLSearchParams(location.search).get('scenario');
  for (const [value, definition] of Object.entries(SCENARIOS)) { const option = document.createElement('option'); option.value = value; option.textContent = definition.name; if (value === 'normal') $('scenario').replaceChildren(option); else $('scenario').append(option); }
  function cell(text, tag = 'td') { const el = document.createElement(tag); el.textContent = text; return el; }
  function stop() { if (timer) clearInterval(timer); timer = null; }
  function render() {
    const e = engine; const counts = e.counts(); const plc = e.plcDisplay($('includes-timeout').checked);
    if (e.active?.event) lastEvent = e.active.event;
    const current = e.active?.event || lastEvent;
    $('start').disabled = !!timer || e.suspended || e.isFinished(); $('pause').disabled = !timer; $('step').disabled = !!timer || e.suspended || e.isFinished();
    $('repair').disabled = e.dbHealthy && !e.suspended;
    $('retry').disabled = !e.checkee.some(q => q.status === 'Failed'); $('unknown-retry').disabled = !e.checkee.some(q => q.status === 'Unknown');
    $('run-state').textContent = e.suspended ? 'Tạm khóa intake' : timer ? 'Đang chạy' : e.isFinished() ? 'Hết sản phẩm mẫu' : 'Đang dừng';
    $('run-state').className = e.suspended ? 'error-text' : '';
    $('scenario-note').textContent = e.definition.note; $('network').checked = e.network; $('plc-snapshot').checked = e.plc.snapshotAvailable;
    $('current-code').textContent = e.active?.item.code || current?.code || 'Chưa nhận mã. Nhấn Từng bước.';
    $('local-result').textContent = current ? (current.outcome ? statusNames[current.outcome] || current.outcome : 'Đang kiểm tra') : 'Chờ';
    $('plc-result').textContent = current?.plc || 'Chờ'; $('pass-writes').textContent = e.passWrites.length + ' lần'; $('buffer-count').textContent = e.buffer.length + ' sự kiện';
    $('live-message').textContent = e.lastMessage;
    for (const name of ['total', 'pass', 'fail']) { $('app-' + name).textContent = e.app[name]; $('plc-' + name).textContent = plc ? plc[name] : '—'; }
    $('plc-formula').textContent = $('includes-timeout').checked ? 'Fail = thanh ghi Fail (đã gồm Timeout)' : 'Fail = ReadFail + Timeout';
    $('po-ram').textContent = `${counts.ram}/${counts.actual}`; $('po-db').textContent = `${counts.processed}/${counts.actual}`;
    $('po-state').textContent = e.po.status === 'Completed' ? 'Đã hoàn tất' : e.po.status === 'NotStarted' ? 'Chưa bắt đầu' : 'Đang chạy';
    $('ram-indicator').textContent = counts.ram + ' mã'; $('plc-indicator').textContent = current?.plc === 'Unknown' ? 'ACK ?' : current?.plc || 'Chờ';
    const phase = e.active?.phase;
    document.querySelectorAll('[data-phase]').forEach(el => { el.classList.toggle('active', el.dataset.phase === phase); if (el.dataset.phase === phase) el.setAttribute('aria-current', 'step'); else el.removeAttribute('aria-current'); });
    const pos = !e.active ? [82,139] : phase === 'camera' ? [150,139] : phase === 'plc' ? [250,139] : phase === 'route' ? [570,139] : [775, current?.route === 'reject' ? 231 : current?.route === 'hold' ? 110 : 161];
    $('product').setAttribute('transform', `translate(${pos[0]} ${pos[1]})`); $('product').setAttribute('class', 'product ' + (current?.route || ''));
    const mobilePos = !e.active ? [30,93] : phase === 'camera' ? [62,93] : phase === 'plc' ? [165,93] : phase === 'route' ? [277,93] : [current?.route === 'reject' ? 170 : current?.route === 'hold' ? 285 : 55,174];
    $('mobile-product').setAttribute('transform', `translate(${mobilePos[0]} ${mobilePos[1]})`); $('mobile-product').setAttribute('class', 'product ' + (current?.route || ''));
    $('product-label').textContent = e.active ? 'Mẫu ' + e.cursor : e.isFinished() ? 'Xong' : 'Mẫu';
    $('po-rows').replaceChildren(...e.po.rows.map(row => {
      const tr = document.createElement('tr'); const code = document.createElement('code'); code.textContent = row.code;
      const td = document.createElement('td'); td.append(code); tr.append(td, cell(row.consumed ? 'Đã nhận' : 'Chưa'), cell(row.scanned ? 'Đã quét' : row.activated ? 'Legacy activated' : 'Chưa'));
      const q = e.checkee.find(q => q.code === row.code); const send = cell(q?.status || 'Chưa đủ điều kiện'); send.className = q?.status === 'Failed' || q?.status === 'Unknown' ? 'error-text' : ''; tr.append(send); return tr;
    }));
    const queues = e.checkee.map(q => { const li = document.createElement('li'); const code = document.createElement('code'); code.textContent = q.code; const text = document.createElement('span'); text.textContent = `${q.status}; ${q.attempts} lượt`; li.append(code, text); return li; });
    if (!queues.length) queues.push(cell('Chưa có Pass đủ điều kiện gửi.', 'li'));
    $('checkee-queue').replaceChildren(...queues); $('queue-summary').textContent = `${e.checkee.filter(q => q.status === 'Sent').length} Sent / ${e.checkee.length} đủ điều kiện`;
    const send = e.sendHistory.at(-1);
    $('payload').textContent = send ? JSON.stringify({ GTIN: send.gtin, batchCode: send.batchCode, type: 'DECLARE', serialNumbers: [send.serial], fromIndex: 0, toIndex: 0 }, null, 2) : 'Chưa có lượt gửi.';
    $('event-log').replaceChildren(...e.events.map(event => { const li = document.createElement('li'); const time = document.createElement('span'); time.className = 'event-time'; time.textContent = String(event.tick).padStart(3, '0'); const copy = document.createElement('div'); const b = document.createElement('strong'); b.textContent = event.type; const p = document.createElement('p'); p.textContent = event.message; copy.append(b,p); if(event.code){ const code=document.createElement('code'); code.textContent=event.code; copy.append(code); } li.append(time,copy); return li; }));
  }
  function step() { const progressed = engine.step(); if (!progressed || engine.isFinished() || engine.suspended) stop(); render(); }
  function run() { if (timer) return; timer = setInterval(step, 800 / Number($('speed').value)); render(); }
  function reset(scenario) { stop(); engine = new Simulation(scenario); lastEvent = null; $('inject-message').textContent = 'Phiên mẫu đã nạp; không lưu dữ liệu trình duyệt.'; render(); }
  $('start').addEventListener('click', run); $('pause').addEventListener('click', () => { stop(); render(); }); $('step').addEventListener('click', step);
  $('reset').addEventListener('click', () => reset($('scenario').value));
  $('scenario').addEventListener('change', () => { const url = new URL(location.href); url.searchParams.set('scenario', $('scenario').value); history.replaceState(null, '', url); reset($('scenario').value); });
  $('speed').addEventListener('input', () => { $('speed-value').textContent = $('speed').value + '×'; if(timer){ stop(); run(); } });
  $('network').addEventListener('change', () => { engine.setNetwork($('network').checked); render(); });
  $('plc-snapshot').addEventListener('change', () => { engine.plc.snapshotAvailable = $('plc-snapshot').checked; render(); });
  $('includes-timeout').addEventListener('change', render);
  $('sync').addEventListener('click', () => { engine.sync(); render(); });
  $('retry').addEventListener('click', () => { engine.retryCheckee(); engine.sync(); render(); });
  $('unknown-retry').addEventListener('click', () => { stop(); if (window.confirm('Chỉ trong mô phỏng: giả định đã đối soát lượt Checkee Unknown và xác nhận được phép gửi lại? Không dùng hành động này để phát lại PLC Pass.')) { engine.retryCheckee(true); engine.sync(); } render(); });
  $('repair').addEventListener('click', () => { engine.repairDb(); render(); });
  $('reset-plc').addEventListener('click', () => { engine.resetPlc(); render(); });
  $('restart').addEventListener('click', () => { stop(); engine.restart(); lastEvent = null; render(); });
  $('inject-form').addEventListener('submit', event => { event.preventDefault(); const code = $('inject-code').value; if(!code.length){ $('inject-message').textContent='Nhập CodeContent trước khi thêm.'; $('inject-code').focus(); return; } engine.items.push({code}); $('inject-message').textContent='Đã thêm nguyên chuỗi vào cuối băng tải mẫu.'; $('inject-code').value=''; render(); });
  document.addEventListener('visibilitychange', () => { if(document.hidden){stop();render();} });
  window.addEventListener('pagehide', stop);
  if (SCENARIOS[selectedScenario]) { $('scenario').value = selectedScenario; engine = new Simulation(selectedScenario); }
  // Read-only snapshots support deterministic UI smoke tests without exposing device actions.
  window.simulatorDebug = { snapshot: () => JSON.parse(JSON.stringify({ app: engine.app, plc: engine.plc, po: engine.po, checkee: engine.checkee, events: engine.events, passWrites: engine.passWrites, suspended: engine.suspended, finished: engine.isFinished() })) };
  render();
})();
