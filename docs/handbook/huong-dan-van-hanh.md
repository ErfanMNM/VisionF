title: VisionF - Sổ tay cài đặt và vận hành
subtitle: Hướng dẫn cho người vận hành, quản trị viên và kỹ thuật hỗ trợ
revision: 1.0
---

# 1. Mục đích, phạm vi và giới hạn

Sổ tay này hướng dẫn cài đặt, chuẩn bị dữ liệu, vận hành camera/PLC, thêm mã thủ công, theo dõi Checkee, in, tra cứu, sao lưu, phục hồi, cập nhật và nghiệm thu TanTienQR (VisionF). Nội dung được đối chiếu với source và tài liệu kỹ thuật của repository tại thời điểm phát hành.

Ứng dụng hỗ trợ nhận mã từ camera, handheld/PDA và thao tác desktop; đối chiếu CodeContent với PO đang chạy; gửi kết quả PLC; lưu lịch sử cục bộ; gửi bản ghi Pass đủ điều kiện sang Checkee; và đưa mã vào hàng đợi máy in khi cấu hình/license tương ứng sẵn sàng.

> **Giới hạn quan trọng:** các ảnh giao diện là ảnh headless do harness kiểm thử tạo với dữ liệu tổng hợp. Số đếm lớn, mã PO, mã quét, URL loopback, GTIN và trạng thái gửi trong ảnh chỉ là fixture. Chúng không phải dữ liệu chuyền, thiết lập thiết bị hoặc kết quả nghiệm thu phần cứng. Sơ đồ luồng được vẽ theo source, không thay cho sơ đồ điện, ladder PLC hay quy trình an toàn của nhà máy.

Không dùng giá trị trong ảnh hoặc ví dụ làm cấu hình thật. Lấy endpoint và địa chỉ thiết bị từ người phụ trách được phê duyệt. Không chép credential, license, mã PO hoặc dữ liệu sản xuất vào tài liệu, log hay kênh hỗ trợ công khai.

# 2. Tổng quan dự án và kiến trúc

![Sơ đồ luồng xử lý VisionF](images/luong-xu-ly-visionf.png)

Ứng dụng desktop TanTienQR dùng Avalonia và các thư viện nghiệp vụ trong solution VisionF. Các khối chính gồm: xác thực và vai trò; quản lý PO/CodeContent; camera và intake; client PLC; persistence scan; Checkee; in; logging SQLite; cập nhật có chữ ký; cùng các công cụ cài đặt, phát hành và kiểm thử.

![Sơ đồ kiến trúc và vùng lưu trữ](images/kien-truc-data.png)

*Hình 0. Sơ đồ kiến trúc logic được vẽ từ cấu trúc source, không phải sơ đồ triển khai mạng của khách hàng.*

Camera, handheld và nguồn thủ công được tiếp nhận qua các cổng riêng. Đường camera dành trước một reservation trong vùng persistence hữu hạn rồi mới đưa frame vào hàng đợi xử lý đơn luồng. Mã được kiểm tra NoRead/cấu trúc và đối chiếu với dictionary của PO đang chạy. CodeContent hợp lệ được tiêu thụ nguyên tử trong RAM trước khi gọi PLC Pass. Manual/PDA dùng cùng contract PO và persistence, nhưng không phát lệnh PLC.

Ứng dụng công bố trạng thái nghiệp vụ của mã và kết quả PLC thành hai trường riêng. Do đó Pass cục bộ có thể đi cùng Plc Failed hoặc không xác nhận. Lỗi ACK không hoàn tác trạng thái consume trong RAM và không tự gửi lại Pass. Khi gặp trường hợp này phải giữ sản phẩm, dừng theo SOP, đối chiếu PLC và sản phẩm vật lý rồi mới quyết định bước tiếp.

Worker lưu nền gom sự kiện theo batch hoặc khoảng mục tiêu 100 ms. Một SQLite transaction ghi scan history và outbox; worker cập nhật idempotent đúng file PO theo OrderNo + CreatedUtc; sau đó bản ghi mới đủ điều kiện Checkee. Hai file SQLite là các commit riêng, không có một transaction xuyên file.

RAM acceptance và PLC xảy ra trước commit bền vững đầu tiên. Mất điện hoặc tiến trình dừng trong khoảng này có thể làm mất phần đuôi chưa commit. Sau khi outbox đã commit, startup phát lại ý định còn dang dở trước khi nạp PO và cho camera/Ready hoạt động. Nếu DB lỗi hoặc hàng đợi gần đầy, intake tạm dừng; batch lỗi được giữ lại và thử đồng bộ. 100 ms là mục tiêu gom lô, không phải giới hạn trên khi DB chậm/khóa.

## 2.1 Thành phần và dữ liệu

| Thành phần | Trách nhiệm | Dữ liệu/vết vận hành |
|---|---|---|
| TanTienQR | UI, login, PO, camera, intake và điều phối worker | Cấu hình máy, trạng thái phiên và nhật ký thao tác |
| ClassLibraryMT.Auth | User, session và permission | users.db |
| ClassLibraryMT.Po | PO, CodeContent và trạng thái mã | File SQLite riêng cho mỗi PO và PO history |
| ClassLibraryMT.Scans | Scan history, outbox, gửi Checkee | scans.db |
| ClassLibraryMT.Plc | Thiết lập tham số/recipe PLC và giao thức | plc.db, nếu module được dùng |
| ClassLibraryMT.Print | Hàng đợi và đối soát trạng thái in | Bảng PrintCodeStates trong từng DB PO |
| ClassLibraryMT.Logging | Log kỹ thuật và UserActions | app.db |
| ClassLibraryMT.Updates | Kiểm tra manifest, staging, thay binary và rollback | Journal/backup updater trong vùng cài |
| tools/ và deploy/ | Harness, launcher, cài đặt và release tooling | Không phải dữ liệu sản xuất; không phát hành output/cache cùng handbook |

Vị trí DB phụ thuộc BasePath/cấu hình cục bộ. Tệp cấu hình, license và database không mang từ máy này sang máy khác trong bộ cài.

# 3. Tài khoản, đăng nhập và phân quyền

## 3.1 Đăng nhập

1. Mở ứng dụng bằng shortcut đã cài. Shortcut gọi launcher để điều phối cập nhật và rollback binary.
2. Đăng nhập bằng thông tin khởi tạo được đơn vị triển khai cấp. Không dùng mật khẩu mẫu và không dùng chung tài khoản giữa người vận hành.
3. Nếu ứng dụng yêu cầu đổi mật khẩu lần đầu, đặt mật khẩu mới theo chính sách của nhà máy trước khi vào màn hình chính. Mật khẩu do quản trị viên đặt lại cũng phải đổi ở lần đăng nhập kế tiếp.
4. Nếu nhập sai liên tục và tài khoản tạm khóa, dừng thử lại. Chờ hết thời gian khóa hoặc nhờ quản trị viên kiểm tra account; không xóa users.db.
5. Khi đổi ca, bấm Đăng xuất. Đóng ứng dụng kết thúc phiên hiện tại.

Mật khẩu được lưu dạng hash có salt, không lưu plaintext. Đăng nhập/đăng xuất và thao tác được hỗ trợ có thể xuất hiện trong UserActions. users.db là dữ liệu nhạy cảm, cần giới hạn ACL cho tài khoản vận hành máy và quản trị.

## 3.2 Vai trò giao diện

| Vai trò | Có thể xem | Có thể thay đổi |
|---|---|---|
| Nhân viên (Worker) | Thông tin và Sản xuất | Không sửa cấu hình, license, lịch sử hoặc tài khoản |
| Vận hành (Operator) | Thông tin và Sản xuất | Cấu hình và license theo quyền ứng dụng; xuất dữ liệu |
| Quản trị (Administrator) | Khu vực vận hành và lịch sử | Quản lý người dùng, cấu hình, license và xuất dữ liệu |
| Lập trình viên (Developer) | Khu vực vận hành và lịch sử | Quyền kỹ thuật/quản trị theo ma trận cố định trong source |

