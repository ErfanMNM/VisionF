# VisionF: mô phỏng dây chuyền offline

Mở `index.html` trực tiếp bằng browser hiện đại, hoặc phục vụ cả `customer-wiki` bằng static HTTP. Không cần build, cài thư viện chạy trang, Internet, credential, thiết bị hoặc API. HTML dùng classic scripts để `file://` hoạt động; CSP chặn toàn bộ `connect-src`. Dữ liệu chỉ trong RAM của tab, tải lại trang sẽ xóa phiên synthetic.

## Tích hợp wiki

- Copy nguyên thư mục vào `<public>/simulator/`; entry `/simulator/index.html` hoặc `/simulator/`.
- Runtime chỉ gồm `index.html`, `simulator.css`, `tokens.css`, `base.css`, `engine.js`, `ui.js`. Không đưa `tests/`, `.hallmark/` hoặc README lên public nếu builder có thể chọn file.
- Link quay về `../index.html`. Kịch bản có thể deep-link bằng `?scenario=ack-unknown`.
- Dùng palette/Segoe UI offline đồng bộ wiki. Không import font hoặc asset bên ngoài; các URL `example.com` chỉ là nguyên văn CodeContent mẫu, không được truy cập.

## Chuẩn nghiệp vụ hiện tại

Ưu tiên source baseline `c4c21c9` và `docs/async-scan-persistence-20261127.md`, theo hiệu chỉnh CEO. Các mô tả ACK-trước-consume/production activation worker trong docs cũ không được coi là hành vi hiện tại.

1. Reservation hữu hạn trước nhận sự kiện; camera single-flight xác thực CodeContent, consume atomically trong RAM trước PLC. So sánh nguyên chuỗi ordinal, phân biệt hoa/thường. Không thay mã bằng serial, không trim mã sản phẩm.
2. Một Pass chỉ tạo một lần phát PLC. PLC ACK, từ chối và Unknown là kết quả riêng; accepted code vẫn Pass local và đã consume khi PLC false/null. Quét lại là Duplicate. Đối soát sản phẩm/PLC/PO trước hành động vận hành; Unknown không tự halt hay mở lại mã trong luồng source hiện tại.
3. Snapshot sự kiện bất biến theo EventId; history + outbox là commit đầu, áp đúng identity PO là commit riêng, sau đó mới đủ điều kiện Checkee. Batch target 100 ms là thông tin của app, không phải SLA hoặc clock của simulator. Final PO completion đợi durable apply.
4. Lỗi DB giữ batch, khóa intake và thử lại; replay idempotent từ outbox trước khôi phục nhận. Reservation bao gồm kết quả chưa publish, buffer và outbox chưa áp. Crash trước commit đầu có thể mất tail RAM, kể cả khi đã phát PLC. Simulator có API `restart(true)` để kiểm chứng giới hạn này; đây không phải hướng dẫn crash ứng dụng thật.
5. Checkee gửi riêng cho đúng phiên PO đã quan sát Running, gồm mã cuối khi auto-complete. Startup không chọn tùy ý lịch sử PO cũ. ACK chỉ là SendStatus; không ghi `ActivatedUtc` PO. Pending lỗi transport có thể thử chu kỳ sau; Failed cần sửa nguyên nhân và gửi lại chủ động; Unknown cần đối soát. Gửi lại tạo lịch sử lượt mới, không đổi Pass, không phát lại PLC.
6. PLC snapshot, App theo phiên và PO RAM/DB là số khác nhau. PLC Fail mặc định `ReadFail + Timeout`, tùy chọn đã gồm Timeout sẽ dùng nguyên Fail. Snapshot mất hiển thị `—`. Reset PLC giả không reset App hoặc trạng thái PO.

Nguồn đối chiếu: `ProductionOrderService.cs:939`, `PoCodeCache.cs`, `CameraSignalWorker.cs:133`, `PlcWriter.cs:89`, `ScanPersistenceWorker.cs`, `CheckeeSendWorker.cs:143`, `RuntimeCounters.cs`, `docs/plc-counters.md`, `docs/checkee-codecontent.md`. Các docs `application-codecontent.md`, `contract.md`, `production-order.md` đã đọc để nhận diện khác biệt phiên bản.

## Kịch bản và thao tác

Luồng bình thường, trùng, không thuộc PO, sai cấu trúc, NoRead/FAIL, PLC từ chối, PLC Unknown, mất mạng Checkee, Checkee Failed/Unknown/retry, DB fault/outbox replay, chưa chạy PO và PLC chưa kết nối. Đổi kịch bản hoặc Làm lại nạp phiên synthetic mới. Chạy/Tạm dừng/Từng bước điều khiển clock logic; tốc độ chỉ đổi tốc độ minh họa. Có thể thêm CodeContent nguyên văn vào cuối băng tải.

Ở kịch bản offline, kết thúc luồng local rồi bật Mạng Checkee và bấm Chu kỳ gửi. Kịch bản DB fault dừng sau history/outbox, bấm Sửa DB/replay rồi Chạy để tiếp tục. Nút Đối soát Unknown yêu cầu xác nhận giả định kết quả đối soát trong mô phỏng, không đại diện một lệnh tự động trên máy thật.

## Kiểm thử

Từ thư mục này, Node 22.12+:

```powershell
node --test tests/engine.test.cjs
node tests/ui-smoke.mjs
```

Engine dùng `node:test` và assert, không dependency. UI smoke dùng Chrome/Chromium và `puppeteer-core` có sẵn local/global; có thể chỉ định `CHROME_PATH` và `SIM_PUPPETEER_MODULE` (đường dẫn file module). Harness tự mở profile headless riêng, đóng browser khi xong. Không dùng thiết bị, production DB, HTTP dịch vụ hoặc .NET build. Chạy UI test tạo `.hallmark/verification/{ui-results.json,simulator-desktop.png,simulator-mobile.png}`.

## Giới hạn mô hình

Engine JS là mô hình giáo dục xác định, không dùng implementation C#/SQLite/FINS thật. Parser chỉ mô hình hóa AI 01/21 của fixture (URL/path, parenthesized và element string), không phải thư viện GS1 hoàn chỉnh. Chu kỳ batch, mạng, ACK và ladder được thay bằng bước logic. Số PLC dựa trên sensor/routing synthetic, không xác nhận mapping, ladder, delay, tỷ lệ đạt hoặc thông lượng production. Nhánh giữ sản phẩm chỉ minh họa đối soát vật lý. Không có production `/api/activate` worker. Imported legacy ActivatedUtc vẫn chặn mở lại mã nhưng không do Checkee Sent tạo ra.
