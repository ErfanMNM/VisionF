using ClassLibraryMT.Auth;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Licensing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TanTienQR.Models;
using TanTienQR.Views;

namespace TanTienQR.ViewModels;

/// <summary>
/// Điều hướng giữa các tab của giao diện SCADA và trạng thái WebView.
///
/// Phần này tách riêng khỏi <see cref="MainViewModel"/> để file không quá dài.
///
/// Mỗi tab được ẩn/hiện theo quyền của người dùng đang đăng nhập (xem
/// <see cref="RolePermissions"/>): Worker chỉ xem Thông tin + Sản xuất, Operator
/// thêm Cấu hình, Quản trị / Lập trình viên có thêm Lịch sử + Tài khoản.
///
/// Tab được DỰNG LẦN ĐẦU (lazy): mỗi tab là một <see cref="LazyTabHost"/>,
/// chỉ tạo View khi người dùng bấm mở tab đó lần đầu, sau đó cache lại.
/// </summary>
internal partial class MainViewModel
{
    /// <summary>URL mặc định khi cấu hình không hợp lệ.</summary>
    public const string DefaultWebUrl = "https://estrace.checkee.vn";

    /// <summary>Đã từng yêu cầu nạp trang web chưa (để chỉ nạp lần đầu).</summary>
    private bool _webRequested;

    /// <summary>
    /// Các host tab đã đăng ký, theo <see cref="AppSection"/> — dùng để dựng
    /// view lazy đúng lúc người dùng mở tab.
    /// </summary>
    private readonly Dictionary<AppSection, LazyTabHost> _tabHosts = [];

    /// <summary>
    /// Đăng ký host của 1 tab (gọi từ <c>MainWindow.OnOpened</c>).
    ///
    /// Host được giữ lại để khi người dùng bấm tab lần đầu, ta dựng View
    /// ngay tại chỗ (không chờ vòng layout) -> tab mở nhanh và không tạo
    /// hết 9 view khi mở app.
    /// </summary>
    /// <param name="section">Tab tương ứng.</param>
    /// <param name="host">Host chứa view của tab.</param>
    public void RegisterTabHost(AppSection section, LazyTabHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _tabHosts[section] = host;
    }

    /// <summary>
    /// Dựng view của tab (lazy) nếu chưa dựng. Không có tác dụng nếu tab
    /// chưa được đăng ký host (vd khi chạy preview trong IDE).
    /// </summary>
    /// <param name="section">Tab cần dựng.</param>
    private void EnsureTabCreated(AppSection section)
    {
        if (_tabHosts.TryGetValue(section, out var host))
        {
            host.EnsureCreated();
        }
    }

    // ---------- Tab hiện tại ----------

    /// <summary>Tab đang hiển thị.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInfoVisible))]
    [NotifyPropertyChangedFor(nameof(IsProductionVisible))]
    [NotifyPropertyChangedFor(nameof(IsConfigVisible))]
    [NotifyPropertyChangedFor(nameof(IsHistoryVisible))]
    [NotifyPropertyChangedFor(nameof(IsAccountsVisible))]
    [NotifyPropertyChangedFor(nameof(IsPlcSettingsVisible))]
    [NotifyPropertyChangedFor(nameof(IsDevVisible))]
    [NotifyPropertyChangedFor(nameof(IsCodeLookupVisible))]
    [NotifyPropertyChangedFor(nameof(IsManualActivationVisible))]
    [NotifyPropertyChangedFor(nameof(IsProductionOrdersVisible))]
    [NotifyPropertyChangedFor(nameof(IsPrintVisible))]
    [NotifyPropertyChangedFor(nameof(IsAboutVisible))]
    [NotifyPropertyChangedFor(nameof(IsMultiConnectVisible))]
    [NotifyPropertyChangedFor(nameof(IsUbuntuNetworkVisible))]
    [NotifyPropertyChangedFor(nameof(IsMoreActive))]
    [NotifyPropertyChangedFor(nameof(PageTitle))]
    [NotifyPropertyChangedFor(nameof(PageSubtitle))]
    public partial AppSection CurrentSection { get; set; } = AppSection.Info;