Tab/nút ngoài quyền thường bị ẩn chứ không phải bị vô hiệu hóa. Nếu không thấy chức năng, xác minh tài khoản, vai trò và entitlement trước khi kết luận UI hỏng. Role không tự cấu hình tùy ý; quản lý account chỉ dành cho Quản trị/Lập trình viên.

# 4. Cài đặt Windows, license và cấu hình ban đầu

## 4.1 Cài ứng dụng

1. Nhận bộ cài Windows x64 từ nguồn phát hành đã được đơn vị triển khai duyệt cùng file checksum.
2. Đối chiếu SHA-256 của bộ cài theo quy trình IT. Dừng cài nếu phiên bản hoặc checksum không khớp.
3. Thoát phiên VisionF cũ. Máy đích là Windows 11 x64, build 22000 trở lên. Chạy setup bằng tài khoản Windows được phân công; cài đặt theo người dùng là cấu hình thông thường. Hướng dẫn này không cam kết hỗ trợ Windows 10.
4. Mở VisionF bằng shortcut. Bản Windows được đóng gói Native AOT/self-contained, không yêu cầu cài .NET Runtime riêng.
5. Đăng nhập, đổi mật khẩu khi được yêu cầu và nạp license hợp lệ cho mã máy qua quy trình cấp phép của đơn vị.
6. Chỉ sau đó quản trị viên mới nhập cấu hình đúng line cho camera, PLC, PO, handheld/PDA, Checkee và máy in.

Cài mới để tích hợp thiết bị/mạng ở trạng thái tắt an toàn. Cấu hình máy phát triển, API key, license hoặc DB không được xem là cấu hình cài mới. Dữ liệu portable nằm ngoài thư mục cài không tự di chuyển khi nâng cấp hoặc gỡ.

## 4.2 Khởi tạo license và thiết bị

1. Trong trang License, nhập license được cấp cho đúng Hardware ID theo hướng dẫn của quản trị. Không gửi file/license qua chat hoặc lưu trong source handbook.
2. Mở Thêm > Cấu hình bằng tài khoản được cấp EditConfig; chỉ bật thiết bị thực sự có trên line. Kiểm tra trạng thái kết nối từng module.
3. Xác nhận với chủ hệ thống endpoint camera/PLC/PO/Checkee/PDA/printer, cổng, timeout, retries, mode và quyền firewall.
4. So khớp mapping PLC với ladder đang chạy: result, Ready, các word đếm, reset, clear error và custom parameters/recipes. Giá trị/word hiển thị ở source chỉ là tham chiếu của dự án, không mặc định đúng cho mọi line.
5. Lưu và đọc xác nhận áp dụng hoặc banner restart-required. Camera/PLC có hộp thoại hot-apply riêng; không mặc định mọi module áp dụng live. Với module cần restart, lên lịch an toàn, drain rồi restart theo banner tại mục 17.1.
6. Kiểm thử trong lab/pilot hoặc với mẫu đã được chất lượng phê duyệt. Chỉ chuyển sang sản phẩm thật sau khi đại diện vận hành, PLC và chất lượng xác nhận.

Không mở PDA/listener trên mạng rộng hơn nhu cầu, không đặt credential vào query/file/log và không thay đổi mapping khi PLC đang điều khiển sản phẩm.

## 4.3 Bản đồ cấu hình cần xác nhận

| Khu vực | Nhóm trường | Xác nhận trước khi lưu |
|---|---|---|
| Camera | IP/host và Port TCP | Endpoint đầu đọc, kiểu frame, ký tự kết thúc và vị trí lắp |
| PLC | Enabled, địa chỉ/cổng, node, timeout/retry | Protocol, node ID, retry, Ready/result và ladder |
| Counter/PLC settings | Counter source, các địa chỉ riêng, kiểu dữ liệu | Word order, offset, Fail/Timeout, reset và clear word |
| PO | Nguồn tải, DB root, PO receive listener | Môi trường server, quyền mạng, schema và vùng lưu |
| Scanner | Mode, COM/TCP, baud hoặc endpoint | Thiết bị đúng máy, framing và giới hạn frame |
| ManualActivation/PDA | Bind prefix, capacity, history path | Mạng nội bộ, URL ACL, firewall và queue capacity |
| Checkee | Enabled, base URL, credential reference, serial type | Credential qua secret manager, metadata PO, batch và retry |
| Print/remote | Enabled, license entitlement, endpoint host | G10 firmware, TCP/RDP, buffer và quy tắc xác nhận in |
| Auth/Logging/Scans | DB path, retention, history, queue | BasePath, ACL, backup scope và thời gian giữ dữ liệu |

1. Đọc cấu hình đang dùng trên đúng máy và ghi lại giá trị trước khi chỉnh.
2. Chỉ sửa các trường đã được người sở hữu hệ thống xác nhận; không paste nguyên file config sample.
3. Nếu thay đổi ảnh hưởng camera/PLC/network, đưa intake vào trạng thái bảo trì và chờ drain.
4. Lưu cấu hình, chờ hot-apply/reconnect; restart chỉ theo hướng dẫn của người quản trị khi app báo cần.
5. Kiểm tra status và action log. Nếu có lỗi, khôi phục cấu hình trước đó theo quy trình đã phê duyệt.

# 5. PO và CodeContent

## 5.1 Đường nhận PO

Có hai đường độc lập. MES có thể đẩy file vào listener của ứng dụng; hoặc ứng dụng có thể tải danh sách/mã từ server PO đã cấu hình. Listener nhận file không đồng nghĩa với server tải PO. Hỏi quản trị viên hệ thống MES đường nào đang được triển khai; không tự nhập endpoint.

Khi PO đang chạy hoặc chưa kết thúc, nhận/tải PO khác bị chặn để tránh thay tập mã đang hoạt động. PO hoàn tất, hủy hoặc đóng không được mở lại bằng upload. Trước khi nhận, xác nhận PO đích và trạng thái PO local.

## 5.2 File và metadata

| Định dạng | Schema được nhận | Lưu ý |
|---|---|---|
| CSV UTF-8 | Một cột; header chính xác CodeContent | Không thêm cột metadata; mỗi cell là một mã |
| JSON UTF-8 | Mảng object; mỗi object có một thuộc tính chuỗi CodeContent | Không dùng array chuỗi, number/null hoặc envelope PO có codes |
| XLSX | Sheet đầu; ô A1 là CodeContent; mã ở cột A dạng text | Tránh formula, cột thừa và mất số 0 đầu do chuyển thành số |

Metadata gửi riêng gồm mã PO/lot, planned quantity và đúng một GTIN có checksum hợp lệ; batch/product/customer có thể là tùy chọn theo contract tích hợp. orderQty phải bằng số record của file trước mọi bước lọc. Vì vậy accepted có thể thấp hơn planned; không tự sửa planned để khớp số được nhận.

CodeContent là định danh đầy đủ, so sánh ordinal, phân biệt hoa thường và khoảng trắng. Không trim, đổi case, giải mã URL, cắt host, chỉ giữ serial hoặc thay bằng GTIN/serial. Hai URL có cùng serial nhưng khác chuỗi là hai mã khác nhau. Duplicate được xét trong chính PO; cùng code ở PO khác độc lập.

Parser nhận một số grammar dự án với AI (01)/(21): Digital Link, dạng ngoặc và element string. Đây là kiểm tra cấu trúc hẹp của source, không phải bộ validator toàn bộ biến thể GS1. Bước nhận PO kiểm tra GTIN/checksum và so metadata; raw CodeContent được giữ nguyên.

