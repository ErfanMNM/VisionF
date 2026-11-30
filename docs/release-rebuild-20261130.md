# Quy trình QA — dựng lại TanTienQR 1.0.0 / 1.0.1

Tài liệu quy định phạm vi và bằng chứng cần thu thập cho lượt dựng lại ngày 30/11/2026. Kết quả thực thi, hash cuối, log, quyết định phát hành và giới hạn quan sát được lưu **ngoài repository** trong office điều phối và ghi chú GitHub Releases; không sửa tài liệu này sau build để điền kết quả. Tham chiếu bộ thực tế bằng tag, release assets và `release.json`, không lấy working tree đang thay đổi làm nguồn bằng chứng.

## Phạm vi phát hành và version

- Windows x64: ứng dụng và launcher Native AOT; helper máy in là binary self-contained. Setup chỉ được công bố khi compiler tạo thành công và checksum được đối chiếu. Linux không thuộc cam kết của lượt này.
- Cả hai bản được dựng từ source freeze đã duyệt; giá trị build `Version=1.0.0` hoặc `Version=1.0.1` quyết định phiên bản từng bộ. Default dev không được thắng global build property.
- Main/status, hai vùng About, Dev và CurrentVersion updater dùng chung version của ứng dụng đang chạy, format `X.Y.Z`, không có phần thứ tư hoặc `+commit`. Diagnostic native `--version` cung cấp phép quan sát helper version mà không khởi tạo GUI/thiết bị; nó không chứng minh giao diện đã render.
- PE FileVersion có thể mang dạng `X.Y.Z.0`; cần phân biệt resource này với chuỗi UI ba thành phần. Đối chiếu ProductVersion, metadata release, signed manifest và output actual binary của từng phiên bản.
- Installer hiện yêu cầu Windows build tối thiểu `10.0.22000` trong `deploy/install/TanTienQR.iss`; không suy diễn Windows x64 thành hỗ trợ Windows 10.

## Identity và ranh giới trust

Identity cho **cả hai bản dựng lại** có public DER SPKI fingerprint SHA-256:

`8c5b77905bb2f90a5f8c3a1a3509cd42976a2144874f3b83eaca7f4bb761511d`

Fingerprint tính trên DER sau khi decode base64 của `public-key.spki`, không phải hash file văn bản. Đối chiếu với identity đã bàn giao qua kênh tin cậy; hai sidecar bằng nhau chưa đủ chứng minh đã dùng đúng identity.

App và launcher đều phải được build bằng cùng public key của identity này. Launcher được phân phối trong bootstrap, không nằm trong package tự cập nhật; package không thể tự thay trust anchor của launcher cũ. Giữ cùng private key cho các bản cập nhật tiếp theo; không đọc hoặc đưa private key/mật khẩu vào log, Git, release assets hay báo cáo QA.

Old 1.0.1 dùng fingerprint `475f2c66a1ad201e0c3e5afeeefcc8873158191c3f1f8963492e637492471122`; old 1.0.0 dùng `6d44c7a4e9be69565d295381fca9bda5bb94b0da8be0a4256d04b82a5a22ae84`. Việc thay các trust này là có chủ đích. Máy đang dùng chúng cần bootstrap/setup mới qua kênh tin cậy; công bố public key mới không khiến máy cũ tự chấp nhận manifest ký bằng key mới. Không hứa OTA xuyên key hoặc tắt kiểm chữ ký để vượt ranh giới này.

Manifest RSA-SHA256/PKCS#1 bảo vệ metadata/hash của **package update**. Bootstrap thêm launcher ngoài danh sách file của signed package và được đối chiếu SHA-256 qua release metadata/bộ artifact đã duyệt; setup có checksum riêng. Không diễn đạt như manifest ký trọn bootstrap hoặc setup. Chữ ký updater không phải Authenticode và không tự tạo nhà phát hành Windows đã xác minh.

## Rebootstrap máy lịch sử

Ưu tiên cài vào thư mục sạch rồi chuyển riêng cấu hình, license và dữ liệu cần giữ sau khi sao lưu. Không chép `.tantien-updates` từ installation cũ vào bootstrap mới.

Trước rebootstrap tại chỗ, phải xử lý transaction đang pending bằng quy trình phục hồi cũ. Launcher gọi rollback trước khi mở app; journal/backup lịch sử còn tồn tại có thể ghi binary cũ trở lại sau khi bộ mới vừa được cài đè. Pointer `current-version.txt=1.0.1` được giữ từ máy cũ cũng có thể chặn thử nâng 1.0.0 lên 1.0.1. Không xóa state một cách mù quáng hoặc thử trên dữ liệu sản xuất; dùng lab riêng để chứng minh kế hoạch migration cụ thể.

## Source freeze, build và tag archive