    /// <summary>True khi đang ở một tab nằm trong menu Thêm (không phải Thông tin / Sản xuất / Chỉnh PLC).</summary>
    public bool IsMoreActive =>
        CurrentSection is not (AppSection.Info or AppSection.Production or AppSection.PlcSettings);

    /// <summary>True khi đang ở tab Thông tin.</summary>
    public bool IsInfoVisible => CurrentSection == AppSection.Info;

    /// <summary>True khi đang ở tab Sản xuất (và có quyền xem).</summary>
    public bool IsProductionVisible =>
        CurrentSection == AppSection.Production && CanViewProduction;

    /// <summary>True khi đang ở tab Cấu hình (và có quyền sửa).</summary>
    public bool IsConfigVisible =>
        CurrentSection == AppSection.Configuration && CanEditConfig;

    /// <summary>True khi đang ở tab Lịch sử (và có quyền xem).</summary>
    public bool IsHistoryVisible =>
        CurrentSection == AppSection.History && CanViewHistory;

    /// <summary>True khi đang ở tab Tài khoản (và có quyền quản lý).</summary>
    public bool IsAccountsVisible =>
        CurrentSection == AppSection.Accounts && CanManageUsers;

    /// <summary>True khi đang ở tab Chỉnh PLC (và có quyền sửa cấu hình).</summary>
    public bool IsPlcSettingsVisible =>
        CurrentSection == AppSection.PlcSettings && CanEditPlc;

    /// <summary>True khi đang ở tab Dev (và là Lập trình viên).</summary>
    public bool IsDevVisible =>
        CurrentSection == AppSection.Dev && CanViewDev;

    /// <summary>
    /// True khi đang ở tab Tra cứu mã.
    ///
    /// Mọi vai trò đều được xem (không thêm quyền mới vào
    /// <c>ClassLibraryMT.Auth</c> vì ma trận quyền dùng chung cho mọi app).
    /// </summary>
    public bool IsCodeLookupVisible =>
        CurrentSection == AppSection.CodeLookup;

    public bool IsManualActivationVisible => CurrentSection == AppSection.ManualActivation;

    // The two scanner tabs share one transport. Close the old tab before opening
    // the next, including direct property navigation from login/test paths.
    partial void OnCurrentSectionChanging(AppSection oldValue, AppSection newValue)
    {
        if (oldValue == AppSection.CodeLookup) CodeLookup.Deactivate();
        if (oldValue == AppSection.ManualActivation) ManualActivation.Deactivate();
        if (oldValue == AppSection.UbuntuNetwork) UbuntuNetwork.WifiPassword = string.Empty;
        ActivateScannerTab(newValue);
    }

    /// <summary>Resume after Stop/login even when CurrentSection did not change.</summary>
    public void ResumeScannerTab() => ActivateScannerTab(CurrentSection);

    private void ActivateScannerTab(AppSection section)
    {
        if (section == AppSection.CodeLookup) CodeLookup.Activate();
        if (section == AppSection.ManualActivation) ManualActivation.Activate();
    }

    /// <summary>
    /// True khi đang ở tab Truy xuất Sản xuất (Local).
    ///
    /// Dùng chung quyền <see cref="Permission.ViewProduction"/> — mọi vai trò
    /// đều xem được, không thêm quyền mới vào <c>ClassLibraryMT.Auth</c>.
    /// </summary>
    public bool IsProductionOrdersVisible =>
        CurrentSection == AppSection.ProductionOrders && CanViewProduction;

    public bool IsPrintVisible => CurrentSection == AppSection.Print;