## 5.3 Thao tác nhận và kiểm tra kết quả

1. Với PO để bắt đầu chạy, mở tab Thông tin, tìm card THÔNG TIN SẢN XUẤT và xác nhận không có PO chạy/dở dang.
2. Dùng nút Tải PO trong card để cập nhật danh sách khi server tải đã được cấu hình, hoặc xác nhận MES đã gửi đúng file vào listener đã được phê duyệt.
3. Đọc lại mã PO, GTIN, planned, accepted và danh sách invalidStructure/gtinMismatch/duplicate nếu có.
4. Nếu accepted thấp hơn planned, chưa bắt đầu. So sánh từng nhóm bị loại với file nguồn và xác nhận với MES/quản trị.
5. Nếu schema/metadata sai hoặc tất cả mã không hợp lệ, sửa nguồn rồi gửi lại theo status trả về. Không sửa SQLite trực tiếp.
6. Mở chi tiết PO local, đối chiếu metadata và số mã thực với lệnh đã duyệt. Chỉ bắt đầu PO được phân công.

| Response | Ý nghĩa | Bước tiếp |
|---|---|---|
| Accepted bằng planned | Mã mới được lưu theo số lượng được yêu cầu | Kiểm tra metadata/tập mã rồi mới chạy |
| Accepted thấp hơn planned | Mã sai/trùng bị lọc nhưng planned không giảm | Dừng chuẩn bị và xác nhận với MES |
| Accepted 0, mã hợp lệ đều trùng | Không có mã mới để thêm | Xác minh PO đích và planned đã lưu |
| File/schema/metadata bị từ chối | Bộ dữ liệu không thể dùng | Sửa file/metadata, đọc response rồi nhập lại |
| PO đang chạy/chưa kết thúc | Không cho thay tập mã | Hoàn tất/hủy theo quy trình trước khi chuyển PO |

## 5.4 Danh sách PO đã tải và truy xuất

Để xem danh sách, trạng thái và lịch sử các PO local, mở Thêm > Truy xuất SX. Trang này tách biệt với card điều khiển bắt đầu chuyền. Nút Tải PO từ server trong trang truy xuất yêu cầu nguồn server đã cấu hình; đọc banner kết quả/timestamp và lọc PO trước khi dùng thông tin.

1. Mở menu Thêm rồi chọn Truy xuất SX.
2. Đọc status kết nối/tải và bộ lọc; tìm mã PO cần xem nếu danh sách dài.
3. Chọn Tải PO từ server chỉ khi nguồn được người quản trị phê duyệt. Đợi thao tác kết thúc và đọc kết quả tải.
4. Mở chi tiết PO để xem metadata, số planned/actual, status và các mã đã lưu theo quyền UI.
5. Quay lại tab Thông tin > THÔNG TIN SẢN XUẤT để chọn PO cho sản xuất; trang truy xuất không khởi động dây chuyền.

# 6. Màn hình sản xuất và xử lý mã

## 6.1 Trước khi bấm Bắt đầu

- Đúng user, role và license.
- Đúng PO, sản phẩm, GTIN, planned và danh sách mã đã kiểm tra.
- Camera/PLC kết nối; Ready và status ứng dụng khớp quy trình máy.
- Không có persistence fault, intake pressure, trạng thái cần đối soát hoặc updater đang chạy.
- Mapping PLC đã được so với ladder đúng line; không dựa vào địa chỉ từ ảnh.
- Sản phẩm mẫu và tiêu chí Pass/Fail đã được chất lượng phê duyệt.

## 6.2 Bắt đầu và quan sát

1. Mở tab Thông tin. Trong card THÔNG TIN SẢN XUẤT, chọn PO trong danh sách.
2. Đọc lại status, mã PO và số lượng local. Nếu chưa có dữ liệu, chưa chạy; dùng Tải PO trong card hoặc nhận file qua đường đã cấu hình.
3. Bấm Bắt đầu một lần. Nút khả dụng khi các điều kiện PO cho phép. Chờ thông báo thao tác đổi và xác nhận Ready/PLC theo quy ước nhà máy.
4. Card này có nút Huỷ PO; chỉ dùng khi được quy trình ca/giám sát cho phép. PO đủ 100% có thể tự hoàn tất.
5. Tab Sản xuất trên thanh chính mở ProductionView nhúng. Nó không phải nơi chọn PO hoặc bấm Bắt đầu/Huỷ.
6. Đưa sản phẩm qua camera đúng hướng/tốc độ đã nghiệm thu. Theo dõi outcome, event gần nhất và tiến độ PO trên dashboard.
7. Nếu có NoRead, Duplicate, InvalidForOrder, PlcError, Halted, mất kết nối hoặc intake dừng, xử lý theo mục 14; không che cảnh báo bằng refresh/restart.

![Dashboard VisionF từ harness fixture](images/dashboard-fixture.png)

*Hình 1. Ảnh tab Thông tin từ harness headless. Bộ đếm sát giới hạn kiểu số và CodeContent là fixture; nhãn/address trên UI không xác nhận mapping của bất kỳ máy thật nào.*

## 6.3 Outcome và PLC result là hai thông tin

| Outcome | Ý nghĩa | Hành động |
|---|---|---|
| Pass | Mã hợp lệ với PO được tiêu thụ trong RAM; PLC Pass được thử; PLC result lưu riêng | Xác nhận nhãn và phản hồi PLC theo tiêu chí chuyền |
| Duplicate | Mã đã dùng/kích hoạt trong PO hiện tại | Tra cứu full CodeContent; giữ sản phẩm và tìm nguyên nhân lặp |
| InvalidForOrder | Cấu trúc hợp lệ nhưng không có nguyên chuỗi trong PO active | Xác minh PO/file/case/URL, không sửa DB |
| InvalidStructure | Payload không khớp grammar AI 01/21 của parser | Kiểm tra frame, separator, URL escape, ký tự thừa và tem |
| NoRead | Camera/reader gửi NoRead hoặc FAIL | Kiểm tra tem, ánh sáng, tiêu cự và đầu đọc theo SOP |
| PlcError trước đối chiếu PO | PLC đã mất kết nối ở guard đầu; PLC result là Skipped và code chưa được tiêu thụ vào PO | Khôi phục PLC, xác nhận vị trí/sản phẩm và lịch sử; chỉ quét lại khi SOP cho phép |
| Pass + PlcResult Failed | Mã PO hợp lệ đã được tiêu thụ trong RAM trước khi PLC trả false/null | Giữ sản phẩm, đối soát PLC/vật lý/PO; không quét lại mã |
| Halted / Overload | PO/worker/persistence/queue không sẵn sàng nhận thêm | Giữ chuyền theo SOP, ghi thời gian và gọi quản trị/kỹ thuật |

Trong source hiện tại, cần phân biệt hai tình huống. Nếu PLC đã disconnected trước guard xử lý mã, CameraSignalWorker ghi PlcError/Skipped và không gọi ProcessCodeAsync; mã chưa bị tiêu thụ vào PO. Nếu code đã qua guard và hợp lệ với PO, ProcessCodeAsync tiêu thụ nguyên tử trong RAM trước lời gọi PLC; false/null lúc này giữ outcome Pass cùng PlcResult Failed, không mở lại mã và không tự gửi lại Pass. Quét lại tình huống thứ hai có thể thành Duplicate.

### Khi outcome là Pass nhưng PlcResult lỗi hoặc chưa xác định

Các bước dưới đây chỉ áp dụng cho mã PO đã qua đối chiếu, được tiêu thụ trước lần gửi PLC và có outcome Pass cùng PlcResult Failed/không xác định. Không áp dụng cho PlcError/Skipped ở guard trước đối chiếu PO; nhánh đó chưa tiêu thụ mã và có quy trình riêng ngay bên dưới.

