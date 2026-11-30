# Phụ lục thao tác cấu hình và kết nối thiết bị

Phụ lục này bổ sung các thao tác quản trị ở những màn hình Cấu hình, Chỉnh PLC, Máy in và MultiConnect. Đây là thao tác có thể ảnh hưởng thiết bị hoặc làm ngừng kết nối: chỉ người có quyền phù hợp mới thực hiện, trong thời điểm an toàn theo SOP. Các address, host, port và giá trị nhập trên từng line phải lấy từ bản vẽ/cấu hình được phê duyệt của chính máy đó. Không sử dụng bất kỳ giá trị minh họa nào từ tài liệu source.

## A. Cấu hình camera và PLC

### Mở màn hình và kiểm tra section

1. Chọn Thêm trên thanh tab, sau đó chọn Cấu hình. Menu này chỉ hiện cho role có EditConfig.
2. Trong card CAMERA · ĐẦU ĐỌC MÃ, kiểm tra IP đầu đọc và Port TCP. Các field này xác định kết nối tới camera/reader; ghi lại cấu hình hiện tại trước khi đổi.
3. Trong card PLC (FINS/UDP), kiểm tra Bật PLC, IP PLC, Port FINS, Remote node (DA1), Local node (SA1), Timeout, Số lần thử lại, Kết quả, Ready và counter mapping.
4. So khớp từng giá trị với checklist/mapping được phê duyệt. Những address kết quả, Ready, counter, reset và Clear là cấu hình theo line. Source có giá trị tham chiếu để giúp nhận diện field, không chứng minh ladder của khách dùng cùng mapping.
5. Không chỉnh kết nối camera/PLC khi sản phẩm đang đi qua máy. Báo ca, đưa intake/máy vào trạng thái bảo trì và chờ các thao tác scan đã nhận được drain.

### Lưu thay đổi camera/PLC

Camera/PLC là các nhóm có thể hot-apply. Khi lưu một thay đổi thiết bị, ứng dụng hiển thị xác nhận về kết nối/áp dụng. Đọc kỹ thông tin trước khi tiếp tục:

1. Bấm Lưu cấu hình sau khi giá trị đã được đối chiếu.
2. Nếu hộp thoại xác nhận áp dụng camera/PLC xuất hiện, chỉ xác nhận khi line ở trạng thái an toàn và người phụ trách thiết bị đã đồng ý. Nếu endpoint hoặc mapping chưa rõ, hủy để giữ runtime hiện tại.
3. Sau xác nhận, worker đưa intake vào chế độ maintenance/drain theo cơ chế áp dụng thiết bị. Chờ app báo đã lưu/đã áp dụng và camera/PLC kết nối lại.
4. Kiểm tra status, ảnh camera/status PLC và action log. Không coi việc lưu thành công là nghiệm thu mapping; phải kiểm tra giá trị và hành vi theo UAT của line.

### Thay đổi khác cần restart

Các card có field được đánh dấu cần khởi động lại sẽ giữ cấu hình đã lưu nhưng chưa dùng giá trị mới trong runtime. Sau lưu, đọc banner Cần khởi động lại ứng dụng và danh sách field bị ảnh hưởng:

1. Nếu cần ưu tiên tiếp tục ca, chọn Để sau. Cấu hình được giữ nhưng field đó chưa được nạp vào worker hiện tại.
2. Lên lịch bảo trì, đóng intake và xác nhận persistence/Checkee đã drain trước khi restart.
3. Chọn Khởi động lại ngay chỉ khi line đã an toàn; app/launcher sẽ đóng phiên và mở lại theo giao dịch được hỗ trợ.
4. Sau restart, kiểm tra lại status, section cấu hình và kết nối. Nếu banner còn hiển thị, đọc thông tin thay đổi thay vì bấm lặp.

Không suy ra tất cả config đều hot-apply. Camera và PLC có đường xác nhận riêng; các worker/kết nối khác phải tuân theo cờ restart trong form. Nếu appsettings.Development.json override warning xuất hiện, giá trị cấu hình local có thể bị ghi đè lúc khởi động; nhờ quản trị viên kiểm tra nguồn cấu hình trước khi tiếp tục.

## B. Chỉnh PLC: ô nhớ và recipe

