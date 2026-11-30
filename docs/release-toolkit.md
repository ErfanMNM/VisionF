# Bộ công cụ phát hành TanTienQR

Bộ công cụ dùng chung một backend cho giao diện Windows và CLI dành cho AI: chọn phiên bản, khóa ký, nền tảng rồi build hoặc build và tải lên GitHub Releases của `ErfanMNM/VisionF`. Bản tải lên đi vào kênh **pilot**; chuyển sang **stable** là thao tác riêng sau khi thử nghiệm.

## Mở giao diện

Chạy `deploy/update/start-release-tool.cmd` trong checkout của dự án, hoặc dùng PowerShell 7.4 trở lên:

```powershell
pwsh -NoProfile -STA -File 'D:/DuAn/VisionF/deploy/update/release-ui.ps1'
```

1. Đọc trạng thái repository và gợi ý phiên bản. Nhập phiên bản `X.Y.Z`; mỗi phần số từ 0 đến 65534. Gợi ý không thay thế việc chọn phiên bản phát hành.
2. Chọn file khóa riêng đã dùng cho các máy cần cập nhật, nhập mật khẩu nếu khóa được mã hóa. Chỉ tạo khóa mới khi bắt đầu một chuỗi tin cậy mới hoặc đã có kế hoạch cài lại bootstrap.
3. Chọn file ghi chú UTF-8, tối đa 8 KiB; chọn `win-x64`, `linux-x64` hoặc cả hai. Mặc định chỉ chọn Windows. Chọn tạo installer khi cần file setup Windows và máy có Inno Setup.
4. Chọn thư mục đầu ra. Mặc định bản build nằm trong `publish/updates/X.Y.Z`; thư mục phiên bản đã tồn tại sẽ bị từ chối để tránh ghi đè.
5. Chọn thao tác, chạy kiểm tra kế hoạch trước. Khắc phục các blocker về Git, khóa và toolchain rồi mới chạy **Build** hoặc **BuildUpload**.
6. Đọc kết quả và log; mở thư mục đầu ra để lấy artifact. Trong khi có tác vụ chạy, chờ kết thúc trước khi khởi động tác vụ khác hoặc đóng công cụ.

UI gọi chính `release-tool.ps1`, không có đường phát hành bỏ qua kiểm tra CLI. Mật khẩu chỉ truyền qua môi trường process con, không đưa vào command line hoặc file cấu hình của UI.

Nút **Tạo / sao lưu khóa…** dùng ô khóa hiện tại để xác định thao tác: để trống ô khóa thì tạo cặp khóa mới; đang chọn một private key thì nhập/sao lưu chính khóa đó, giữ fingerprint. Nhập mật khẩu ít nhất 16 ký tự, xác nhận thao tác rồi chọn **thư mục cha ngoài repo**; UI tạo thư mục bộ khóa mới bên trong và điền đường dẫn private key vừa tạo vào form. Với nguồn mã hóa, mật khẩu đang nhập cũng phải mở được file nguồn.

## Điều kiện máy build

| Thành phần | Khi cần |
|---|---|
| PowerShell 7.4+, Git | Mọi thao tác CLI; Git để đọc source/tag |
| Windows x64, .NET 10 SDK, workload Visual C++ x64 | Build Native AOT Windows |
| Docker đang chạy Linux containers | Khi chọn `linux-x64` từ máy Windows |
| Inno Setup `ISCC.exe` | Khi bật `IncludeInstaller` cho Windows |
| GitHub CLI `gh` đã đăng nhập, quyền phát hành | Upload, BuildUpload, Promote, Withdraw |

Compiler Inno nằm ngoài PATH có thể chọn qua biến môi trường process `INNO_SETUP_COMPILER`. Chỉ cài Docker CLI chưa đủ: Docker engine phải hoạt động. Chọn Windows-only thì không cần build Linux.

## Khóa ký và bàn giao để tự lưu giữ

`NewKey` tạo thư mục khóa **ngoài repository**, từ chối ghi đè và các đường dẫn liên kết không an toàn. Bộ khóa gồm:

| File | Cách sử dụng |
|---|---|
| `update-private.encrypted.pem` | Khóa riêng PKCS#8 được mã hóa bằng mật khẩu; giữ kín, dùng để ký |
| `public-key.spki` | Base64 DER SubjectPublicKeyInfo; được nhúng vào app/launcher và có thể phát hành công khai |
| `key-info.json` | Thông tin khóa, số bit, thời điểm tạo và fingerprint SHA-256 của public DER |