    /// <summary>
    /// True khi đang ở tab Giới thiệu (phiên bản, license, cập nhật).
    ///
    /// Mọi vai trò đều xem được — tab chỉ hiển thị thông tin, không mở
    /// thêm quyền mới trong <c>ClassLibraryMT.Auth</c>.
    /// </summary>
    public bool IsAboutVisible => CurrentSection == AppSection.About;

    /// <summary>
    /// True khi đang ở tab MultiConnect (giám sát dữ liệu vào/ra của gateway).
    /// Mọi vai trò đều xem được — tab chỉ hiển thị dữ liệu.
    /// </summary>
    public bool IsMultiConnectVisible => CurrentSection == AppSection.MultiConnect;

    public bool IsUbuntuNetworkVisible =>
        CurrentSection == AppSection.UbuntuNetwork && IsUbuntuNetworkAvailable;

    public bool IsUbuntuNetworkAvailable =>
        CanEditConfig && UbuntuNetwork.IsSupported;

    public bool CanUsePrinter => LicenseEntitlements.HasFeature(_license.Current, LicenseFeatures.Printer);

    /// <summary>Tiêu đề trên thanh header, đổi theo tab.</summary>
    public string PageTitle => CurrentSection switch
    {
        AppSection.Production => "Sản xuất",
        AppSection.Configuration => "Cấu hình",
        AppSection.History => "Lịch sử thao tác",
        AppSection.Accounts => "Tài khoản",
        AppSection.PlcSettings => "Chỉnh PLC",
        AppSection.Dev => "Dev",
        AppSection.CodeLookup => "Tra cứu mã",
        AppSection.ManualActivation => "Thêm mã",
        AppSection.ProductionOrders => "Truy xuất Sản xuất (Local)",
        AppSection.Print => "Máy in",
        AppSection.About => "Giới thiệu",
        AppSection.MultiConnect => "MultiConnect",
        AppSection.UbuntuNetwork => "Mạng Ubuntu",
        _ => "Thông tin",
    };

    /// <summary>Mô tả phụ trên thanh header, đổi theo tab.</summary>
    public string PageSubtitle => CurrentSection switch
    {
        AppSection.Production => "Theo dõi sản xuất trên hệ thống Checkee",
        AppSection.Configuration => "Tham số camera, PLC và web — áp dụng sau khi khởi động lại",
        AppSection.History => "Nhật ký thao tác của người dùng — dành cho nhà phát triển",
        AppSection.Accounts => "Quản lý tài khoản người dùng và phân quyền truy cập",
        AppSection.PlcSettings => "Đọc/ghi ô nhớ PLC Omron, quản lý tham số và áp dụng recipe",
        AppSection.Dev => "Trạng thái runtime, bộ đếm, bộ nhớ, log kỹ thuật — dành cho nhà phát triển",
        AppSection.CodeLookup => "Tra cứu mã đã quét qua hệ thống — nhập tay hoặc quét bằng handheld cầm tay",
        AppSection.ManualActivation => "Nhập tay hoặc quét COM để thêm mã vào PO đang chạy — lưu 10 lần nhận gần nhất",
        AppSection.ProductionOrders => "Quản lý lệnh sản xuất (PO) tải từ server — bắt đầu / hoàn tất sản xuất",
        AppSection.Print => "Gửi mã từ PO vào máy in và theo dõi xác nhận, mực, lỗi",
        AppSection.About => "Phiên bản phần mềm, giấy phép sử dụng và cập nhật",
        AppSection.MultiConnect => "Dữ liệu vào/ra của các kênh Serial, TCP client, UDP — 50 dòng gần nhất mỗi bên",
        AppSection.UbuntuNetwork => "Quét Wi-Fi và cấu hình IPv4 Ethernet qua NetworkManager",
        _ => "Nhận tín hiệu camera và gửi kết quả xuống PLC Omron (D12 = kết quả, D16 = Ready)",
    };

    // ---------- Quyền hiển thị tab ----------

