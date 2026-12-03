# TanTienQR 1.0.4 — demo / pilot

## Thêm mã và kiểm mã qua Cloudflare Tunnel

- Sửa kiểm tra same-origin khi Cloudflare kết thúc HTTPS trước khi chuyển request tới listener HTTP trong máy.
- Giữ hoạt động các link Thêm mã, Tra cứu mã và API khi tunnel dùng path prefix.
- Thêm `ManualActivation:PublicBaseUrl` để desktop hiển thị URL công khai của tunnel; listener vẫn bind theo `HttpPrefix`.
- Giữ từ chối request trình duyệt nếu origin không khớp URL công khai đã cấu hình.

## Khóa ký và cài đặt demo

> Bản demo này được ký bằng một khóa cập nhật mới. Bản cài hiện tại không tự tin khóa mới; hãy phân phối và cài gói bootstrap/setup 1.0.4 qua kênh tin cậy trước khi thử cập nhật OTA.

Bản phát hành này dùng kênh **pilot** để demo và kiểm tra ban đầu; chưa promote lên stable. Cấu hình `ManualActivation:PublicBaseUrl` bằng URL Cloudflare Tunnel thật trước khi kiểm tra luồng PDA.

## Kiểm thử

- Build ứng dụng Windows Native AOT và bộ UI tests.
- ManualActivationTests: 65 kiểm tra; ManualActivationUiTests: 28 kiểm tra.
- Chưa xác minh tunnel Cloudflare production hay phần cứng dây chuyền.
