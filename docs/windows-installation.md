# Cài TanTienQR trên Windows 11

## Bộ cài Windows x64

Lấy file `TanTienQR-X.Y.Z-win-x64-setup.exe` và `.exe.sha256` trong thư mục `installer/` của bộ artifact đã được người phát hành xác minh, hoặc từ GitHub Release đã duyệt. Đối chiếu SHA-256 trước khi chạy. Có thể tạo bộ này qua [UI/CLI phát hành](release-toolkit.md) với RID `win-x64` và `IncludeInstaller`.

### Hồ sơ bộ cài local 1.0.0

Hồ sơ kiểm chứng ngày 30/11/2026 ghi nhận bộ cài tại đường dẫn dưới đây. Đây là đường dẫn artifact local của lần kiểm chứng, không bảo đảm file còn có trên mọi checkout:

    publish/windows-installer/1.0.0/installer-final/TanTienQR-1.0.0-win-x64-setup.exe

File cùng tên với đuôi .sha256 chứa SHA-256 để đối chiếu.

Bản cài này dành cho Windows 11 x64. App và launcher là Native AOT; helper máy in là self-contained. Không cần cài thêm .NET Runtime. Chưa có chữ ký Authenticode cho file setup.

## Cài và khởi động

1. Chạy file setup. Thư mục mặc định là %LOCALAPPDATA%\Programs\TanTienQR; cài theo tài khoản hiện tại.
2. Mở TanTienQR từ shortcut. Shortcut gọi TanTienLauncher.exe để giữ cơ chế staging/rollback.
3. Đăng nhập lần đầu bằng admin/admin; hệ thống buộc đổi mật khẩu lần đầu theo cơ chế tài khoản hiện có.
4. Nhập hoặc yêu cầu license hợp lệ cho mã máy từ trang quản lý license. Bộ cài không mang license có sẵn.
5. Cấu hình địa chỉ thiết bị, dữ liệu PO và thông tin Checkee cho đúng máy trước khi bật sản xuất.

Bộ cài cung cấp appsettings.json cho máy mới: PLC, máy quét cầm tay, máy in, gateway, PO listener, gửi Checkee và web nhúng đều tắt. Camera chỉ trỏ về loopback và listener PDA chỉ lắng nghe loopback. Không mang cấu hình máy phát triển, API key, database hoặc license thật.

## Nâng cấp và gỡ

- Thoát ứng dụng trước khi cài bản mới.
- Cài vào đúng thư mục cũ. Setup chỉ tạo appsettings.json khi file chưa tồn tại, không thay cấu hình đã có.
- Cấu hình, license.lic, logs/ và database do app tạo được giữ lại khi cài đè hoặc gỡ ứng dụng.
- Dữ liệu cũ nằm ngoài thư mục cài không được tự di chuyển. Với bộ portable trước đây, sao lưu và chọn đúng thư mục có quyền ghi trước khi chuyển sang launcher.

## Cập nhật từ xa

Khóa xác minh RSA được nhúng vào app và launcher lúc build. Script local cũ mặc định tìm/tạo private key tại `%LOCALAPPDATA%\TanTienQR\release-keys\update-private.pem`; đường dẫn mặc định không chứng minh file còn tồn tại hoặc đúng khóa của máy đang cài. Trước khi phát hành tiếp, xác minh fingerprint với bộ cài/hồ sơ phát hành đã tin cậy và dùng chính private key tương ứng. Không đưa khóa vào bộ cài, Git hoặc tài liệu công khai.

Toolkit có thể nhập khóa đang dùng thành bộ PKCS#8 mã hóa, giữ nguyên public key; xem [hướng dẫn khóa và sao lưu](release-toolkit.md#khóa-ký-và-bàn-giao-để-tự-lưu-giữ). Khóa mới không tự thay thế trust của app cũ. Nếu không còn private key đúng, cần cài lại bootstrap/installer mang public key mới qua kênh tin cậy.

Gói local 1.0.0 chưa phải GitHub Release và không tự bật cập nhật production. Trước khi dùng từ xa cần cấu hình secret TANTIEN_UPDATE_SIGNING_KEY_PEM_B64 bằng đúng khóa này, đưa source đã duyệt vào tag mới, công bố pilot, triển khai Worker dùng GitHub Releases rồi mới promote stable sau thử nghiệm. Xem [quy trình Cloudflare và GitHub](cloudflare-updates.md).

## Tạo lại bộ Windows

Chạy PowerShell 7.4+ trên Windows có .NET 10 SDK, workload Visual C++ x64 và Inno Setup compiler:

    pwsh -NoProfile -File deploy/install/build-windows.ps1 -Version X.Y.Z -SigningKeyPath C:/ReleaseKeys/update-private.pem

Nếu dùng compiler nằm ngoài PATH, đặt biến môi trường INNO_SETUP_COMPILER trỏ tới ISCC.exe trước khi build. Script tạo package update đã ký, bootstrap, public-key.spki, release.json và installer cùng checksum trong publish/windows-installer/X.Y.Z/. Script dừng nếu output đã tồn tại và không tự commit, tag, upload hoặc deploy.

Đây là đường build local dùng PEM cũ chưa mã hóa; metadata `tag=local` không được upload như release chính thức. Với bộ khóa mã hóa và source sạch đã gắn tag, dùng [release toolkit](release-toolkit.md), chọn `win-x64` và bật `IncludeInstaller`. Toolkit build từ snapshot tag và có thể upload pilot; Promote stable là bước riêng. Workflow tag trong `.github/workflows/release.yml` build native Windows/Linux riêng, ghép đúng artifact cùng commit và cùng khóa trước khi công bố pilot. Tránh chạy cả workflow và upload local cho cùng phiên bản.

## Kiểm chứng ngày 30/11/2026

- Native AOT Windows app/launcher và helper self-contained: publish thành công.
- Package được kiểm bằng UpdatePackage.ReadManifest/StageAsync: 6 tệp hợp lệ.
- Installer cuối: biên dịch Inno Setup thành công; SHA-256 đối chiếu với sidecar.
- Cài mới, cài đè, gỡ: thành công; hash config/license/database thử không đổi.
- Startup thử: launcher mở được cửa sổ TanTienQR từ bootstrap không kèm license.
- Updater .NET: 14/14 test đạt.
- Worker/license GitHub release backend: 21/21 test local đạt; tsc --noEmit thành công.
- Release tooling: 49/49 assertion đạt với fake gh/git, không phát hành ra GitHub thật.

Chưa xác minh thiết bị PLC/máy in thật, Checkee production, nâng cấp qua Internet với license thật, GitHub Actions thực tế hoặc Worker GitHub backend đã deploy. Không coi test local là chứng cứ phát hành production.