    /// <summary>True khi người dùng có quyền xem tab Thông tin.</summary>
    public bool CanViewInfo => _session.Can(Permission.ViewInfo);

    /// <summary>True khi người dùng có quyền xem tab Sản xuất.</summary>
    public bool CanViewProduction => _session.Can(Permission.ViewProduction);

    /// <summary>True khi người dùng có quyền mở tab Cấu hình.</summary>
    public bool CanEditConfig => _session.Can(Permission.EditConfig);

    /// <summary>True khi người dùng có quyền mở tab Lịch sử.</summary>
    public bool CanViewHistory => _session.Can(Permission.ViewHistory) && _historyView.IsHistoryEnabled;

    /// <summary>True khi người dùng có quyền mở tab Chỉnh PLC.</summary>
    public bool CanEditPlc => _session.Can(Permission.EditConfig);

    /// <summary>
    /// True khi người dùng được mở tab Dev.
    ///
    /// Kiểm tra TRỰC TIẾP vai trò Lập trình viên, KHÔNG dùng cờ
    /// <see cref="Permission"/> — ma trận quyền nằm trong lib
    /// <c>ClassLibraryMT.Auth</c> và dùng chung cho mọi app trong repo,
    /// nên không thêm quyền mới chỉ riêng cho TanTienQR.
    /// </summary>
    public bool CanViewDev => _session.CurrentRole == UserRole.Developer;

    /// <summary>
    /// Cập nhật lại tất cả cờ quyền (gọi khi phiên đăng nhập thay đổi).
    /// </summary>
    public void RefreshPermissionFlags()
    {
        OnPropertyChanged(nameof(CanViewInfo));
        OnPropertyChanged(nameof(CanViewProduction));
        OnPropertyChanged(nameof(CanEditConfig));
        OnPropertyChanged(nameof(CanViewHistory));
        OnPropertyChanged(nameof(CanManageUsers));
        OnPropertyChanged(nameof(CanEditPlc));
        OnPropertyChanged(nameof(CanViewDev));
        OnPropertyChanged(nameof(IsInfoVisible));
        OnPropertyChanged(nameof(IsProductionVisible));
        OnPropertyChanged(nameof(IsConfigVisible));
        OnPropertyChanged(nameof(IsHistoryVisible));
        OnPropertyChanged(nameof(IsAccountsVisible));
        OnPropertyChanged(nameof(IsPlcSettingsVisible));
        OnPropertyChanged(nameof(IsDevVisible));
        OnPropertyChanged(nameof(IsCodeLookupVisible));
        OnPropertyChanged(nameof(IsManualActivationVisible));
        OnPropertyChanged(nameof(IsProductionOrdersVisible));
        OnPropertyChanged(nameof(CanUsePrinter));
        OnPropertyChanged(nameof(IsPrintVisible));
        OnPropertyChanged(nameof(IsAboutVisible));
        OnPropertyChanged(nameof(IsUbuntuNetworkAvailable));
        OnPropertyChanged(nameof(IsUbuntuNetworkVisible));
    }

    // ---------- Lệnh chuyển tab ----------

    /// <summary>Chuyển sang tab Thông tin.</summary>
    [RelayCommand]
    private void ShowInfoTab()
    {
        SwitchTo(AppSection.Info, "Thông tin");

        // Phòng trường hợp danh sách PO chưa được nạp (luồng khởi tạo khác).
        ProductionOrders.Load();
    }

    /// <summary>Chuyển sang tab Sản xuất (nạp web nếu chưa nạp).</summary>
    [RelayCommand]
    private void ShowProductionTab()
    {
        if (!CanViewProduction)
        {
            return;
        }

        SwitchTo(AppSection.Production, "Sản xuất");

        if (!IsWebEnabled)
        {
            // Web bị tắt trong cấu hình -> không khởi tạo WebView2.
            HasWebError = false;
            IsWebLoading = false;
            WebStatusText = "Tính năng web đang bị tắt trong tab Cấu hình.";
            return;
        }

        // Chỉ tải trang ở lần mở đầu tiên để không tốn tài nguyên
        // (khởi tạo WebView2 tốn thời gian và bộ nhớ).
        if (!_webRequested)
        {
            _webRequested = true;
            IsWebLoading = true;
            HasWebError = false;
            WebStatusText = "Đang tải...";
            WebSource = new Uri(WebUrl);
        }
    }