Tab Chỉnh PLC ở thanh tab trên cùng, chỉ thấy khi user có EditConfig. Màn hình chia vùng thông số/recipe, trạng thái kết nối và Webview camera. Đọc/ghi tham số gửi lệnh thật tới PLC; không thử với giá trị chưa được chủ ladder duyệt.

### Thêm hoặc sửa một thông số

1. Mở Chỉnh PLC. Kiểm tra status PLC và vùng Webview; nếu đang mất kết nối, không dùng nút ghi.
2. Trong Ô NHỚ PLC, bấm + Tham số. Chọn dòng mới và điền Tên duy nhất, Ô nhớ, Kiểu dữ liệu, Chế độ truy cập và Mô tả.
3. Kiểu mới được chọn là Short (Int16), Int32 hoặc Bool. Short/Int32 dùng word address; Bool dùng address có bit. Float chỉ còn để đọc/ghi tham số cũ trong DB, không thể chọn để tạo mới. Address phải nằm trong vùng hỗ trợ và khớp kiểu.
4. Chọn Chỉ đọc, Chỉ ghi hoặc Đọc/Ghi theo quyền mà ladder cho phép. Tham số Chỉ đọc không được ghi; Chỉ ghi không được đọc.
5. Bấm Lưu trong dòng thông số. Đọc status phía dòng hoặc status tổng. Nếu trùng tên, address sai, bit không hợp lệ hay dữ liệu sai kiểu, sửa lại theo ladder; không tạo một alias tên khác để che mapping trùng.
6. Để sửa, chạm dòng cần sửa, dùng nút Sửa, đổi đúng field, bấm Lưu. Thứ tự sắp xếp chỉnh trong form sửa sau khi đã tạo. Dùng Xóa chỉ khi mapping không còn được recipe hay quy trình nào dùng.

Thay đổi parameter/recipe được lưu vào cơ sở dữ liệu tham số PLC cục bộ. Thao tác CRUD và đọc/ghi được ghi UserActions kèm user hiện tại, để có thể xem lại trong Thêm > Lịch sử nếu role có ViewHistory.

### Đọc hoặc ghi một thông số

1. Chọn row trong Ô NHỚ PLC để nạp tên, address, type, access mode vào vùng ĐANG CHỌN.
2. Đọc xác nhận type/mode/address trước khi hành động.
3. Bấm Đọc để lấy giá trị hiện tại từ PLC. Kết quả được hiển thị cùng status của row.
4. Để ghi, nhập giá trị vào ô nhập hoặc dùng ON/OFF cho Bool. Bấm Ghi và đợi status trả về.
5. Đọc lại cùng row sau ghi để xác minh readback. Nếu readback không khớp, dừng thay đổi thêm và liên hệ người phụ trách PLC.
6. Dùng Cập nhật để đọc tất cả tham số có quyền đọc. Nếu một lần đọc báo lỗi, xem status/row bị lỗi; không suy đoán mọi address đều đã đọc thành công.

Short/Int16 có giới hạn số có dấu 16-bit; Int32 dùng 2 word; Bool yêu cầu bit address. Float còn được đọc/ghi cho tham số legacy đã lưu. Validate giao diện không thay thế kiểm tra range theo logic máy.

### Tạo, lưu và áp dụng recipe

1. Trong card Recipe, nhập tên ở ô TÊN MỚI rồi bấm Tạo. Tên recipe phải riêng biệt; recipe mặc định không xóa được.
2. Chọn recipe từ danh sách và điền giá trị vào cột Nhập cho từng tham số có quyền ghi.
3. Nút Áp dụng ghi các giá trị đang nhập xuống PLC rồi lưu chúng vào recipe. Nếu một số lần ghi thất bại, recipe vẫn có thể được lưu; đọc status từng row và không kết luận PLC đã nhận đủ.
4. Tải lên nạp giá trị đã lưu của recipe vào form nhưng chưa ghi PLC. Cập nhật đọc lại giá trị thực tế từ PLC.
5. Nút riêng Áp dụng xuống PLC dùng giá trị đã lưu của recipe đang chọn, không dùng các ô nhập chưa lưu. Kiểm tra recipe/sản phẩm và trạng thái line trước khi bấm; đọc lại PLC sau đó.

Các thao tác apply được ghi log. Không dùng recipe từ line/sản phẩm khác nếu chưa được người phụ trách công nghệ xác nhận; việc lưu recipe không chứng minh mọi giá trị PLC đã được ghi thành công.