1. Trong nhánh Pass đã consume này, không quét lại chính CodeContent đó.
2. Dừng/chuyển line sang trạng thái an toàn theo SOP phần cứng; không tự bấm Reset/Clear, đổi PO hoặc restart để xóa dấu vết.
3. Ghi lại thời gian, mã in trên sản phẩm, PO, outcome, PlcResult và message. Giữ sản phẩm để chất lượng đối chiếu.
4. Kỹ thuật kiểm tra history DB, truyền thông PLC/ladder, ACK và vị trí sản phẩm; phân loại lệnh đã tới nhưng ACK mất hay lệnh chưa được nhận.
5. Người có thẩm quyền quyết định disposition hoặc điều chỉnh theo quy trình chất lượng. Không thêm lại mã bằng thao tác thủ công để vượt Duplicate.

Nếu UI ghi PlcError/Skipped do PLC đã disconnected trước bước đối chiếu PO, tình huống này khác với Pass + PlcResult Failed. Xác nhận PLC đã ổn định, xác định sản phẩm vật lý còn đúng vị trí và tra lịch sử để bảo đảm chưa có event Pass. Chỉ tiếp tục quét theo SOP của line; ứng dụng không tự tạo Pass trong nhánh PLC-disconnected này.

### Khi persistence lỗi hoặc quá tải

Reservation có giới hạn; gần đầy thì intake tạm dừng. Khi SQLite lỗi, batch được giữ và worker thử đồng bộ lại. Chỉ tiếp tục khi status phục hồi và history/PO đã đồng bộ. Nếu mất điện/dừng tiến trình trước commit đầu tiên, sự kiện còn trong RAM có thể mất; đối soát camera, PLC và sản phẩm vật lý trước khi mở intake. Không suy luận rằng mọi mã đã nằm trong DB chỉ vì UI từng hiện Pass.

# 7. Cấu hình và mapping PLC

Nguồn đếm có thể là PLC hoặc App. PLC là snapshot đọc từ mapping hiện hành; App là các outcome kể từ lúc ứng dụng mở. Tổng PO/đã quét/tiến độ lại là trạng thái mã của PO. Ba nguồn không cộng gộp và reset PLC không xóa PO/App.

| Nhóm mapping | Quy tắc vận hành |
|---|---|
| Kết quả ghi | Pass/Fail word phải so với ladder đúng máy; source có giá trị tham chiếu, không phải mapping toàn cục |
| Ready | Xác nhận polarity và vòng đời Ready với chủ ladder; không suy từ màu UI |
| Counter | Kiểm tra kiểu 32-bit, word order, byte order, Fail includes timeout và chu kỳ polling |
| Reset counter | Word mặc định có thể trống; nút phải khóa nếu chưa được cấu hình |
| Clear error | Word riêng do ladder quy định; không dùng chung reset nếu chưa được xác nhận |
| Custom parameters/recipe | Kiểu mới Short/Int16, Int32, Bool; Float chỉ cho tham số legacy. Xác minh address/bit, quyền đọc/ghi và giá trị |

1. Mở cấu hình PLC bằng tài khoản có EditConfig.
2. Đối chiếu mọi address với bản vẽ/biên bản được phê duyệt của line.
3. Chọn PLC hoặc App để điều khiển nhãn đếm; nguồn thay đổi không đổi luồng camera/PLC.
4. Đọc snapshot; nếu bất kỳ lần đọc nào lỗi, giao diện có thể hiển thị dấu gạch thay vì trộn số cũ/mới.
5. Chỉ dùng reset/clear sau khi được người phụ trách PLC duyệt. Ứng dụng gửi giá trị lệnh khi bấm; ACK không tự xóa lỗi local, PO Halted hay App counters.

Các địa chỉ D/DM và giá trị trong tài liệu kỹ thuật là ví dụ/hợp đồng tham chiếu. Xác nhận word, bit, range, retry, timeout và lệnh điều khiển của từng máy trước khi kết nối.

# 8. Thêm mã: desktop, handheld và PDA

![Tab Thêm mã từ harness fixture](images/them-ma-fixture.png)

*Hình 2. Tab Thêm mã headless với scanner giả và DB tạm. Mã, PO, status và URL là fixture; URL thật do quản trị viên cấp.*

## 8.1 Desktop

1. Mở tab Thêm mã và nhập toàn bộ CodeContent.
2. Bấm Thêm mã để gửi. Enter một mình không submit.
3. Đọc outcome/message, dòng mới nhất và tối đa 10 lần trước.
4. Thao tác tuân cùng PO validation/reservation nhưng không phát PLC. UI success không có nghĩa PLC Pass hay Checkee Sent.

## 8.2 Handheld qua COM

Scanner mở khi tab Thêm mã hoặc Tra cứu mã hoạt động. Frame kết thúc bằng CR/LF; CRLF chỉ tạo một frame. Separator GS1 được giữ nguyên. Frame chưa kết thúc/quá dài bị loại. Nếu thiết bị vắng, UI báo Không có tay quét và thử kết nối một lần trong lần vào tab đó; rời tab rồi quay lại mới tạo lần thử tiếp.

Khi rời hai tab scanner hoặc đăng xuất, cổng đóng. Xác minh đúng COM/baud từ cấu hình máy; không áp cấu hình máy khác. Nếu input không xuất hiện, kiểm tra kết nối/khung kết thúc/log trước khi gửi lại.

## 8.3 PDA

1. Xin URL Thêm mã/Tra cứu mã và quyền truy cập từ quản trị viên; không dùng URL loopback trên ảnh.
2. Dùng thiết bị cùng mạng vận hành tin cậy, mở đúng trang và gửi toàn bộ CodeContent một lần.
3. Ghi lại ID yêu cầu và response status.
4. Nếu timeout sau khi bấm, tra ID/history local trước khi gửi lại. success=true có thể chỉ xác nhận accepted trong RAM và enqueue; chưa chắc hai SQLite file đã commit.
5. Nếu listener không chạy/bị từ chối, nhờ quản trị viên xác nhận bind, URL ACL, firewall và log. Không mở listener ra Internet.

Mọi nguồn thủ công cùng dùng hàng đợi hữu hạn. Có thể chạy khi camera/PLC mất kết nối nhưng không phát PLC. Mã vẫn phải hợp cấu trúc/GTIN, thuộc PO đang chạy và chưa sử dụng. Scan thành công của ứng dụng không tự xác nhận máy/Checkee.

# 9. Checkee

Checkee là trạng thái gửi ra hệ thống bên ngoài, khác với Pass cục bộ và khác trạng thái mã trong PO. ACK Checkee nằm trong SendStatus/lịch sử gửi; nó không ghi ActivatedUtc vào PO và không làm đổi outcome camera.

Worker chỉ nhận vào phiên gửi một PO đã quan sát đang Running. Nó chỉ chọn scan Pass, PoAccepted, đã đồng bộ, khớp CodeContent/GTIN và OrderNo + CreatedUtc của đúng phiên. Sau auto-complete, worker chỉ drain đúng phiên đã nhận. Khi app khởi động lại, worker không tự chọn toàn bộ lịch sử PO cũ.

![Tra cứu và trạng thái gửi Checkee từ harness fixture](images/tra-cuu-checkee-fixture.png)

*Hình 3. Màn tra cứu fixture có một attempt Failed tổng hợp. Mã, PO, GTIN, URL và message không phải dữ liệu thật.*

## 9.1 Gửi và kiểm tra