Khóa RSA tối thiểu 3072 bit. Bộ khóa mới dùng AES-256 và PBKDF2/SHA-256 với ít nhất 210.000 vòng cho lớp mã hóa PKCS#8. Mật khẩu phải có ít nhất 16 ký tự; dùng mật khẩu riêng đủ mạnh và lưu trong trình quản lý mật khẩu.

Sao lưu **toàn bộ thư mục khóa** vào nơi riêng do người phát hành quản lý, có ít nhất một bản sao ngoại tuyến. Lưu mật khẩu ở nơi tách biệt; mất file hoặc mất mật khẩu đều làm mất khả năng ký tiếp. Sau khi sao lưu, thử `KeyInfo` từ bản sao và đối chiếu fingerprint. Không gửi file khóa hoặc mật khẩu qua Git, release asset, log, Telegram hay nội dung chat. Windows áp dụng quyền truy cập hạn chế cho thư mục khóa; tài khoản đang đăng nhập và quản trị máy vẫn có thể truy cập bộ nhớ khi đang ký.

### Tạo bộ khóa mới

Các ví dụ sau chạy trong PowerShell 7.4+, không gõ mật khẩu trực tiếp vào lịch sử lệnh:

```powershell
$tool = 'D:/DuAn/VisionF/deploy/update/release-tool.ps1'
New-Item -ItemType Directory -Path 'C:/ReleaseKeys' -Force | Out-Null
$env:VISIONF_RELEASE_KEY_PASSWORD = Read-Host 'Mật khẩu khóa, ít nhất 16 ký tự' -MaskInput
try {
    & $tool -Action NewKey -KeyDirectory 'C:/ReleaseKeys/TanTienQR-main' -Json
    if ($LASTEXITCODE -ne 0) { throw 'Không tạo được bộ khóa; xem kết quả và log.' }
}
finally { $env:VISIONF_RELEASE_KEY_PASSWORD = $null }
```

### Nhập và bảo vệ khóa đang dùng

Nếu đã có máy cài app/launcher, ưu tiên nhập đúng private key cũ. `SourceSigningKeyPath` đọc khóa đó và xuất bản sao mã hóa, giữ nguyên cặp khóa và fingerprint; không thay file nguồn:

```powershell
$env:VISIONF_RELEASE_KEY_PASSWORD = Read-Host 'Mật khẩu bộ khóa mã hóa' -MaskInput
try {
    & $tool -Action NewKey `
      -SourceSigningKeyPath 'C:/ExistingReleaseKeys/update-private.pem' `
      -KeyDirectory 'C:/ReleaseKeys/TanTienQR-imported' -Json
    if ($LASTEXITCODE -ne 0) { throw 'Không nhập được khóa.' }

    & $tool -Action KeyInfo `
      -SigningKeyPath 'C:/ReleaseKeys/TanTienQR-imported/update-private.encrypted.pem' -Json
}
finally { $env:VISIONF_RELEASE_KEY_PASSWORD = $null }
```

Toolkit đọc cả PEM riêng cũ chưa mã hóa và PKCS#8 mã hóa. Với nguồn đã mã hóa, cung cấp đúng mật khẩu nguồn qua biến môi trường được chọn; xem thông báo CLI nếu mật khẩu không đúng. Có thể đổi tên biến bằng `KeyPasswordEnvironmentVariable` khi tích hợp secret manager. Không truyền giá trị mật khẩu vào tham số của script.

### Fingerprint và chuỗi tin cậy

Fingerprint là SHA-256 của **DER SPKI sau khi giải mã base64**, không phải hash của file văn bản `public-key.spki`. Đối chiếu fingerprint của `KeyInfo` với hồ sơ phát hành/bộ cài đã được người phát hành xác nhận tin cậy. File public key mới tải về đứng riêng không đủ chứng minh rằng máy đang cài tin khóa đó.

App và launcher xác minh manifest bằng RSA/SHA-256, padding PKCS#1 v1.5, với public key đã nhúng lúc build. Giữ **cùng khóa** cho những bản cập nhật kế tiếp. Đổi mật khẩu mã hóa hoặc nhập lại chính khóa cũ không đổi trust; sinh cặp khóa mới thì đổi trust. Máy cũ không chấp nhận bản update ký bằng khóa mới chỉ vì release có kèm public key mới. Nếu mất private key hoặc chủ động đổi cặp khóa, phải phân phối bootstrap/installer mới qua kênh tin cậy và cài lại trên các máy liên quan.

Khóa updater này tách biệt với khóa cấp license. Nó cũng **không phải chứng thư Authenticode**: chữ ký manifest không làm Windows tự hiển thị nhà phát hành đã xác minh cho file setup. Quy trình này không tự mua, cấp hoặc áp dụng chứng thư ký mã Windows.

### Lưu ý với bộ artifact 1.0.1 đã có

Trong đợt bàn giao ngày 30/11/2026, public key của bộ artifact `1.0.1` được đối chiếu có fingerprint `475f2c66a1ad201e0c3e5afeeefcc8873158191c3f1f8963492e637492471122`. Khóa lịch sử `1.0.0` có fingerprint `6d44c7a4e9be69565d295381fca9bda5bb94b0da8be0a4256d04b82a5a22ae84`, khác cặp khóa của bộ `1.0.1` này. Bản sao mã hóa khóa lịch sử chỉ bảo toàn khóa lịch sử; nó không khôi phục khóa riêng của `1.0.1`.

Muốn OTA cho máy đang tin public key của bộ `1.0.1` này, phải khôi phục đúng private key có fingerprint tương ứng. Nếu không còn private key đó, dùng khóa mới cho bộ bootstrap/installer mới và cài lại qua kênh tin cậy; không công bố bản ký bằng khóa mới với kỳ vọng app cũ sẽ tự chấp nhận. Bộ khóa mới và bản sao khóa lịch sử được bàn giao thành hai thư mục riêng để người vận hành chọn đúng chuỗi tin cậy.

## Chuẩn bị source phát hành

`Build` và `BuildUpload` lấy snapshot từ Git tag đúng `vX.Y.Z`, yêu cầu tag trỏ tới HEAD và working tree sạch. Source chưa commit, file untracked hoặc deletion đang chờ đều phải được xử lý có chủ đích trước; không xóa thay đổi để vượt kiểm tra.

Toolkit không tự commit, tạo tag hoặc push. Đầu mối phát hành phải duyệt source, chạy test, commit rồi tạo tag. **Push tag `v*` có thể tự kích hoạt workflow `.github/workflows/release.yml` đang có**; chọn một đầu mối phát hành và tránh để CI lẫn toolkit cùng upload một phiên bản.

Upload còn yêu cầu tag trên `origin` trỏ đúng commit local, repository đích đúng `ErfanMNM/VisionF` và công khai, tài khoản `gh` có quyền. `BuildUpload` kiểm tra điều kiện upload trước khi dành thời gian build. Một bản local do `deploy/install/build-windows.ps1` tạo có `tag=local`/`localBuild=true` không được coi là artifact release; không sửa metadata của bản local để lách kiểm tra.

Ghi chú, khóa và thư mục đầu ra phải được chuẩn bị trước. Khóa luôn để ngoài repo; notes có thể đặt ngoài repo để không tạo file untracked lúc phát hành. Bản release không mang license, cấu hình riêng của máy, database hoặc private key.

## CLI cho AI và automation

Entry point: `deploy/update/release-tool.ps1`. Gọi script bằng danh sách tham số tách biệt, không ghép đường dẫn do người dùng nhập vào biểu thức shell. `-Json` chọn giao thức máy đọc; **input là tham số CLI, output là JSON**, không phải JSON-RPC hoặc server HTTP.

Automation có thể dùng [JSON Schema của tham số](../deploy/update/release-tool.schema.json) để kiểm tra đối tượng đầu vào rồi ánh xạ từng thuộc tính sang tham số có tên của CLI. Các boolean đúng được truyền thành switch; mảng `RuntimeIdentifiers` được nối bằng dấu phẩy thành một token khi gọi `pwsh -File`. Schema không phải endpoint nhận JSON: luôn truyền `-Json` ở lệnh thực tế, và backend vẫn kiểm tra đầy đủ các điều kiện phụ thuộc action.

| Action | Kết quả/thay đổi |
|---|---|
| `Status` | Đọc HEAD, dirty, tag, phiên bản gợi ý, tình trạng có tool và đường dẫn khóa mặc định |
| `Plan` | Kiểm tra đầu vào, trả kế hoạch và blocker của `Operation`; không build hoặc phát hành |
| `NewKey` | Tạo mới hoặc nhập khóa thành bộ PKCS#8 mã hóa ngoài repo |
| `KeyInfo` | Đọc metadata/fingerprint và xác nhận khóa có thể ký |
| `Build` | Build, ký và tự kiểm tra artifact từ tag sạch; chưa upload |
| `Upload` | Xác minh artifact đã có và tải lên kênh pilot |
| `BuildUpload` | Kiểm tra upload, build rồi upload pilot khi build thành công |
| `Promote` | Chuyển pilot đã xác minh sang stable; bắt buộc `PilotVerified` |
| `Withdraw` | Chuyển toàn release về nháp; giữ artifact |

### Status và kế hoạch

```powershell
& $tool -Action Status -Json