    /// <summary>Chuyển sang tab Cấu hình.</summary>
    [RelayCommand]
    private void ShowConfigTab()
    {
        if (!CanEditConfig)
        {
            return;
        }

        SwitchTo(AppSection.Configuration, "Cấu hình");

        // Keep an unsaved draft intact when reopening the configuration tab.
        if (!ConfigEditor.HasUnsavedChanges) ConfigEditor.Load();
    }

    /// <summary>Chuyển sang tab Lịch sử (mục nhà phát triển).</summary>
    [RelayCommand]
    private void ShowHistoryTab()
    {
        if (!CanViewHistory)
        {
            return;
        }

        SwitchTo(AppSection.History, "Lịch sử");
        HistoryView?.LoadCommand.Execute(null);
    }

    /// <summary>Chuyển sang tab Tài khoản (quản trị tài khoản người dùng).</summary>
    [RelayCommand]
    private void ShowAccountsTab()
    {
        if (!CanManageUsers)
        {
            return;
        }

        SwitchTo(AppSection.Accounts, "Tài khoản");
        AccountsView?.LoadCommand.Execute(null);
    }

    /// <summary>Chuyển sang tab Chỉnh PLC (webview camera + tham số PLC + recipe).</summary>
    [RelayCommand]
    private void ShowPlcSettingsTab()
    {
        if (!CanEditPlc)
        {
            return;
        }

        SwitchTo(AppSection.PlcSettings, "Chỉnh PLC");

        // Chỉ khởi tạo WebView2 camera khi người dùng thực sự mở tab.
        PlcSettings?.EnableCameraWeb();

        // Luôn đọc lại giá trị thực tế từ PLC khi mở tab, để bảng ô nhớ
        // hiển thị đúng trạng thái máy đang chạy.
        PlcSettings?.RefreshAllCommand.Execute(null);
    }

    /// <summary>
    /// Chuyển sang tab Dev (trạng thái runtime — chỉ Lập trình viên).
    /// </summary>
    [RelayCommand]
    private void ShowDevTab()
    {
        if (!CanViewDev)
        {
            return;
        }

        SwitchTo(AppSection.Dev, "Dev");

        // Bật timer refresh của tab Dev (chỉ chạy khi tab đang mở).
        DevView.Activate();
    }

    /// <summary>
    /// Chuyển sang tab Tra cứu mã (tra cứu mã đã quét qua hệ thống).
    /// </summary>
    [RelayCommand]
    private void ShowCodeLookupTab()
    {
        SwitchTo(AppSection.CodeLookup, "Tra cứu mã");

        // Nạp danh sách mã quét gần đây (không ghi đè kết quả đang tra cứu).
        CodeLookup.LoadCommand.Execute(null);
    }

    [RelayCommand]
    private void ShowManualActivationTab() => SwitchTo(AppSection.ManualActivation, "Thêm mã");

    /// <summary>
    /// Chuyển sang tab Truy xuất Sản xuất (Local) — quản lý PO.
    /// </summary>
    [RelayCommand]
    private void ShowProductionOrdersTab()
    {
        if (!CanViewProduction)
        {
            return;
        }

        SwitchTo(AppSection.ProductionOrders, "Truy xuất Sản xuất (Local)");

        // Nạp danh sách PO (nếu chưa có) khi mở tab.
        ProductionOrders.Load();
    }

    [RelayCommand]
    private void ShowPrintTab()
    {
        SwitchTo(AppSection.Print, "Máy in");
        if (CanUsePrinter) Print.RefreshCommand.Execute(null);
    }