1. Xác minh Checkee được bật và metadata của PO đủ: GTIN nguồn, batch/lot và serial type theo tích hợp.
2. Trong lúc PO chạy, theo dõi status worker và tab Tra cứu mã. Thiếu metadata, chưa đồng bộ hoặc sai PO identity sẽ giữ Pending.
3. Chỉ bản ghi Pass/PoAccepted của phiên PO hiện hành được xem xét. Lịch sử cũ không tự tham gia phiên mới.
4. Mở chi tiết attempt để đọc time, HTTP/message và item outcome. HTTP 200 đơn lẻ không đủ; envelope nghiệp vụ status=true mới là xác nhận OK.
5. Với Failed đã xác định, đọc message, xử lý nguyên nhân rồi dùng Gửi lại trong phiên hợp lệ. Retry tạo attempt mới và giữ lịch sử cũ.
6. Với Unknown sau khi request có thể đã tới server, đối chiếu Checkee/audit trước khi chủ động gửi lại.

| Trạng thái | Nghĩa | Hành động |
|---|---|---|
| Pending | Chưa gửi, thiếu metadata/nội dung hoặc lỗi truyền có thể retry theo chính sách | Xác nhận PO session, metadata và worker |
| Sent / OK | Server trả xác nhận nghiệp vụ | Đối chiếu batch/count với hồ sơ gửi |
| Failed | Server từ chối hoặc lỗi nghiệp vụ đã xác định | Xử lý reason trước khi retry |
| Unknown | Không xác định server đã xử lý hay chưa | Đối soát hệ thống ngoài trước retry |

Tab giữ tối đa 60 batch attempt gần nhất và chi tiết từng mã. Không dùng activeSerials làm số đã được chấp nhận riêng nếu contract server không định nghĩa như vậy.

# 10. Tra cứu và lịch sử

1. Mở Thêm > Tra cứu mã, nhập/dán toàn bộ CodeContent; không chỉ nhập serial khi cần định danh một frame.
2. Bấm Tra cứu. Đọc thời gian, PO, outcome, PlcResult, processing time và Checkee status.
3. Nếu không thấy, xác nhận đúng full string/PO/time, persistence status và log. Không tự ghép code từ trí nhớ.
4. Trong lịch sử gửi Checkee, mở attempt để xem item status/message. Trong tab Lịch sử, lọc thời gian/hành động/kết quả rồi export JSON/CSV nếu role cho phép.
5. Chỉ chia sẻ phần log cần thiết qua kênh hỗ trợ đã duyệt. CodeContent và metadata PO có thể là dữ liệu sản xuất.

Log kỹ thuật ghi lỗi/service; UserActions ghi hành động người dùng. Các dữ liệu thường cần nhận diện gồm users.db, app.db, scans.db, plc.db nếu có tham số/recipe, file PO riêng, PO history, manual history, Checkee send audit JSONL theo AuditLogPath và PrintCodeStates nằm trong từng PO DB. Đường dẫn tương đối phụ thuộc BasePath/cấu hình hiện hành. Không sửa SQL trực tiếp trong DB đang hoạt động.

# 11. In mã

In chỉ dùng khi cấu hình/module và entitlement/license máy in hợp lệ. G10/RDP thật chưa được kiểm chứng bởi bộ test tài liệu này; vận hành theo SOP và kết quả UAT riêng của nhà máy.

1. Xác minh PO, máy in, license, hàng đợi và thông tin cần in.
2. Bấm Gửi mã vào máy in một lần. App claim số lượng và ghi Sent trước khi truyền lệnh TCP.
3. Khi nhận MFD OK, theo dõi BACK để chuyển Printed. Nếu mất kết nối, kiểm tra máy và sản phẩm vật lý.
4. Tạm dừng in để pause luồng; Xóa buffer chỉ khi chắc chắn cho phép bỏ dữ liệu đang chờ trong buffer máy.
5. Không tự gửi lại mã Sent mà chưa biết đã in chưa; ứng dụng không tự resend trạng thái delivery mơ hồ để tránh bản in trùng.

CodeContent trong print queue giữ nguyên toàn chuỗi. State in tách biệt scan/PO/Checkee. Tự mở/ngắt phiên RDP hoặc chuyển tab không tự phát START/STOP/CLR/RESET; thao tác chuột/bàn phím bên trong HMI có thể điều khiển máy in thật và chỉ được thực hiện khi line an toàn, đã được cấp quyền.

# 12. Sao lưu, phục hồi và cập nhật

## 12.1 Sao lưu

1. Xác định BasePath và từng DB path thật; không suy từ cấu hình mẫu.
2. Thực hiện trong cửa sổ bảo trì: đóng intake, chờ drain/barrier hoàn tất và thoát app sạch.
3. Sao chép đồng bộ nhóm cần giữ theo BasePath thực tế: cấu hình, license theo quyền quản lý, users.db, app.db, scans.db, plc.db, manual history, Checkee send audit JSONL theo AuditLogPath đang cấu hình, và mọi file PO/PO history. Trạng thái in PrintCodeStates nằm trong từng PO DB; không tìm một printer-state DB riêng.
4. Nếu backup khi ứng dụng còn chạy, dùng SQLite backup/WAL-aware được IT duyệt. Không chỉ copy riêng file db khi WAL còn hoạt động.
5. Giữ ACL, checksum/listing theo chính sách backup và cất bản sao ngoài thư mục cài trong nơi được bảo vệ.
6. Thử restore định kỳ vào thư mục cô lập với tên DB riêng; kiểm tra UI, PO, history và quyền truy cập không ghi ngược production.

## 12.2 Phục hồi

1. Cô lập máy/dừng intake; lưu trạng thái hiện tại và giữ backup gốc bất biến.
2. Phục hồi trước vào thư mục/máy test, dùng phiên bản tương thích.
3. Kiểm tra log migration, account, license, PO list, scan history và liên kết các DB.
4. Chỉ sau khi người sở hữu dữ liệu phê duyệt mới lập kế hoạch chuyển restore vào máy đích trong thời gian bảo trì.
5. Không xóa users.db để seed lại account; không lấy DB của máy khác; không hạ binary trước khi biết schema có tương thích.

## 12.3 Update

1. Xác minh release source, phiên bản/RID, checksum và signature manifest/package theo quy trình IT.
2. Thử trên pilot/lab trước; update production khi line dừng và có backup mới.
3. Khởi chạy update qua app/launcher. Intake bị khóa và worker drain scan/Checkee trước khi thay binary.
4. Nếu barrier lỗi/timeout, dừng update và xử lý persistence; không force close hoặc thay file thủ công.
5. Sau update kiểm tra launcher/version, license/config, PO local, DB và từng kết nối trước khi chạy.
6. Rollback updater phục hồi binary nhưng không tự đảo database migration. Nếu schema không tương thích, dùng restore plan đã thử thay vì chỉ thay binary cũ.

Installer có thể giữ config/license/logs/database hiện có; dữ liệu portable ngoài thư mục cài không tự chuyển. OTA yêu cầu launcher, kênh release và trust key đã được duyệt. Test local không chứng minh Worker/GitHub/Checkee production hoặc thiết bị thật đã hoạt động.

# 13. Bàn giao ca và sự cố

Với bất kỳ Pass + PLC error/unknown, persistence fault, DB lock, lệnh in/send mơ hồ hoặc update dở dang: giữ sản phẩm liên quan, ghi time/PO/outcome/PLC result/ID log, thông báo giám sát và kỹ thuật, bàn giao ai đang xử lý và bước kế tiếp. Không xóa DB, đổi PO, Clear lỗi hoặc restart để bỏ trạng thái đối soát.

## 13.1 Đầu ca