$env:VISIONF_RELEASE_KEY_PASSWORD = Read-Host 'Mật khẩu khóa' -MaskInput
try {
    & $tool -Action Plan -Operation BuildUpload -Version '1.2.3' `
      -SigningKeyPath 'C:/ReleaseKeys/TanTienQR-main/update-private.encrypted.pem' `
      -NotesPath 'C:/ReleaseNotes/1.2.3.md' `
      -RuntimeIdentifiers @('win-x64') -IncludeInstaller -Json
}
finally { $env:VISIONF_RELEASE_KEY_PASSWORD = $null }
```

`Plan` mặc định lập kế hoạch `BuildUpload`. Dùng `-Operation Build` khi chỉ muốn kiểm tra build. Action `Plan` có thể trả `success=true` vì đã lập được kế hoạch nhưng `data.canRun=false` và `data.blockers` còn lỗi; AI phải kiểm tra cả hai trước khi chuyển sang thao tác thực thi. Trạng thái có tool trên PATH không chứng minh toolchain, Docker, GitHub auth hay cả pipeline đã hoạt động; đọc kết quả preflight cho thao tác thực tế.

### Build và upload

Ví dụ cho một phiên bản **đã được duyệt**, có tag sạch và remote đúng; `1.2.3` chỉ là số minh họa:

```powershell
$env:VISIONF_RELEASE_KEY_PASSWORD = Read-Host 'Mật khẩu khóa' -MaskInput
try {
    $request = @{
        Action = 'BuildUpload'
        Version = '1.2.3'
        SigningKeyPath = 'C:/ReleaseKeys/TanTienQR-main/update-private.encrypted.pem'
        NotesPath = 'C:/ReleaseNotes/1.2.3.md'
        RuntimeIdentifiers = @('win-x64')
        IncludeInstaller = $true
        Json = $true
    }
    $json = & $tool @request
    $code = $LASTEXITCODE
    $result = $json | ConvertFrom-Json
    if ($code -ne 0 -or -not $result.success) {
        throw "Phát hành thất bại; đọc error và logPath trong kết quả."
    }
    $result
}
finally { $env:VISIONF_RELEASE_KEY_PASSWORD = $null }
```

Đổi thành `Action='Build'` để chỉ build. Chọn cả hai nền tảng bằng `RuntimeIdentifiers=@('win-x64','linux-x64')` khi gọi trong PowerShell, hoặc truyền một token `-RuntimeIdentifiers 'win-x64,linux-x64'` khi gọi qua `pwsh -File` từ automation. Metadata `bootstrapSha256` và asset được tạo theo đúng các RID đã chọn. `IncludeInstaller` dành cho Windows; bỏ chọn khi không cần setup hoặc khi chỉ build Linux. Khi build, đích luôn là `OutputRoot/Version`; `ReleaseDirectory` dùng để chọn artifact có sẵn cho upload/promote, không đổi được đích build sang đường dẫn khác.

Để upload lại bộ đã build mà không ký lại:

```powershell
& $tool -Action Upload -Version '1.2.3' `
  -ReleaseDirectory 'D:/DuAn/VisionF/publish/updates/1.2.3' `
  -RuntimeIdentifiers @('win-x64') -Json
```

Upload kiểm lại manifest đã ký, package/bootstrap, metadata, tag và hash/digest asset. Khóa riêng không cần cho upload/promote; public key được lấy trong bộ artifact. Không ghi đè asset đã công bố. Release nháp bị gián đoạn có thể tiếp tục sau khi đối chiếu trạng thái; nếu artifact khác, dùng phiên bản mới thay vì sửa bản cũ.

### JSON và exit code

Khi có `-Json`, stdout của một action là một JSON object với đúng envelope:

```json
{
  "success": true,
  "action": "Status",
  "data": {},
  "error": null,
  "logPath": null
}
```

`data` thay đổi theo action; ví dụ `Status` cung cấp `repoRoot`, `head`, `dirty`, `tags`, `suggestedVersion`, `tools` và `defaultSigningKeyPath`. Khi có lỗi, `success=false`, `error` chứa chi tiết an toàn để chẩn đoán và process trả exit code khác 0. `logPath` có thể trỏ đến log local; lưu đường dẫn này cùng kết quả trong hồ sơ build. Không coi một dòng log có chữ thành công là kết quả cuối nếu process lỗi. Lỗi cú pháp/binding của PowerShell xảy ra trước entry point có thể xuất stderr thay vì envelope; automation vẫn phải kiểm exit code và lỗi parse JSON.

Backend giữ stdout JSON tách khỏi log của `dotnet`, Docker và `gh`. Không ghi private key hoặc mật khẩu vào request, log, kết quả hay prompt AI. Secret manager của automation chỉ cấp mật khẩu qua môi trường process; xóa biến ở process cha sau khi dùng. AI chỉ tạo bộ khóa mới, build hoặc gọi thao tác remote trong phạm vi đã được người vận hành cho phép.

Với các thao tác dài, mặc định log nằm dưới `publish/release-tool-logs/`. Có thể truyền `-LogPath` để chọn một **file `.log` mới**, có thư mục cha đã tồn tại; backend kiểm tra đường dẫn và từ chối ghi đè. UI dùng lựa chọn này để hiển thị log trong lúc process chạy. Sau khi process kết thúc, lấy đường dẫn log chính thức từ trường `logPath` trong envelope, đồng thời kiểm tra exit code và `success`.

## Pilot, stable và rút bản

Sau `Upload`/`BuildUpload`, thử cập nhật trên máy pilot của từng RID được phát hành: khởi động qua launcher, license hợp lệ, dữ liệu/config giữ nguyên, thiết bị cần dùng hoạt động và rollback thử trên máy lab. Sau khi xác nhận thực tế, promote **cùng bộ artifact**, không build/ký lại:

```powershell
& $tool -Action Promote -Version '1.2.3' `
  -ReleaseDirectory 'D:/DuAn/VisionF/publish/updates/1.2.3' `
  -RuntimeIdentifiers @('win-x64') -PilotVerified -Json
```

`PilotVerified` là xác nhận của đầu mối vận hành rằng đã thử pilot; không thay thế việc chạy thử. Script còn kiểm tra phiên bản pilot mới nhất, mới hơn stable và digest các asset.

```powershell
& $tool -Action Withdraw -Version '1.2.3' -Json
```

Withdraw áp dụng cho **toàn release**, kể cả khi trước đó chỉ chọn một RID. Nó không gỡ bản đã cài trên máy khách. Worker có cache metadata nên việc rút bản có độ trễ; xem [kiến trúc cập nhật GitHub/Cloudflare](cloudflare-updates.md).

## Lỗi thường gặp

| Thông báo/triệu chứng | Xử lý |
|---|---|
| Source bẩn hoặc tag không trùng HEAD | Xem `git status`; bảo toàn, duyệt và commit đúng thay đổi; chọn tag đúng |
| Tag remote thiếu/sai | Xác minh đầu mối CI/local, commit/tag đích rồi mới push đúng tag |
| Không đọc được khóa hoặc sai mật khẩu | Chọn private PEM đúng, cấp lại biến mật khẩu, kiểm tra fingerprint bằng `KeyInfo` |
| Thiếu quyền ký/private key | Public SPKI không thể thay cho private key; lấy lại bộ khóa đã sao lưu |
| Thư mục output tồn tại | Giữ bộ cũ để đối chiếu; chọn output mới hoặc phiên bản mới có chủ đích |
| Docker engine không hoạt động | Bật Linux engine hoặc chỉ chọn Windows nếu đó là nền tảng cần phát hành |
| Không tìm thấy ISCC | Cài/chọn compiler Inno hoặc bỏ `IncludeInstaller` |
| `gh` chưa đăng nhập/không đủ quyền | Đăng nhập bằng tài khoản được cấp quyền; không nhúng token vào app |
| Asset remote khác hash hoặc release đã công bố | Dừng, kiểm tra trạng thái release; không force overwrite |
| Khóa mới không được app cũ chấp nhận | Nhập đúng khóa cũ hoặc triển khai bootstrap mới qua kênh tin cậy |

## Kiểm thử công cụ

```powershell
pwsh -NoProfile -File deploy/update/test-toolkit.ps1
pwsh -NoProfile -File deploy/update/test-release.ps1
dotnet run --project tools/UpdateTests -c Release
```

Các test fixture/mocked GitHub không tự chứng minh đã upload thật, đã cài trên thiết bị thật hoặc đã chạy GitHub Actions. Một lần phát hành chỉ hoàn tất khi đã đối chiếu artifact, kết quả remote và nghiệm thu pilot theo các nền tảng thực sự chọn.