1. Đọc diff của từng phòng, chạy focused regressions dưới quyền build slot do CEO cấp, ghi commit và exit code vào office. Không coi đọc source là test hoặc một dòng log thành công là exit code cuối.
2. Hoàn tất tài liệu trong repo trước commit/freeze. Kết quả thực thi sau freeze nằm ngoài repo để giữ working tree, HEAD và tags ổn định.
3. Lưu cả old tag object lẫn peeled commit trước thay refs. Old local v1.0.0: object `369d8975d47cb50d38911784d5d480a12dcde048` → commit `bbb4f75cf9f8a77120fb8a5508916879da1243ea`. Old v1.0.1: object `6f69915f802f5bf39971db5d2680e996395a46ee` → commit `afafa4c0e2eb5070f0ea098f188289161feddbe3`.
4. CEO quản lý archive không khớp trigger `v*`, đọc lại refs archival và thực hiện replacement với exact lease theo tag-object SHA. Re-read khi lease không khớp; không force vô điều kiện. Kiểm local/origin requested tags trỏ đúng freeze commit.
5. Chọn một đường publish. Workflow `.github/workflows/release.yml` nhận `v*`, có build Linux và identity CI riêng; cần ngăn CI chạy cạnh tranh trong critical section, kiểm các run đang hoạt động và phục hồi đúng workflow state sau thao tác.
6. Dùng `deploy/update/release-tool.ps1 -Action Build -RuntimeIdentifiers win-x64 -IncludeInstaller`, explicit encrypted identity đã chỉ định, notes và output root mới; build lần lượt 1.0.0 rồi 1.0.1. Route này đọc encrypted key bằng `Read-ToolkitSigningKey`; không dùng route legacy `deploy/install/build-windows.ps1` vốn đọc `ImportFromPem` và có thể tạo default key khác khi file mặc định thiếu.
7. Đối chiếu `release.json` của mỗi bản: version/tag/commit/RID, thời gian build, bootstrap SHA-256; đối chiếu public fingerprint, manifest signature, package size/hash và installer checksum. Không sửa metadata của local build để biến thành release build.

## Xác minh actual artifact

| Phép kiểm | Bằng chứng cần giữ ngoài repo |
|---|---|
| Version regressions | Focused VersionTests cho cả build property 1.0.0 và 1.0.1, source commit, command/exit/log; xác minh test đang đọc app assembly thật |
| Native version | Chạy `TanTienQR.exe --version` từ đúng bootstrap/package cuối của mỗi bản, lưu stdout/exit/hash binary; kiểm PE resources của app, launcher và helper |
| Signed package | ReadManifest/StageAsync trên các signed package cuối; đúng identity đã tin, version/RID/file allowlist/hash/size; kiểm cả bootstrap entries và launcher/helper; không private material, license, DB, cấu hình riêng hay tệp thừa |
| Cross-version transaction | Lab sạch từ bootstrap dựng lại 1.0.0; dùng public key 1.0.0 xác minh Stage/Apply signed 1.0.1; chạy actual binary thấy 1.0.1; rollback và chạy lại thấy 1.0.0; Apply/Commit và chạy lại thấy 1.0.1 |
| Transaction integrity | Sau rollback/commit kiểm toàn bộ runtime file theo manifest/hash baseline, pointer version, journal state; hash launcher 1.0.0 được giữ nguyên. Tệp sentinel cấu hình/license/database phải nguyên byte |
| Negative controls | Wrong key, sửa manifest/package, wrong RID và downgrade/equal version bị từ chối; giữ đầy đủ exception/exit và chứng minh không sửa installed files |
| Launcher/UI/health | Nếu tuyên bố đã thử launcher trial/GUI thì phải mở actual launcher/app trong lab với cấu hình/license hợp lệ và quan sát ready/commit/rollback, Main/About/Dev/updater. Không suy từ diagnostic `--version` hoặc API transaction trực tiếp |
| Setup/rebootstrap | Đối chiếu checksum/ProductVersion; smoke cài mới trên Windows hỗ trợ; kiểm shortcut chạy launcher. Nếu tuyên bố migration tại chỗ, thử riêng pending state lịch sử theo kế hoạch phục hồi |

`Test-ReleaseArtifacts` trong `deploy/update/UpdateRelease.psm1` kiểm manifest signature và package zip size/hash. Nó không chứng minh từng entry theo runtime policy, binary version, bootstrap contents, UI hoặc launcher trial. Các regression dùng fake binary vẫn hữu ích nhưng không thay phép kiểm actual binary.

Verifier do CEO quản lý ngoài repo có thể chứng minh **native version diagnostic và transaction API trên file thật**. Sidecar key equality không chứng minh embedded app/launcher key; `--version` thoát trước khởi tạo launcher/GUI/license/database. Sentinel text chỉ chứng minh các file sentinel đó không bị thay, không chứng minh database SQLite thật mở được hay license hợp lệ. Báo cáo đúng phạm vi đã chạy và nêu các phần chưa quan sát.

## Publish tuần tự và xác minh tải về

Sau khi verifier actual artifact được chấp nhận, CEO xử lý từng phiên bản tuần tự: Upload 1.0.0 → kiểm asset/pilot theo phạm vi được duyệt → Promote stable 1.0.0 → Upload 1.0.1 → kiểm asset/pilot → Promote stable 1.0.1. Không upload cả hai pilot trước rồi mới promote 1.0.0 vì policy chỉ promote pilot mới nhất. Giữ cùng bộ byte đã duyệt, không build/ký lại giữa upload và promote. Chọn Latest 1.0.1 và đọc lại release/channel API.

Với **mọi asset**, tải byte thật từ GitHub về lab và so SHA-256 với bộ local đã duyệt cùng `digest` API: manifest, package, bootstrap, release.json, public-key, setup và checksum. Ghi asset ID, URL, size, ba digest và thời điểm vào office. Đọc digest API mà chưa tải byte không phải kiểm chứng download. Xác minh lại signature/package/bootstrap/setup của bản tải về; đọc lại target tag commit, draft/prerelease state và latest.

Release notes cuối cần phân biệt hai bản dựng lại với bộ lịch sử, công bố fingerprint và hướng dẫn rebootstrap, nêu Windows-only, đường bootstrap/setup và phạm vi kiểm thử thực tế. Không tuyên bố hardware/production, GUI health hoặc OTA old-key đã được thử nếu chỉ chạy verifier transaction/native diagnostic. Bằng chứng cuối và release assets là nguồn kết quả phát hành; tài liệu này giữ nguyên quy trình.