    [RelayCommand]
    private void ShowUbuntuNetworkTab()
    {
        if (!IsUbuntuNetworkAvailable)
            return;

        SwitchTo(AppSection.UbuntuNetwork, "Mạng Ubuntu");
    }

    /// <summary>Chuyển sang tab MultiConnect (dữ liệu vào/ra của gateway).</summary>
    [RelayCommand]
    private void ShowMultiConnectTab()
    {
        SwitchTo(AppSection.MultiConnect, "MultiConnect");
    }

    /// <summary>
    /// Chuyển sang tab Giới thiệu (phiên bản, license, cập nhật phần mềm).
    /// </summary>
    [RelayCommand]
    private void ShowAboutTab()
    {
        SwitchTo(AppSection.About, "Giới thiệu");

        // Phiên bản hiện tại và trạng thái license có thể đổi sau khi cập nhật
        // hoặc nhập license mới -> làm mới khi mở tab.
        RefreshLicenseInfo();
    }

    /// <summary>
    /// Chuyển tab và ghi lại thao tác của người dùng.
    /// </summary>
    /// <param name="section">Tab đích.</param>
    /// <param name="label">Tên tab hiển thị.</param>
    private void SwitchTo(AppSection section, string label)
    {
        var changed = CurrentSection != section;

        // Rời khỏi tab Dev -> tắt timer để không tự làm mới khi không nhìn thấy.
        if (changed && CurrentSection == AppSection.Dev)
        {
            DevView.Deactivate();
        }

        CurrentSection = section;

        // Dựng view của tab (lazy) đúng lúc người dùng mở tab lần đầu.
        EnsureTabCreated(section);

        if (changed)
        {
            _actionLog.Log("Tab.Switch", "Tab", label, UserActionResults.Success);
        }
    }

    // ---------- WebView ----------

    /// <summary>URL trang web hiện tại (lấy từ cấu hình).</summary>
    public string WebUrl { get; private set; } = DefaultWebUrl;

    /// <summary>True khi tính năng web được bật trong cấu hình.</summary>
    public bool IsWebEnabled { get; private set; } = true;

    /// <summary>True khi tính năng web bị tắt trong cấu hình.</summary>
    public bool IsWebDisabled => !IsWebEnabled;

    /// <summary>Địa chỉ trang đang hiển thị trong WebView.</summary>
    [ObservableProperty]
    public partial Uri WebSource { get; set; } = new("about:blank");

    /// <summary>True khi trang đang tải.</summary>
    [ObservableProperty]
    public partial bool IsWebLoading { get; set; }

    /// <summary>True khi tải trang thất bại.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWebOk))]
    public partial bool HasWebError { get; set; }

    /// <summary>Thông báo trạng thái WebView.</summary>
    [ObservableProperty]
    public partial string WebStatusText { get; set; } = "Chưa tải";

    /// <summary>True khi WebView không lỗi.</summary>
    public bool IsWebOk => !HasWebError;

    /// <summary>View gọi khi WebView bắt đầu điều hướng.</summary>
    public void OnWebNavigationStarted()
    {
        if (!_webRequested)
        {
            // Sự kiện của trang about:blank ban đầu.
            return;
        }

        IsWebLoading = true;
        HasWebError = false;
        WebStatusText = "Đang tải...";
    }

    /// <summary>View gọi khi WebView điều hướng xong (thành công hoặc thất bại).</summary>
    public void OnWebNavigationCompleted(bool success)
    {
        if (!_webRequested)
        {
            // Sự kiện của trang about:blank ban đầu.
            return;
        }

        IsWebLoading = false;
        HasWebError = !success;
        WebStatusText = success
            ? "Đã tải"
            : "Không tải được trang. Kiểm tra kết nối mạng hoặc WebView2 Runtime rồi bấm Tải lại.";
    }
}