## C. Máy in G10 và Điều khiển từ xa

### Bật cấu hình dữ liệu G10

Máy in nằm trong Thêm > Máy in; configuration nằm trong Thêm > Cấu hình, ở hai card riêng: MÁY IN · G10 và MÁY IN · ĐIỀU KHIỂN TỪ XA. Máy in chỉ khả dụng khi license hợp lệ có entitlement printer.

1. Trong MÁY IN · G10, đối chiếu Bật module máy in, MFD_NAME trên máy in, mã máy in, tên, IP/host, Port TCP, số mã/lần gửi, buffer, timeout phản hồi và chu kỳ đối soát với cấu hình đã được duyệt.
2. Port TCP là kênh dữ liệu/điều khiển G10. Source có giá trị port tham chiếu; không chép mặc định nếu chưa đối chiếu firmware/mạng của thiết bị.
3. Lưu cấu hình. Thay đổi G10 yêu cầu restart ứng dụng để nạp kết nối mới; dùng banner Cần khởi động lại ứng dụng và khởi động trong cửa sổ bảo trì.
4. Sau restart mở Thêm > Máy in. Kiểm tra card KẾT NỐI DỮ LIỆU, trạng thái kết nối, bản tin, buffer và thông điệp.

### Cấu hình màn hình remote RDP

RDP là kênh màn hình/điều khiển HMI; nó tách biệt với TCP data channel tới G10. Tự mở/ngắt phiên RDP hoặc chuyển tab không tự phát START/STOP/CLR/RESET và không tự gửi lại mã; thao tác chuột/bàn phím bên trong HMI có thể điều khiển máy in thật. Chỉ thao tác HMI khi line an toàn và được người phụ trách cho phép.

1. Trong card MÁY IN · ĐIỀU KHIỂN TỪ XA, chỉ bật Bật màn hình máy in khi Windows/RDP được phê duyệt cho đúng thiết bị.
2. Điền Host RDP nếu khác host máy in, Cổng RDP, Tài khoản máy in, tùy chọn Tên lưu thông tin đăng nhập, Tự kết nối khi mở tab và Timeout kết nối.
3. Port RDP là port riêng; giá trị mặc định source có thể khác với port TCP của G10. Xác nhận với quản trị mạng/thiết bị; không suy ra host/port từ fixture.
4. Không nhập password vào Cấu hình hoặc appsettings. Lưu card và restart ứng dụng vì nhóm remote được nạp lúc khởi động.
5. Trên Windows mở Thêm > Máy in, mở vùng Đăng nhập máy in, nhập password đã được cấp rồi bấm Lưu mật khẩu trên máy này. Credential được lưu trong Windows Credential Manager theo user Windows hiện tại, không nằm trong appsettings.
6. Bấm Kết nối; xác nhận Màn hình và Dữ liệu có status riêng. Nếu RDP thất bại nhưng TCP dữ liệu sẵn sàng, xử lý riêng theo lỗi remote; một trạng thái không chứng minh trạng thái kênh còn lại.
7. Dùng Ngắt để chủ động ngắt phiên remote. Khi cần thay credential, nhập/lưu lại theo quy trình secret nội bộ. Windows phải tin cậy chứng thư remote của thiết bị; không bỏ qua cảnh báo chứng thư.

Tab Máy in trên Linux vẫn có luồng TCP data nhưng không hỗ trợ màn hình remote. Remote G10 thật, chứng thư và thao tác HMI cần nghiệm thu riêng trên Windows/hardware; các bài thử local chỉ kiểm tra UI/IPC.

### Gửi mã và lệnh bảo trì

1. Xác nhận PO đang chạy và hàng đợi/máy in đúng thiết bị.
2. Nhập số lượng, bấm Gửi mã vào máy in một lần. Ứng dụng ghi Sent trước khi gửi lệnh MFD qua TCP.
3. Đọc response MFD OK và chờ BACK để state thành Printed. NoResponse hoặc Sent chưa có BACK là tình trạng cần đối soát.
4. Dùng Tạm dừng in để pause. STOP không xóa buffer; Xóa buffer gửi CLR và có thể bỏ dữ liệu chưa in. Reset số đếm, vệ sinh đầu in, test phun và đọc danh sách bản tin là lệnh bảo trì chủ động; chỉ thao tác khi có người phụ trách.
5. Nếu mất kết nối sau khi Sent, kiểm tra HMI, buffer và sản phẩm trước khi quyết định. Không tự resend trạng thái chưa xác định.

