# Phát hành và phục hồi TanTienQR qua GitHub Releases

Để chọn phiên bản/khóa ký bằng UI Windows hoặc gọi CLI JSON cho AI, xem [bộ công cụ phát hành](release-toolkit.md). Toolkit mặc định chỉ chọn `win-x64`; chọn thêm `linux-x64` khi cần và giữ cùng danh sách RID khi build, upload và promote. Các lệnh backend cũ bên dưới vẫn dùng được; mặc định trực tiếp của chúng có thể là cả hai RID.

TanTienQR kiểm tra license và mã máy tại chỗ; portal kiểm tra chứng thư đã cấp, hạn dùng và trạng thái thu hồi trong D1. Khi người dùng kiểm tra cập nhật, app vẫn gọi API HTTPS của portal. Worker kiểm tra license trước, sau đó đọc manifest và gói cài từ GitHub Releases của `ErfanMNM/VisionF`.

GitHub là nơi lưu artifact phát hành; Cloudflare Worker và D1 vẫn cung cấp API cập nhật có kiểm soát license. Không cần bucket R2 hoặc AWS CLI cho artifact. Repo hiện công khai, vì vậy asset trong Releases cũng tải công khai trực tiếp được. Worker chỉ kiểm soát luồng tải trong app; chữ ký RSA đã nhúng trong app/launcher mới là điều kiện để cài gói. Không dùng GitHub tag hoặc release notes làm bằng chứng tin cậy thay cho chữ ký manifest.

Worker cache metadata GitHub mặc định 300 giây qua `UPDATE_METADATA_CACHE_TTL_SECONDS`; kiểm tra license D1 vẫn chạy ở mỗi request, còn phản hồi cho app vẫn `no-store`. Việc rút bản có thể mất tối đa 5 phút để có hiệu lực ở mọi cache. Tăng TTL nếu lượng kiểm tra cao; GitHub giới hạn request API ẩn danh, xem [quota REST API](https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api).

Các endpoint app đang dùng giữ nguyên `/api/updates/v1/check` và `/api/updates/v1/download`. App gửi license, RID, channel và phiên bản tải xuống cho Worker; không gửi license sang GitHub. Cấu hình mặc định vẫn lấy URL từ `LicensePortal:BaseUrl`, channel `stable`. Worker chỉ truy cập repo cố định `ErfanMNM/VisionF`; request app không thể chọn URL hoặc repository.

## Kênh và tên asset

Tag phát hành phải là `vX.Y.Z`, với mỗi phần số từ 0 đến 65534. Worker chọn phiên bản số cao nhất trong tối đa 100 release đã công bố cho kênh tương ứng:

- `stable`: release không phải prerelease.
- `pilot`: release prerelease.
- Release nháp không được chọn. Khi rút bản, chuyển release về nháp để Worker bỏ qua; các asset được giữ lại.

Mỗi RID được chọn có ba asset `manifest-RID.json`, `package-RID.zip`, `bootstrap-RID.zip`; mọi release có thêm `release.json` và `public-key.spki`. Bộ đầy đủ hai nền tảng có:

```text
manifest-win-x64.json
package-win-x64.zip
bootstrap-win-x64.zip
manifest-linux-x64.json
package-linux-x64.zip
bootstrap-linux-x64.zip
release.json
public-key.spki
```

Ba asset nền tảng được đổi tên từ `manifest.json`, `package.zip` và `bootstrap.zip` trong output build. Manifest giữ nguyên envelope đã ký; app kiểm tra chữ ký, RID, kích thước, SHA-256 và danh sách file trước khi cài. Worker trả nguyên manifest, rồi stream gói đúng phiên bản/RID. Nếu release đổi sau bước kiểm tra, download cũ bị từ chối để app kiểm tra lại.

Khi thư mục phát hành có installer/TanTienQR-X.Y.Z-win-x64-setup.exe, script còn đính kèm file đó và checksum .exe.sha256 sau khi xác minh SHA-256. Bộ phát hành cũ chỉ có bootstrap vẫn hợp lệ. Các file dành cho updater giữ nguyên tên ngắn theo RID ở trên; tên bộ cài có thêm phiên bản để dễ nhận biết.

## Pipeline GitHub Actions

Workflow .github/workflows/release.yml chạy khi push tag vX.Y.Z. Job Windows build Native AOT và installer bằng deploy/install/build-windows.ps1; job Linux nhận đúng artifact Windows của cùng lượt chạy, build Native AOT Linux trên Ubuntu rồi ghép bộ kết quả. Hai job không yêu cầu Docker trên runner Windows. Job Linux xác nhận commit/tag/khóa công khai của artifact Windows, kiểm tra hai package, rồi gọi github-release.ps1 -Action Upload để công bố **pilot**. Stable chưa thay đổi.

