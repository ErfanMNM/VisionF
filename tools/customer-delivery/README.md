# Kiểm tra và bàn giao wiki

Các script PowerShell 7 này chỉ phục vụ bản wiki/cẩm nang, độc lập với pipeline phát hành ứng dụng TanTienQR. Chạy từ repository. Không lưu credential trong Git hoặc thư mục website.

Sau khi các phòng đã chốt nội dung, ảnh, PDF và mô phỏng:

```powershell
npm run build
$env:WIKI_RELEASE = '1'
npm test
node customer-wiki/simulator/tests/ui-smoke.mjs

# Dùng Wrangler đã cài trong license-portal, xác thực trước khi deploy.
node license-portal/node_modules/wrangler/bin/wrangler.js whoami
node license-portal/node_modules/wrangler/bin/wrangler.js deploy --config customer-wiki/wrangler.jsonc
```

Chỉ output `customer-wiki/dist` được phát hành lên Worker riêng `visionf-wiki`. Không deploy cấu hình của license portal cho tác vụ này. Sau deploy, kiểm tra URL thực tế trả về; dùng URL đó để kiểm chứng:

```powershell
pwsh -File tools/customer-delivery/Verify-PublicWiki.ps1 `
  -BaseUri 'https://visionf-wiki.okeynhat.workers.dev/' `
  -PdfPath 'output/pdf/VisionF-Huong-dan-van-hanh.pdf' `
  -ReportPath 'D:/DuAn/.visionf-office-ceo01/public-verification.json'
```

Verifier kiểm HTTP, từng bài theo chỉ mục, sáu simulator runtime với SHA-256, header, các đường dẫn nội bộ không công khai, và tải PDF thật để so SHA-256. Nó không thay thế kiểm thử trình duyệt của tìm kiếm hoặc mô phỏng. Evidence của đợt chạy phải để ngoài source công khai.

Gửi PDF chỉ khi người dùng đã ủy quyền đúng bot/nhóm. Đặt `VISIONF_TELEGRAM_BOT_TOKEN` trong môi trường của tiến trình thực thi bằng kênh credential riêng. Có thể chạy `Send-Handbook.ps1` với `-ValidateOnly` trước, rồi gọi cùng tham số khi gửi thật:

```powershell
pwsh -File tools/customer-delivery/Send-Handbook.ps1 `
  -PdfPath 'output/pdf/VisionF-Huong-dan-van-hanh.pdf' `
  -WikiUrl 'https://visionf-wiki.okeynhat.workers.dev/' `
  -ChatId '-5418523772' `
  -ReceiptPath 'D:/DuAn/.visionf-office-ceo01/telegram-receipt.json'
```

Receipt lưu thời điểm, message ID, số byte và hash PDF, không lưu token. Cùng PDF/nhóm đã xác nhận gửi thì script trả receipt thay vì gửi lặp. Nếu kết quả mạng chưa xác định, kiểm tra nhóm trước khi quyết định gửi lại. Script không tắt máy; chỉ đầu mối điều phối thực hiện sau khi tất cả bước bàn giao thành công.