- [ ] Đúng user, role, license và app/launcher version.
- [ ] Không có update đang dở hoặc trạng thái cần đối soát từ ca trước.
- [ ] PO, GTIN, planned, accepted và tập mã được xác minh.
- [ ] Camera/PLC/PDA/Checkee/printer chỉ bật theo cấu hình line được duyệt.
- [ ] PLC mapping, counter source, Ready và persistence status khớp SOP.
- [ ] Chạy sample/test đã được duyệt và kiểm tra camera, PLC, history, PO, Checkee riêng.
- [ ] Ghi người vận hành, thời gian và mã lệnh trong biểu mẫu nội bộ.

## 13.2 Trong ca

- [ ] Theo dõi camera, PLC, PO progress và persistence.
- [ ] Khi Pass + PLC error/unknown, giữ sản phẩm, dừng theo SOP và đối soát trước khi chạy tiếp.
- [ ] Với NoRead/invalid/duplicate, tìm nguyên nhân tại nguồn; không đổi thành Pass bằng thao tác thủ công.
- [ ] Với PDA/Checkee/printer timeout, tìm ID/history và kiểm tra vật lý trước retry.
- [ ] Không reset counter hoặc sửa config khi intake đang chạy nếu chưa được cấp phép.

## 13.3 Cuối ca

- [ ] Hoàn tất/hủy PO đúng quy trình và ghi rõ lý do; không để PO dang dở không bàn giao.
- [ ] Xác nhận history/PO/outbox drain; trạng thái Checkee và máy in rõ ràng.
- [ ] Đăng xuất; chuyển mã/sản phẩm Pending/Failed/Unknown kèm người nhận theo biểu mẫu bảo mật.
- [ ] Sao lưu khi lịch yêu cầu và app đã đóng sạch.
- [ ] Ghi sự cố, log ID, owner xử lý và bước tiếp theo.

# 14. Xử lý lỗi

| Triệu chứng | Kiểm tra | Hành động an toàn |
|---|---|---|
| Không đăng nhập | Password/user sai, khóa hoặc disabled | Dừng thử lặp; nhờ quản trị xác minh/cấp lại |
| Không thấy tab/nút | Role, permission hoặc license | Kiểm tra account/entitlement trước khi báo lỗi UI |
| Không nhận/tải PO | PO khác chưa kết thúc; listener/source, schema, metadata | Kiểm tra PO state, file, planned và GTIN |
| Accepted thấp hơn planned | Duplicate, invalidStructure, GTIN mismatch | So với file gốc; xác nhận MES trước khi bắt đầu |
| Nhiều Duplicate | Code đã dùng, file lặp hoặc PO chọn sai | Tra full CodeContent/PO; không xóa DB hoặc nạp lại |
| InvalidForOrder | Code không có trong PO active | So nguyên chuỗi, case, URL và PO identity |
| InvalidStructure/NoRead tăng | Frame cắt, separator, escape, tem/ánh sáng | Giữ payload; kiểm tra camera/nhãn/grammar được duyệt |
| Pass nhưng PLC Failed/unknown | Mapping, giao tiếp, ladder hoặc ACK | Giữ vật lý; đối soát; tuyệt đối không scan lại mã |
| Intake tạm dừng | Persistence fault, gần đầy, maintenance hoặc PO state | Chờ sync, đọc log và xác nhận history/PO trước mở lại |
| PLC counter là dấu gạch | Poll/address/mapping sai hoặc snapshot không đủ | Xác nhận với chủ ladder; không đoán địa chỉ |
| PDA không mở | Listener, URL, bind, ACL, firewall hoặc mạng | Nhờ quản trị kiểm tra; không mở listener ra Internet |
| PDA timeout sau gửi | Response mất nhưng có thể đã enqueue | Tìm request ID/history trước retry |
| Checkee Pending | Không có session PO, thiếu metadata, chưa sync/network | Xác nhận PO active session, metadata, worker |
| Checkee Failed | HTTP/nghiệp vụ từ chối | Đọc message, xử lý reason rồi retry nếu session hợp lệ |
| Checkee Unknown | Chưa rõ request đã tới server chưa | Đối soát ngoài trước retry |
| Print Sent chưa Printed | Chưa có BACK hoặc mất kết nối | Kiểm tra printer/sản phẩm; không auto-resend |
| Update không tiến | Signature/trust/package hoặc barrier | Dừng, giữ log/backup; không thay binary thủ công |

# 15. UAT tối thiểu

| Bài thử lab/pilot | Kết quả mong đợi |
|---|---|
| Nhập PO có valid, duplicate, sai cấu trúc và GTIN lệch | Planned/accepted và danh sách loại đúng; raw không normalize |
| Quét valid rồi lặp full CodeContent | Lần đầu Pass local, lần sau Duplicate; identity nguyên chuỗi |
| Cùng serial nhưng URL/case khác | Không gộp nếu full CodeContent khác |
| NoRead/InvalidStructure/InvalidForOrder | Outcome phân biệt; PLC Fail/Skipped theo guard |
| PLC ACK false/unknown sau Pass | Không resend; code đã consume; operator đối soát vật lý |
| Persistence fault/pressure trong fixture | Intake suspend, batch giữ và đồng bộ lại trước phục hồi |
| Manual/COM/PDA | Không phát PLC; explicit submit; ID/history hỗ trợ reconcile timeout |
| Checkee success/failed/unknown | Trạng thái server riêng; chỉ session PO đủ điều kiện |
| Đổi PLC/App counter và reset | Nguồn riêng; reset PLC không xóa App/PO progress |
| Print và remote | State fixture rõ; G10/RDP phải nghiệm thu phần cứng riêng |
| Backup/restore/update | Restore cô lập; update/rollback không làm mất config/license/DB |

Harness local không thay UAT chuyền. PLC/camera/G10 thật, Checkee production, OTA với license thật và Worker release production chưa được chứng minh bởi harness UI tài liệu này.

# 16. Phụ lục: format/API mẫu giả lập

Các giá trị dưới đây chỉ là fixture: PO-DEMO-001, GTIN toàn số 0 và serial DEMO-001 không đại diện sản phẩm. Không dùng endpoint/server thật trong mẫu.

CSV tối thiểu:

| CodeContent |
|---|
| (01)00000000000000(21)DEMO-001 |

JSON file body:

| Trường | Giá trị tổng hợp |
|---|---|
| CodeContent | (01)00000000000000(21)DEMO-001 |

Trong request nhận PO, metadata độc lập gồm orderNo=PO-DEMO-001, orderQty=1 và gtin=00000000000000. File chỉ có một cột/property CodeContent. Với hệ thống đã cấu hình API nhận PO, người tích hợp dùng POST /api/po tới listener được phê duyệt, gửi đúng một file và metadata theo query hoặc multipart. API key nếu được cấu hình phải đi qua header bảo mật; không ghi giá trị vào tài liệu, log, query hoặc body. Đọc HTTP status, success, accepted/planned và danh sách invalid/duplicate; timeout không đồng nghĩa server chưa lưu.

Request JSON mẫu dùng dữ liệu giả; địa chỉ host không được ghi trong tài liệu:

    POST /api/po?orderNo=PO-DEMO-001&orderQty=2&gtin=00000000000000
    Content-Type: application/json

    [
      {"CodeContent":"(01)00000000000000(21)DEMO-001"},
      {"CodeContent":"BAD-DEMO-CODE"}
    ]

Nếu API key được bật, dùng header x-api-key lấy qua kênh secret manager được quản trị viên chỉ định; không đưa giá trị khóa vào lệnh được lưu, chat hoặc log. Ví dụ response partial tổng hợp:

    {
      "success": true,
      "orderNo": "PO-DEMO-001",
      "acceptedCount": 1,
      "plannedCount": 2,
      "invalidCodes": [{"code": "BAD-DEMO-CODE", "reason": "invalidStructure"}],
      "duplicateCodes": []
    }