Trong environment tantien-release, cấu hình secret TANTIEN_UPDATE_SIGNING_KEY_PEM_B64 chứa base64 của file PEM RSA dùng cho các bản cập nhật. Cần giữ nguyên cùng khóa với bộ cài đang dùng; không sinh khóa mới cho từng lượt chạy. Khóa Windows chỉ ghi vào thư mục tạm ngoài repo và được xóa ở bước finally; job Linux chỉ nhập khóa vào đối tượng RSA trong bộ nhớ. Không cần R2/AWS credentials cho pipeline này.

Workflow .github/workflows/promote-stable.yml nhận version và xác nhận pilot_verified. Nó tải đúng bộ asset pilot từ GitHub, dựng lại cây release cục bộ và gọi github-release.ps1 -Action Promote. Script kiểm chữ ký/package/bootstrap, tag/commit và digest mọi asset có mặt, gồm installer/checksum, trước khi chuyển prerelease sang stable. Environment tantien-updates-stable nên có required reviewer. Promote không build hoặc ký lại.

Một bộ cài local có tag=local và localBuild=true dùng để cài thử; nó không phải artifact phát hành từ tag và bị script GitHub từ chối. Workflow chỉ đổi metadata sang tag sau khi đã xác nhận commit nguồn bằng tag và working tree sạch. Trước khi đẩy tag đầu tiên, phải đưa các workflow, build scripts và thay đổi source vào đúng commit đã kiểm thử; không đẩy tag chỉ để thử pipeline trên source chưa duyệt.

## Chuẩn bị khóa và build

Chạy các lệnh từ repo với PowerShell 7.4 trở lên. Máy build chuẩn cần .NET 10 SDK, C++ Build Tools cho Windows Native AOT và Docker dùng Linux containers để build cả Windows x64 và Linux x64. GitHub CLI `gh` phải cài và đăng nhập bằng tài khoản có quyền tạo Release trong repo. Vì repo công khai, Worker không cần GitHub token; không đặt token trong app hoặc cấu hình Worker.

Giữ khóa RSA phát hành riêng, tối thiểu 3072 bit, dạng PEM, ngoài repo. Không dùng khóa cấp license. Khóa riêng ký manifest; khóa công khai `public-key.spki` là base64 DER SPKI, được nhúng vào app và launcher lúc build. Toolkit hỗ trợ bộ PKCS#8 mã hóa bằng mật khẩu và nhập khóa cũ để giữ nguyên fingerprint; xem [quản lý khóa](release-toolkit.md#khóa-ký-và-bàn-giao-để-tự-lưu-giữ). Sao lưu file mã hóa và mật khẩu tách biệt. Đổi cặp khóa yêu cầu cài bootstrap mới trên máy khách hiện tại; chỉ đính kèm public key mới vào release không đổi được trust của app đã cài. Khóa updater không phải chứng thư Authenticode Windows.

Tạo tag tại source đã duyệt và build release sạch. Mỗi phiên bản phải tăng, không dùng lại tag hoặc ghi đè artifact:

```powershell
git tag -a v1.2.3 -m "TanTienQR 1.2.3"
pwsh -NoProfile -File deploy/update/build-release.ps1 `
  -Version 1.2.3 `
  -SigningKeyPath 'D:/TanTienReleaseKeys/update-private.pem' `
  -NotesPath 'D:/TanTienReleaseNotes/1.2.3.md'
```

Build script lấy snapshot từ đúng tag, kiểm tra tag trùng HEAD và working tree sạch, build các RID được chọn, ký manifest và tự kiểm tra chữ ký/SHA. Lệnh backend trên mặc định build hai RID; có thể truyền `-RuntimeIdentifiers @('win-x64')` khi gọi từ PowerShell để chỉ build Windows. Output chuẩn là `publish/updates/1.2.3`, gồm các thư mục RID đã chọn, khóa công khai và metadata release. Nếu thư mục output đã có, script dừng; không ghi đè gói cũ. Toolkit không tự commit, tag hoặc push. Push tag `v*` cũng có thể kích hoạt workflow phát hành hiện có; chỉ chọn một đầu mối CI/local cho cùng phiên bản.

Mỗi gói update chỉ chứa app và thư viện native. Bootstrap lần đầu chứa launcher cùng helper máy in Windows. Cả hai không chứa license, cấu hình máy, database hoặc symbols. Giữ `release.json` và `public-key.spki` cạnh các thư mục platform đã chọn.

## Upload pilot, promote stable và rút bản

Sau khi kiểm thử source, đẩy commit/tag đã duyệt lên `origin`. Script yêu cầu tag remote trỏ cùng commit HEAD, working tree sạch, repo đúng và public. Lệnh Upload xác minh lại chữ ký manifest và hash package, tạo release nháp, tải asset còn thiếu, so sánh SHA-256/kích thước với GitHub rồi mới công bố release dưới dạng prerelease cho kênh pilot:

```powershell
pwsh -NoProfile -File deploy/update/github-release.ps1 `
  -Action Upload -Version 1.2.3 `
  -ReleaseDirectory 'publish/updates/1.2.3'
