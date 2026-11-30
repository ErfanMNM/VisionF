/* Offline educational state machine. No I/O, timers, endpoints or device access. */
(function (root, factory) {
  const api = factory();
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.VisionFSimulation = api;
})(typeof globalThis !== 'undefined' ? globalThis : this, function () {
  'use strict';
  const CODES = ['A01', 'A02', 'A03', 'A04'].map(s => `https://example.com/01/8931234567892/21/SIM-${s}`);
  const SCENARIOS = {
    normal: { name: 'Luồng bình thường', note: 'Theo dõi RAM, PLC, hai lần lưu và ACK Checkee riêng.', items: CODES.map(code => ({ code })) },
    duplicate: { name: 'Mã trùng', note: 'Mã đã tiêu thụ trong PO bị trùng ngay cả trước khi ghi SQLite.', items: [{ code: CODES[0] }, { code: CODES[0] }, { code: CODES[1] }] },
    'not-in-po': { name: 'Không thuộc PO', note: 'Đúng cấu trúc nhưng không có CodeContent nguyên văn trong PO.', items: [{ code: 'https://example.com/01/8931234567892/21/OUTSIDE-PO' }, { code: CODES[0] }] },
    invalid: { name: 'Sai cấu trúc', note: 'Chuỗi thường và khoảng trắng thừa không được chuẩn hóa thành mã hợp lệ.', items: [{ code: 'SIM-KHONG-PHAI-GS1' }, { code: CODES[0] + ' ' }, { code: CODES[1] }] },
    noread: { name: 'NoRead / FAIL', note: 'Tín hiệu lỗi đọc được nhận không phân biệt hoa thường.', items: [{ code: 'NoRead' }, { code: 'fail' }, { code: CODES[0] }] },
    'plc-reject': { name: 'PLC từ chối Pass', note: 'Pass local vẫn tiêu thụ mã. PLC từ chối được ghi riêng; cần đối soát sản phẩm.', items: [{ code: CODES[0], ack: 'reject' }, { code: CODES[0] }, { code: CODES[1] }] },
    'ack-unknown': { name: 'ACK PLC không xác định', note: 'Không tự gửi lại Pass. Mã vẫn đã tiêu thụ trong RAM; giữ sản phẩm để đối soát vật lý.', items: [{ code: CODES[0], ack: 'unknown' }, { code: CODES[0] }, { code: CODES[1] }] },
    offline: { name: 'Mất mạng Checkee', note: 'Camera và PLC local tiếp tục. Bật lại mạng rồi chạy chu kỳ gửi để phục hồi hàng chờ.', network: false, items: [{ code: CODES[0] }, { code: CODES[1] }] },
    'checkee-retry': { name: 'Checkee từ chối / gửi lại', note: 'Failed chỉ là trạng thái gửi. Sau xử lý nguyên nhân, Gửi lại tạo lượt mới và giữ lịch sử cũ.', items: [{ code: CODES[0], checkee: 'reject' }, { code: CODES[1], checkee: 'timeout' }, { code: CODES[2], checkee: 'unknown' }] },
    'db-fault': { name: 'Lỗi DB / khôi phục outbox', note: 'Lỗi sau history + outbox giữ batch và khóa nhận. Sửa DB rồi replay cùng EventId.', dbFault: true, items: [{ code: CODES[0] }, { code: CODES[1] }] }
  };
  SCENARIOS['no-po'] = { name: 'Chưa chạy PO', note: 'Mã cấu trúc hợp lệ khi chưa chạy PO: không phát kết quả PLC, App ghi Fail.', noPo: true, items: [{ code: CODES[0] }] };
  SCENARIOS['plc-offline'] = { name: 'PLC chưa kết nối', note: 'Worker kiểm tra kết nối PLC trước parsing/đối chiếu. Mã chưa được tiêu thụ.', plcOffline: true, items: [{ code: CODES[0] }] };
  const clone = value => JSON.parse(JSON.stringify(value));
  // Deliberately limited to the AI 01/21 forms represented by this teaching fixture.
  function extractSerial(code) {
    try {
      const m = code.match(/^(?:https?:\/\/[^/\s]+)?\/01\/([0-9]{8}|[0-9]{12,14})\/21\/([^/?#]+)(?:[?#][^\s]*)?$/);
      if (m) return decodeURIComponent(m[2]);
    } catch (_) { return ''; }
    const m = code.match(/^(?:\(01\)[0-9]{14}\(21\)|(?:\]C1|\]d2|\]Q3)?01[0-9]{14}21)(.+)$/);
    return m ? m[1] : code;
  }
  function hasStructure(code) {
    if (typeof code !== 'string' || /\s/.test(code) || /%(?![0-9a-f]{2})/i.test(code)) return false;
    const url = /^(?:https?:\/\/[^/\s]+)?\/01\/([0-9]{8}|[0-9]{12,14})\/21\/([^/?#]+)(?:[?#][^\s]*)?$/.test(code);
    const element = /^(?:\(01\)[0-9]{14}\(21\)|(?:\]C1|\]d2|\]Q3)?01[0-9]{14}21).+$/.test(code);
    if (!url && !element) return false;
    const serial = extractSerial(code);
    return serial.length >= 1 && serial.length <= 20 && /^[!"%&'()*+,\-./0-9:;<=>?A-Z_a-z]+$/.test(serial);
  }
  class Simulation {
    constructor(scenario = 'normal', options = {}) {
      if (!SCENARIOS[scenario]) throw new Error('Unknown scenario');
      this.scenario = scenario;
      this.definition = SCENARIOS[scenario];
      this.po = { orderNo: 'PO-MAU-001', created: '2026-01-01T00:00:00Z', gtin: '8931234567892', lot: 'LO-MAU-01', planned: 4, status: 'Running', rows: CODES.map(code => ({ code, consumed: false, scanned: false, activated: false })) };
      this.app = { total: 0, pass: 0, fail: 0 };
      this.plc = { total: 0, pass: 0, readFail: 0, timeout: 0, snapshotAvailable: true };
      this.capacity = options.capacity || 8;
      this.reservations = new Set();
      this.sendingSession = { orderNo: this.po.orderNo, created: this.po.created };
      this.plcConnected = !this.definition.plcOffline;
      this.plc.snapshotAvailable = this.plcConnected;
      if (this.definition.noPo) { this.po.status = 'NotStarted'; this.sendingSession = null; }
      this.buffer = []; this.history = []; this.outbox = []; this.checkee = []; this.sendHistory = []; this.events = [];
      this.passWrites = []; this.failWrites = []; this.routes = { pass: 0, reject: 0, hold: 0 };
      this.items = clone(this.definition.items); this.cursor = 0; this.tick = 0; this.nextId = 1; this.active = null;
      this.network = this.definition.network !== false; this.dbHealthy = true; this.suspended = false; this.faultInjected = false;
      this.lastMessage = 'Sẵn sàng. Chọn Chạy hoặc Từng bước để bắt đầu.';
      this.log('Sẵn sàng', 'PO và CodeContent hoàn toàn synthetic. Không có kết nối thiết bị/API.');
    }
    log(type, message, code = '') { this.events.unshift({ tick: this.tick, type, message, code }); this.events.length = Math.min(this.events.length, 120); this.lastMessage = message; }
    counts() {
      const rows = this.po.rows;
      return { actual: rows.length, processed: rows.filter(r => r.scanned || r.activated).length, scanned: rows.filter(r => r.scanned).length, activated: rows.filter(r => r.activated).length, ram: rows.filter(r => r.consumed || r.activated).length, pending: this.buffer.length + this.outbox.filter(r => !r.applied).length };
    }
    _accept(code, options) {
      if (this.suspended || !this.dbHealthy || this.reservations.size >= this.capacity) { this.suspended = true; this.log('Khóa nhận', 'Áp lực hàng chờ hoặc lỗi DB: không nhận sự kiện mới.'); return null; }
      const event = { id: 'SIM-' + this.nextId++, code, po: this.po.orderNo, created: this.po.created, ack: options.ack || 'ok', checkee: options.checkee || 'ok', outcome: '', accepted: false, plc: 'Skipped', route: '' };
      this.reservations.add(event.id);
      this.plc.total++;
      const row = this.po.rows.find(r => r.code === code);
      if (!this.plcConnected) event.outcome = 'PlcError';
      else if (/^(noread|fail)$/i.test(code.trim())) event.outcome = 'NoRead';
      else if (!hasStructure(code)) event.outcome = 'InvalidStructure';
      else if (this.po.status !== 'Running') event.outcome = 'NoProductionOrder';
      else if (!row) event.outcome = 'InvalidForOrder';
      else if (row.consumed || row.scanned || row.activated) event.outcome = 'Duplicate';
      else { row.consumed = true; event.accepted = true; event.outcome = 'Pass'; }
      this.log('Camera / RAM', event.accepted ? 'Mã hợp lệ được tiêu thụ atomically trong RAM trước PLC.' : `${event.outcome}: giữ nguyên CodeContent; không tăng tiến độ PO.`, code);
      return event;
    }
    _plc(event) {
      if (!event) return null;
      const send = this.plcConnected && (event.accepted || event.outcome === 'NoRead' || (this.po.status === 'Running' && event.outcome !== 'NoProductionOrder'));
      if (send) {
        const writes = event.accepted ? this.passWrites : this.failWrites;
        writes.push({ id: event.id, code: event.code, ack: event.ack, value: event.accepted ? 1 : 0 });
        event.plc = event.ack === 'ok' ? 'ACK' : event.ack === 'reject' ? 'Rejected' : 'Unknown';
      }
      this.app.total++; this.app[event.accepted ? 'pass' : 'fail']++;
      event.route = event.plc !== 'ACK' ? 'hold' : event.accepted ? 'pass' : 'reject';
      this.buffer.push(clone(event));
      if (this.reservations.size >= this.capacity) this.suspended = true;
      this.log('PLC', event.accepted && event.plc !== 'ACK' ? `Pass local; PLC ${event.plc}. Không phát lại Pass, mã đã tiêu thụ. Đối soát sản phẩm và PO.` : `${event.outcome} local; PLC ${event.plc}. Sự kiện chờ batch DB.`, event.code);
      return event;
    }
    scan(code, options = {}) { return this._plc(this._accept(code, options)); }
    route(event) {
      if (!event || event.routed) return;
      event.routed = true; this.routes[event.route]++;
      if (event.route === 'pass') this.plc.pass++;
      if (event.route === 'reject') { if (event.outcome === 'NoRead') this.plc.timeout++; else this.plc.readFail++; }
      this.log('Phân loại minh họa', event.route === 'hold' ? 'Giữ sản phẩm để đối soát vật lý; phần mềm không tự mở lại mã.' : event.route === 'pass' ? 'Sản phẩm theo nhánh đạt.' : 'Sản phẩm theo nhánh loại.', event.code);
    }
    flush(stage = 'all') {
      if (!this.dbHealthy) { this.suspended = true; this.log('DB lỗi', 'Batch giữ nguyên EventId để thử lại; intake tạm khóa.'); return false; }
      if (stage === 'history' || stage === 'all') {
        for (const e of this.buffer) {
          if (!this.history.some(h => h.id === e.id)) this.history.push(clone(e));
          if (e.accepted && !this.outbox.some(o => o.id === e.id)) this.outbox.push({ ...clone(e), applied: false });
          if (!e.accepted) this.reservations.delete(e.id);
        }
        this.buffer = [];
        this.log('Commit 1', 'History + outbox đã lưu. PO là transaction riêng; Checkee chưa đủ điều kiện.');
      }
      if (stage === 'po' || stage === 'all') {
        for (const e of this.outbox.filter(o => !o.applied)) {
          const row = this.po.rows.find(r => r.code === e.code);
          if (!row || e.po !== this.po.orderNo || e.created !== this.po.created) { this.suspended = true; this.log('Identity lỗi', 'Không replay khi thiếu PO/mã hoặc sai identity. Intake khóa.'); return false; }
          row.scanned = true; row.consumed = true; e.applied = true;
          this.reservations.delete(e.id);
          if (!this.checkee.some(q => q.id === e.id)) this.checkee.push({ id: e.id, code: e.code, po: e.po, created: e.created, status: 'Pending', attempts: 0, result: e.checkee });
        }
        if (this.counts().processed === this.po.rows.length) this.po.status = 'Completed';
        this.log('Commit 2', 'Outbox đã áp vào đúng PO. Pass đủ điều kiện cho hàng chờ Checkee.');
      }
      this.suspended = this.reservations.size >= this.capacity;
      return true;
    }
    sync() {
      if (this.suspended) { this.log('Checkee chờ', 'Intake/persistence đang bị khóa; không mở lượt gửi mới.'); return 0; }
      if (!this.sendingSession || this.sendingSession.orderNo !== this.po.orderNo || this.sendingSession.created !== this.po.created) { this.log('Checkee chờ', 'Chưa có phiên PO đang chạy được nhận vào luồng gửi; không tự gửi lịch sử PO cũ.'); return 0; }
      let sent = 0;
      for (const q of this.checkee.filter(q => q.status === 'Pending' && q.po === this.sendingSession.orderNo && q.created === this.sendingSession.created)) {
        q.attempts++;
        let result = this.network ? q.result : 'timeout';
        q.status = result === 'ok' ? 'Sent' : result === 'reject' ? 'Failed' : result === 'unknown' ? 'Unknown' : 'Pending';
        this.sendHistory.push({ id: q.id, attempt: q.attempts, status: q.status, code: q.code, serial: extractSerial(q.code), gtin: this.po.gtin, batchCode: this.po.lot, fromIndex: 0, toIndex: 0 });
        if (q.status === 'Sent') sent++;
        if (result === 'timeout') q.result = 'ok';
        this.log('Checkee', `${q.status}, lượt ${q.attempts}. ACK gửi riêng; Pass và ActivatedUtc PO không đổi.`, q.code);
      }
      return sent;
    }
    retryCheckee(includeUnknown = false) {
      for (const q of this.checkee) if (this.sendingSession && q.po === this.sendingSession.orderNo && q.created === this.sendingSession.created && (q.status === 'Failed' || (includeUnknown && q.status === 'Unknown'))) { q.status = 'Pending'; q.result = 'ok'; }
      this.log('Gửi lại chủ động', includeUnknown ? 'Giả định đã đối soát lượt Unknown; tạo lượt mới khi chạy chu kỳ gửi.' : 'Giả định đã xử lý nguyên nhân Failed; chuyển hàng gửi về Pending.');
    }
    setNetwork(value) { this.network = !!value; this.log('Mạng Checkee', value ? 'Đã phục hồi mạng mô phỏng. Chạy chu kỳ gửi để xử lý Pending.' : 'Mất mạng ngoài. Luồng PLC local vẫn hoạt động.'); }
    resetPlc() { Object.assign(this.plc, { total: 0, pass: 0, readFail: 0, timeout: 0 }); this.log('Reset PLC giả', 'Snapshot PLC minh họa về 0; số App và PO giữ nguyên.'); }
    plcDisplay(includesTimeout = false) { return this.plc.snapshotAvailable ? { total: this.plc.total, pass: this.plc.pass, fail: this.plc.readFail + (includesTimeout ? 0 : this.plc.timeout), timeout: this.plc.timeout } : null; }
    repairDb() { this.dbHealthy = true; return this.flush('all'); }
    restart(crash = false) {
      if (!crash && this.active) {
        const event = this.active.event;
        if (event && !this.history.some(h => h.id === event.id) && !this.buffer.some(b => b.id === event.id)) this._plc(event);
        if (event) this.route(event);
        else this.cursor = Math.max(0, this.cursor - 1);
      }
      if (!crash && !this.flush('all')) return false;
      this.buffer = []; this.active = null; this.reservations.clear();
      this.app = { total: 0, pass: 0, fail: 0 };
      for (const row of this.po.rows) row.consumed = row.scanned || row.activated;
      const ok = this.flush('po');
      this.sendingSession = this.po.status === 'Running' ? { orderNo: this.po.orderNo, created: this.po.created } : null;
      this.log(crash ? 'Crash giả lập' : 'Restart có drain', crash ? 'Tail trước commit 1 có thể mất. Replay outbox bền vững trước mở nhận; phải đối soát sản phẩm.' : 'Đã drain và replay trước mở nhận. App về 0; PO/Checkee bền vững giữ nguyên.');
      return ok;
    }
    isFinished() { return this.cursor >= this.items.length && !this.active; }
    step() {
      this.tick++;
      if (this.suspended && !this.active) { this.log('Khóa nhận', 'Sửa DB / flush hàng chờ trước khi nhận sản phẩm tiếp.'); return false; }
      if (!this.active) {
        if (this.cursor >= this.items.length) return false;
        this.active = { item: this.items[this.cursor++], phase: 'camera', event: null };
        this.log('Băng tải vào', 'Một sản phẩm mẫu đến camera.', this.active.item.code); return true;
      }
      const a = this.active;
      if (a.phase === 'camera') { a.event = this._accept(a.item.code, a.item); a.phase = 'plc'; }
      else if (a.phase === 'plc') { this._plc(a.event); a.phase = 'route'; }
      else if (a.phase === 'route') { this.route(a.event); a.phase = 'history'; }
      else if (a.phase === 'history') {
        if (!this.flush('history')) return false;
        a.phase = 'po';
        if (this.definition.dbFault && !this.faultInjected) { this.faultInjected = true; this.dbHealthy = false; this.suspended = true; this.log('DB lỗi mô phỏng', 'History/outbox đã bền vững, áp PO thất bại. Sửa DB để replay.'); return false; }
      }
      else if (a.phase === 'po') { if (!this.flush('po')) return false; a.phase = 'sync'; }
      else { this.sync(); this.active = null; }
      return true;
    }
  }
  return { Simulation, SCENARIOS, CODES, hasStructure, extractSerial };
});