Các giá trị chỉ minh họa schema, không dùng làm lệnh nhận sản xuất. Request thật cần tới listener được phê duyệt và phải kiểm tra HTTP status cùng success/accepted/planned/danh sách loại. Timeout không đồng nghĩa server chưa lưu.

## 16.1 Căn cứ source và thuật ngữ

| Thuật ngữ | Nghĩa |
|---|---|
| PO | Production Order local, có mã PO và thời điểm tạo riêng |
| CodeContent | Toàn chuỗi camera/handheld/file; khóa exact, ordinal, phân biệt hoa thường |
| Pass | Kết quả nghiệp vụ local; không tự chứng minh PLC ACK hoặc Checkee Sent |
| PlcResult | Kết quả độc lập của lần gọi/bỏ qua PLC |
| Outbox | Ý định update PO đã commit trong scans DB, apply idempotent theo PO identity |
| PersistenceReady | Scan history và cập nhật PO đã đồng bộ để xét downstream |
| SendStatus | Trạng thái gửi Checkee, không phải trạng thái activation trong PO |
| Unknown | Chưa thể xác nhận request ngoài được xử lý hay chưa; cần reconcile trước retry |

Màn hình chính đặt Thông tin, Sản xuất và Chỉnh PLC trên thanh tab. PO selector/Tải PO/Bắt đầu/Huỷ PO nằm trong Thông tin > card THÔNG TIN SẢN XUẤT. Danh sách PO đã tải và truy xuất nằm ở Thêm > Truy xuất SX; thao tác lấy danh sách từ server ở trang đó dùng Tải PO từ server. Tra cứu mã và Thêm mã lần lượt nằm dưới Thêm.

Nội dung đã đối chiếu từ docs/windows-installation.md, docs/project-layout.md, docs/auth-roles.md, docs/contract.md, docs/MES-PO-API.md, docs/manual-activation.md, docs/checkee-codecontent.md, docs/printing.md, docs/plc-counters.md, docs/plc-settings.md, docs/multiconnect.md, docs/logging-sqlite.md, docs/async-scan-persistence-20261127.md, TanTienQR/Views/MainWindow.axaml, TanTienQR/Views/InfoView.axaml, TanTienQR/Views/ProductionOrdersView.axaml, TanTienQR/Views/PlcSettingsView.axaml, TanTienQR/Services/AppConfigModels.cs, TanTienQR/ViewModels/PlcSettingsViewModel.cs, src/ClassLibraryMT.Plc/PlcModels.cs, src/ClassLibraryMT.MultiConnect/Internal/FrameDecoder.cs, src/ClassLibraryMT.MultiConnect/Internal/UdpInputSource.cs, src/ClassLibraryMT.Po/ProductionOrderService.cs, TanTienQR/Services/CameraSignalWorker.cs, TanTienQR/Services/ScanPersistenceWorker.cs và TanTienQR/Services/CheckeeSendWorker.cs.

*Phiên bản tài liệu 1.0. Quản trị viên cần kiểm tra tài liệu còn khớp bản cài trên line trước mỗi lần đổi phiên bản.*

# 17. Cấu hình, Chỉnh PLC và MultiConnect

## 17.1 Camera, PLC và nhóm cấu hình cần restart

Mở Thêm > Cấu hình bằng tài khoản có EditConfig. Ở card CAMERA · ĐẦU ĐỌC MÃ, kiểm tra IP/host và Port TCP của đầu đọc. Ở card PLC (FINS/UDP), kiểm tra Bật PLC, host/cổng, Remote node, Local node, Timeout, số lần thử lại, Result, Ready và mapping counter. Các địa chỉ PLC là cấu hình theo line, phải đối chiếu với bản vẽ/ladder được duyệt.

1. Ghi lại cấu hình hiện hành trước khi chỉnh.
2. Đưa line vào điều kiện bảo trì, chờ scan đã nhận được drain và xác nhận sản phẩm không ở vùng nguy hiểm.
3. Chỉnh đúng field đã được phê duyệt rồi bấm Lưu cấu hình.
4. Với thay đổi Camera/PLC, đọc hộp thoại xác nhận áp dụng/hot-apply. Chỉ xác nhận khi chủ thiết bị đã đồng ý; nếu endpoint hoặc mapping còn nghi ngờ, hủy.
5. Chờ app báo lưu/áp dụng và trạng thái thiết bị ổn định. Việc hot-apply không chứng minh ladder hoặc phần cứng đã được nghiệm thu.
6. Với nhóm có banner Cần khởi động lại, giá trị đã lưu nhưng worker chưa dùng cấu hình mới. Lên lịch bảo trì, đóng intake và drain trước khi chọn restart. Chọn Để sau nếu chưa an toàn; không bấm restart liên tục.

Camera/PLC có đường xác nhận riêng. Không suy ra các module khác tự áp dụng trực tiếp. Nếu xuất hiện cảnh báo file development override, nhờ quản trị xác định nguồn cấu hình trước khi tiếp tục.

## 17.2 Chỉnh PLC: thông số và recipe

Top tab Chỉnh PLC chỉ hiện khi user có EditConfig. Màn hình hiển thị trạng thái kết nối, Webview camera, ô nhớ PLC và recipe. Đọc/ghi tham số hoặc apply recipe gửi lệnh thật tới thiết bị.

### Thêm hoặc sửa một thông số

1. Mở Chỉnh PLC, xác nhận PLC đang kết nối và chọn vùng Ô NHỚ PLC.
2. Bấm + Tham số. Trong form thêm, điền Tên, Ô nhớ, Kiểu dữ liệu, Chế độ truy cập và Mô tả.
3. Kiểu mới có thể chọn là Short (Int16), Int32 hoặc Bool. Short/Int32 dùng word address; Bool cần địa chỉ bit. Float chỉ còn để đọc/ghi các tham số cũ trong DB, không phải kiểu để tạo mới. Address/range phải được người phụ trách PLC duyệt.
4. Chọn Chỉ đọc, Chỉ ghi hoặc Đọc/Ghi theo contract ladder. Chỉ đọc không được ghi; chỉ ghi không được đọc.
5. Bấm Lưu trong dòng. Đọc status; nếu trùng tên, address/bit/type sai, sửa theo mapping chính thức. Không tạo alias để né lỗi cấu hình.
6. Để sửa, chọn dòng, bấm Sửa, thay field cần thiết rồi Lưu. Thứ tự sắp xếp chỉnh được trong form sửa sau khi tham số đã tạo. Dùng Xóa chỉ khi tham số không còn được recipe/quy trình dùng.

### Đọc, ghi và kiểm chứng giá trị

1. Chọn row để nạp tham số vào vùng ĐANG CHỌN; xác minh tên/address/type/access mode.
2. Bấm Đọc để lấy giá trị hiện tại. Nút Cập nhật đọc tất cả tham số có quyền đọc; xem kết quả/status từng row.
3. Để ghi, nhập giá trị hoặc chọn ON/OFF với Bool rồi bấm Ghi.
4. Đọc lại cùng row để xác minh readback. Nếu status lỗi hoặc readback không khớp, dừng và đối chiếu PLC/log; không thử nhiều giá trị đoán.

### Tạo, nạp và áp dụng recipe

1. Trong card Recipe, nhập tên tại TÊN MỚI rồi bấm Tạo.
2. Chọn recipe từ danh sách; nhập giá trị cho các tham số được phép ghi.
3. Nút Áp dụng ghi các giá trị đang nhập xuống PLC rồi lưu chúng vào recipe đang chọn. Đây là thao tác thiết bị, không phải chỉ lưu bản nháp local.
4. Nếu một số lần ghi thất bại, giao diện vẫn có thể lưu recipe đang nhập. Đọc status từng row; không kết luận PLC đã nhận đủ chỉ vì recipe được lưu.
5. Nút Tải lên nạp giá trị đã lưu của recipe vào các ô nhập; thao tác này chưa ghi PLC.
6. Nút Cập nhật đọc lại giá trị thực tế từ PLC để đối chiếu.
7. Nút riêng Áp dụng xuống PLC dùng giá trị đã lưu trong recipe được chọn, không dùng ô nhập chưa lưu. Đối chiếu recipe/sản phẩm và line trước khi bấm; đọc lại PLC sau đó.