```

`PublicKeyPath` mặc định là `public-key.spki` trong thư mục release. Có thể truyền `-NotesPath` nếu cần notes riêng. Script không ghi đè asset đã có: asset trùng tên nhưng sai hash làm thao tác dừng. Release nháp bị gián đoạn có thể chạy lại để upload phần còn thiếu; release đã công bố không được sửa asset, hãy build phiên bản mới.

Với bộ Windows-only, truyền `-RuntimeIdentifiers @('win-x64')` cho cả `Upload` và `Promote` của backend, hoặc dùng toolkit với cùng RID. Không đổi danh sách RID giữa hai bước. Không cần private key khi chỉ xác minh/upload bộ artifact đã ký. `Withdraw` vẫn rút toàn release, không chỉ một RID.

Thử cập nhật trên máy pilot Windows và Linux khi dây chuyền rảnh. Sau khi xác nhận cài thành công, dữ liệu/config/license giữ nguyên và rollback hoạt động, promote chính release đó sang stable:

```powershell
pwsh -NoProfile -File deploy/update/github-release.ps1 `
  -Action Promote -Version 1.2.3 `
  -ReleaseDirectory 'publish/updates/1.2.3'
```

Promote kiểm tra lại bộ asset đã ký và yêu cầu phiên bản mới hơn stable hiện tại, rồi chuyển prerelease thành release ổn định. Để rút bản lỗi khỏi cả hai kênh:

```powershell
pwsh -NoProfile -File deploy/update/github-release.ps1 -Action Withdraw -Version 1.2.3
```

Withdraw chuyển release thành draft, giữ tag và asset để kiểm tra hoặc khôi phục. Release bị rút sẽ không được chọn cho các lần kiểm tra mới; thiết bị đã cài bản đó cần một bản sửa với số phiên bản cao hơn.

## Cài bootstrap lần đầu và rollback

Máy chưa có launcher phải được cài bootstrap khi dây chuyền dừng. Sao lưu thư mục app và dữ liệu trước. Tải `bootstrap-win-x64.zip` hoặc `bootstrap-linux-x64.zip` từ đúng GitHub Release; đối chiếu SHA-256 với `release.json` lấy qua kênh tin cậy. Giải nén vào thư mục cài đặt có quyền ghi, giữ `appsettings.json`, `license.lic`, log và database của máy, rồi đổi shortcut/autostart để mở `TanTienLauncher.exe` hoặc `TanTienLauncher`.

Trên Linux cần giữ quyền thực thi của launcher và app. Tài khoản chạy phải có quyền ghi thư mục cài đặt; dùng ổ đĩa cục bộ. V1 hỗ trợ desktop, chưa tích hợp supervisor/systemd/kiosk tự khởi động lại.

Trong **Thông tin → Cập nhật**, quản trị viên kiểm tra và cài lúc dây chuyền rảnh. App khóa intake, chờ lượt đang xử lý và persistence hoàn tất, sau đó mới thay binary. Launcher sao lưu file và ghi journal trước khi thay; nếu bản mới không xác nhận khởi động thành công trong 60 giây, launcher phục hồi binary cũ. Nếu giao dịch bị ngắt, lần chạy launcher kế tiếp khôi phục giao dịch dang dở. Thư mục `.tantien-updates` chứa journal/backup; không xóa khi giao dịch còn hoạt động.

Trước khi promote stable, thử trên máy lab: mất mạng, license hết hạn/thu hồi, manifest hoặc ZIP sai chữ ký/hash, sai RID, asset thiếu, update bị rút giữa hai request, app khởi động lỗi, tệp khóa hoặc không đủ quyền ghi. Không mô phỏng mất điện hoặc phá gói trên máy sản xuất. Rollback binary không khôi phục dữ liệu cũ và không đảo migration không tương thích.

## Kiểm tra local

Các kiểm tra Worker và release không gọi GitHub thật khi chạy bộ test:

```powershell
cd license-portal
npm run check
npm test
cd ..
pwsh -NoProfile -File deploy/update/test-release.ps1
pwsh -NoProfile -File deploy/update/test-toolkit.ps1
dotnet run --project tools/UpdateTests -c Release
dotnet run --project tools/UpdateSafetyTests -c Release
dotnet run --project tools/UpdateSendTests -c Release
```

Test local không thay thế cài thử trên từng nền tảng được chọn, kiểm tra license thật qua Worker đã deploy hoặc thử rollback trên máy lab. Chỉ công bố release khi manifest và asset của mọi RID thực sự phát hành đã được xác minh.