## D. MultiConnect

MultiConnect là gateway đổi nguồn Serial, TCP client hoặc UDP thành một TCP server output theo framing của camera. Nó là adapter dữ liệu; không giải mã protocol nghiệp vụ hay thay thế handshake/trigger riêng của thiết bị.

### Cấu hình gateway và channel

1. Trong Thêm > Cấu hình, tìm card MULTI CONNECT · CHUYỂN GIAO THỨC SANG TCP.
2. Form UI hiển thị Bật gateway, Trễ kết nối lại và Dài frame tối đa. Các thiết lập được nạp khi app khởi động; save có thể tạo banner restart-required.
3. Danh sách Channels là mảng cấu hình và không được chỉnh trong form UI. Quản trị viên thiết bị cập nhật channel qua quy trình cấu hình an toàn, sao lưu file trước và giữ nguyên các key không hiển thị form. Không dùng sample channel/address.
4. Mỗi channel có name/type/enabled/listen address+port và field theo type:
   - Serial: cổng COM cùng baud/data bits/parity/stop bits.
   - TcpClient: Host/Port là upstream mà gateway kết nối để nhận frame; ListenIp/ListenPort là TCP output mà camera worker/app kết nối tới.
   - Udp: UdpListenIp/UdpListenPort nhận datagram; ListenIp/ListenPort là TCP output.
5. Kiểm tra ListenPort khác nhau giữa các channel đang bật. Bật gateway/channel, lưu cấu hình và restart ứng dụng theo banner.
6. Cấu hình Camera để TCP client trong app trỏ tới TCP output listener đã được mạng cho phép. Không nhầm upstream Host/Port của TcpClient với downstream ListenIp/ListenPort.

### Framing và quan sát

Serial và TCP upstream được phân frame theo CR hoặc LF; UDP datagram là gói vận chuyển, không tự động là frame. Cùng decoder giữ buffer qua các lần nhận và chỉ tách ở CR/LF, nên datagram thiếu delimiter có thể còn chờ hoặc nối vào dữ liệu kế tiếp. Gateway phát TCP output kèm CRLF. Khi buffer đã đạt MaxFrameLength, decoder phát phần đang có, xóa buffer rồi bỏ ký tự vừa vượt ngưỡng; đây không phải cơ chế từ chối cả frame. Đảm bảo nguồn gửi delimiter và độ dài nằm trong cấu hình được duyệt, rồi thử payload thực trong pilot.

1. Mở Thêm > MultiConnect sau khi gateway chạy trong chính app.
2. Kiểm tra trạng thái gateway, số channel chạy và tổng frame.
3. Đối chiếu hai danh sách Dữ liệu vào và Dữ liệu ra: vào là payload nhận từ upstream; ra là frame phát tới các TCP client. UI giữ tối đa 50 dòng mỗi phía để theo dõi gần nhất.
4. Nút Xóa dữ liệu chỉ xóa buffer hiển thị, không dừng channel hoặc xóa dữ liệu máy.
5. Nếu dùng tool MultiConnect riêng ngoài app, tab này không có IPC tới tool đó và có thể trống. Để giám sát trong UI, chạy gateway tích hợp bằng cấu hình ứng dụng.

Serial cần COM driver/quyền truy cập; cổng đang bị chiếm thì channel báo lỗi và thử lại. Các channel chạy độc lập; lỗi một channel không nhất thiết dừng các channel khác. Cấu hình channel/protocol cần được xác minh trong môi trường máy thật; các source diagram/manual không chứng minh kết nối ngoài đã hoạt động.

## Căn cứ source

Các thao tác được đối chiếu với docs/plc-settings.md, docs/printing.md, docs/multiconnect.md, TanTienQR/Views/PlcSettingsView.axaml, TanTienQR/Views/ConfigView.axaml, TanTienQR/Views/PrintView.axaml, TanTienQR/ViewModels/ConfigEditorViewModel.cs, TanTienQR/ViewModels/PlcSettingsViewModel.cs, TanTienQR/ViewModels/PrinterRemoteViewModel.cs, TanTienQR/ViewModels/MultiConnectViewModel.cs và TanTienQR/Services/AppConfigModels.cs.