CRUD, đọc/ghi và apply recipe được ghi UserActions theo user. Có thể xem lại tại Thêm > Lịch sử nếu role có ViewHistory. Việc lưu recipe hoặc lưu sau lần Apply không tự chứng minh mọi word đã ghi thành công.

## 17.3 MultiConnect

MultiConnect là adapter nối nguồn Serial, TCP client hoặc UDP vào TCP output theo framing của reader. Nó không thay protocol nghiệp vụ, trigger, handshake hoặc ánh xạ camera riêng.

1. Mở Thêm > Cấu hình, tìm card MULTI CONNECT · CHUYỂN GIAO THỨC SANG TCP. Form chứa Bật gateway, Trễ kết nối lại và Dài frame tối đa.
2. Danh sách Channels không chỉnh trực tiếp trong form này. Quản trị viên thiết bị cập nhật file cấu hình theo quy trình an toàn, backup trước và giữ nguyên key ngoài UI.
3. Serial dùng cổng COM/baud/data bits/parity/stop bits.
4. TcpClient dùng Host/Port để nối upstream lấy frame; ListenIp/ListenPort là TCP output downstream để ứng dụng/camera client kết nối.
5. UDP dùng UdpListenIp/UdpListenPort để nhận datagram; ListenIp/ListenPort là TCP output. Không nhầm upstream với output listener.
6. Xác nhận ListenPort không trùng giữa các channel bật. Bật gateway/channel, lưu và làm theo banner restart-required.
7. Trong Cấu hình camera, trỏ TCP client của ứng dụng tới TCP output listener đã được duyệt. Không dùng sample host/port.
8. Mở Thêm > MultiConnect trong cùng app để xem status gateway, số channel và danh sách Dữ liệu vào/Dữ liệu ra. UI giữ 50 dòng gần nhất mỗi phía; Xóa dữ liệu chỉ xóa buffer hiển thị.

Serial và TCP upstream phân frame theo CR hoặc LF; output phát TCP kèm CRLF. UDP datagram là gói vận chuyển, không tự động là frame hoàn chỉnh: cùng decoder giữ buffer qua nhiều lần nhận và chỉ tách ở CR/LF. Datagram không có delimiter có thể còn chờ hoặc nối vào dữ liệu kế tiếp. Khi buffer đã đạt MaxFrameLength, decoder phát phần đang có, xóa buffer rồi bỏ ký tự vừa vượt ngưỡng; đây không phải cơ chế từ chối cả frame an toàn. Đảm bảo nguồn gửi delimiter và độ dài nằm trong cấu hình đã duyệt, kiểm thử frame thực trong pilot trước khi bật. Serial cần COM driver/quyền truy cập; channel có thể lỗi độc lập. Nếu dùng standalone tool ngoài ứng dụng, tab này không có IPC tới tool đó nên có thể trống.

# 18. Máy in G10 và Điều khiển từ xa

Máy in nằm ở Thêm > Máy in; cấu hình ở Thêm > Cấu hình, trong hai card MÁY IN · G10 và MÁY IN · ĐIỀU KHIỂN TỪ XA. Module yêu cầu license entitlement printer. G10 TCP data và RDP screen là hai kênh khác nhau.

## 18.1 Cấu hình máy in G10

1. Trong card MÁY IN · G10, kiểm tra bật module, tên/mã máy in, host/port TCP, số lượng mỗi lần gửi, buffer, timeout và chu kỳ đối soát.
2. Đối chiếu firmware, host và data port với cấu hình được phê duyệt; không chép giá trị từ source/sample.
3. Bấm Lưu cấu hình. Nếu nhóm báo restart-required, dừng intake, drain rồi restart theo banner.
4. Mở Thêm > Máy in. Kiểm tra card KẾT NỐI DỮ LIỆU, trạng thái, thông điệp và buffer.

## 18.2 Điều khiển HMI từ xa

RDP cung cấp quyền điều khiển màn hình Windows HMI. Tự mở/ngắt phiên remote hoặc chuyển tab trong ứng dụng không tự phát lệnh giao thức máy in, nhưng thao tác chuột/bàn phím bên trong HMI có thể điều khiển máy in thật. Chỉ thao tác HMI khi line an toàn và được người phụ trách cho phép. RDP cũng không chứng minh TCP data đang hoạt động.

1. Trong card MÁY IN · ĐIỀU KHIỂN TỪ XA, bật màn hình remote chỉ khi Windows/RDP được phê duyệt.
2. Điền host RDP, cổng riêng, user, tên mục lưu credential và tùy chọn tự kết nối/timeout theo cấu hình duyệt. RDP port tách biệt với TCP data port.
3. Lưu và restart nếu banner yêu cầu. Không nhập password vào config/appsettings.
4. Trong Thêm > Máy in, mở Đăng nhập máy in, nhập password được cấp rồi chọn Lưu mật khẩu trên máy này. Credential đi vào Windows Credential Manager của user Windows đang đăng nhập.
5. Bấm Kết nối; kiểm tra status Màn hình và Dữ liệu riêng biệt. Dùng Ngắt để đóng phiên remote.
6. Nếu chứng thư remote không được Windows tin cậy, dừng và nhờ IT xử lý trust; không bỏ qua cảnh báo. Nếu RDP lỗi nhưng TCP còn sẵn sàng, xử lý từng kênh độc lập.

Luồng TCP data có thể dùng trên Linux; màn hình remote không được hỗ trợ ở đó. RDP/G10 thực tế chưa được xác nhận bởi harness UI này, cần UAT phần cứng.

## 18.3 Gửi mã và bảo trì

1. Xác minh đúng PO, máy in, license và hàng đợi.
2. Bấm Gửi mã vào máy in một lần; ứng dụng ghi Sent trước khi gửi payload MFD qua TCP.
3. Đọc phản hồi MFD OK rồi chờ sự kiện BACK để thành Printed.
4. Tạm dừng in để pause. Xóa buffer gửi CLR và có thể bỏ dữ liệu chưa in; chỉ dùng khi có người phụ trách cho phép.
5. Reset counter, vệ sinh đầu in, test phun và đọc danh sách bản tin là lệnh chủ động tới thiết bị; thao tác khi line an toàn.
6. Nếu mất kết nối sau trạng thái Sent, đối chiếu HMI, buffer và sản phẩm. Không tự gửi lại state chưa xác định.

PrintCodeStates được lưu trong từng PO database. Trạng thái in độc lập scan/PO/Checkee; không có một printer-state DB riêng theo cấu hình.

# 19. Tài liệu trong đợt bàn giao

Trong đợt bàn giao, khách hàng có thể mở [Wiki hướng dẫn VisionF](https://visionf-wiki.okeynhat.workers.dev/), [mô phỏng offline](https://visionf-wiki.okeynhat.workers.dev/simulator/) và [tải PDF handbook](https://visionf-wiki.okeynhat.workers.dev/downloads/VisionF-Huong-dan-van-hanh.pdf). Mô phỏng minh họa xử lý logic bằng dữ liệu tổng hợp, không kết nối PLC, camera hay dịch vụ production. Người phát hành cần xác nhận website, search, simulator và bản PDF đúng checksum/phiên bản trước khi gửi địa chỉ này cho khách.
