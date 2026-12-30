using System.Globalization;
using PropertyChangedEventArgs = System.ComponentModel.PropertyChangedEventArgs;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ClassLibraryMT.Auth;
using ClassLibraryMT.DeviceStatus;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Licensing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using TanTienQR.Services;
using TanTienQR.Models;
using TanTienQR.Views;

namespace TanTienQR.ViewModels;

/// <summary>
/// Trạng thái toàn cục của ứng dụng TanTienQR: trạng thái app, trạng thái
/// camera/PLC, đồng hồ, các chỉ số và quản lý license.
///
/// Nguồn sự thật cho trạng thái là <see cref="AppStateManager"/> trong
/// <c>ClassLibraryMT</c> (static registry, không có event). Vì vậy ViewModel
/// poll mỗi 500ms — tần suất thấp, an toàn luồng, độ trễ tối đa 500ms.
/// </summary>
internal partial class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly CultureInfo ViCulture = CreateViCulture();

    private readonly ScanFeed _feed;
    private readonly PlcWriter _plcWriter;
    private readonly LicenseManager _license;
    private readonly ConfigEditorViewModel _configEditor;
    private readonly IOptions<WebOptions> _webOptions;
    private readonly HistoryViewModel _historyView;
    private readonly AccountsViewModel _accountsView;
    private readonly PlcSettingsViewModel _plcSettingsView;
    private readonly DevViewModel _devView;
    private readonly CodeLookupViewModel _codeLookupView;
    private readonly ProductionInfoViewModel _productionInfo;
    private readonly ProductionOrdersViewModel _productionOrders;
    public PrintViewModel Print { get; }
    public ManualActivationViewModel ManualActivation { get; }

    /// <summary>Tab MultiConnect: dữ liệu vào/ra của các kênh gateway.</summary>
    public MultiConnectViewModel MultiConnect { get; }

    /// <summary>Quản lý Wi-Fi và IPv4 Ethernet trên Ubuntu.</summary>
    public UbuntuNetworkViewModel UbuntuNetwork { get; }

    /// <summary>Độ trễ Internet, độc lập với kết nối camera và PLC.</summary>
    public InternetStatusViewModel Internet { get; }

    private readonly VirtualKeyboardViewModel _keyboard;
    private readonly IUserActionLogger _actionLog;
    private readonly ISessionContext _session;
    private readonly ILogger<MainViewModel> _logger;
    private readonly CancellationTokenSource _cts = new();
    public UpdateClient Updates { get; }

    /// <summary>ViewModel đăng nhập (overlay trong MainWindow) — xem MainViewModel.Login.cs.</summary>
    private readonly LoginViewModel _login;

    private DispatcherTimer? _pollTimer;    private Task? _feedTask;
    private Window? _window;

    /// <summary>Đánh dấu đã dispose — chặn Dispose() chạy 2 lần.</summary>
    private bool _disposed;

    public MainViewModel(
        ScanFeed feed,
        PlcWriter plcWriter,
        LicenseManager license,
        LicensePortalClient licensePortal,
        IOptions<LicensePortalOptions> licensePortalOptions,
        IOptions<WebOptions> webOptions,
        ConfigEditorViewModel configEditor,
        HistoryViewModel historyView,
        AccountsViewModel accountsView,
        PlcSettingsViewModel plcSettingsView,
        DevViewModel devView,
        CodeLookupViewModel codeLookupView,
        ManualActivationViewModel manualActivation,
        ProductionInfoViewModel productionInfo,
        ProductionOrdersViewModel productionOrders,
        PrintViewModel print,
        MultiConnectViewModel multiConnect,
        UbuntuNetworkViewModel ubuntuNetwork,
        InternetStatusViewModel internet,
        VirtualKeyboardViewModel keyboard,
        LoginViewModel login,
        IUserActionLogger actionLog,
        ISessionContext session,
        UpdateClient updates,
        ILogger<MainViewModel> logger)
    {
        Updates = updates;
        _feed = feed;
        _plcWriter = plcWriter;
        _license = license;
        _licensePortal = licensePortal;
        LicensePortalUrl = licensePortalOptions.Value.BaseUrl;
        _configEditor = configEditor;
        _webOptions = webOptions;
        _configEditor.DeviceConfigurationApplied += OnDeviceConfigurationApplied;
        _configEditor.RuntimeConfigurationApplied += OnRuntimeConfigurationApplied;
        _historyView = historyView;
        _historyView.PropertyChanged += OnHistoryViewPropertyChanged;
        _accountsView = accountsView;
        _plcSettingsView = plcSettingsView;
        _devView = devView;
        _codeLookupView = codeLookupView;
        ManualActivation = manualActivation;
        _productionInfo = productionInfo;
        _productionOrders = productionOrders;
        Print = print;
        MultiConnect = multiConnect;
        UbuntuNetwork = ubuntuNetwork;
        Internet = internet;
        _keyboard = keyboard;
        _login = login;
        _actionLog = actionLog;
        _session = session;
        _logger = logger;

        // URL web lấy từ cấu hình; nếu cấu hình sai thì dùng URL mặc định.
        var web = webOptions.Value;
        IsWebEnabled = web.Enabled;

        var url = web.Url;
        WebUrl = string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _)
            ? DefaultWebUrl
            : url.Trim();

        // Theo dõi phiên đăng nhập để cập nhật quyền hiển thị khi user đổi.
        _session.Changed += OnSessionChanged;

        RefreshCurrentUser();
    }

    private static CultureInfo CreateViCulture()
    {
        try
        {
            return new CultureInfo("vi-VN");
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    // ---------- Trạng thái ứng dụng ----------

    /// <summary>Phiên bản assembly đang chạy.</summary>
    public string AppVersionText { get; } = BuildAppVersion();

    private static string BuildAppVersion() => ApplicationVersion.Current;

    /// <summary>Trạng thái vận hành (Initializing / Ready / Stopped / Error).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppStateBadgeClass))]
    [NotifyPropertyChangedFor(nameof(AppStateDetail))]
    public partial string AppStateText { get; set; } = "Đang khởi động";

    /// <summary>Class style cho badge trạng thái app (running / warning / fault).</summary>
    public string AppStateBadgeClass => AppStateText switch
    {
        "Sẵn sàng" => "running",
        "Đã dừng" => "warning",
        "Lỗi" => "fault",
        _ => "",
    };

    /// <summary>Mô tả ngắn trạng thái để hiển thị dưới tiêu đề.</summary>
    public string AppStateDetail => AppStateText switch
    {
        "Sẵn sàng" => "Camera và PLC đang hoạt động bình thường",
        "Đã dừng" => "Mất kết nối thiết bị — kiểm tra camera hoặc PLC",
        "Lỗi" => LicenseStatusText == "Không hợp lệ"
            ? "License không hợp lệ — nhập license để chạy"
            : "Ứng dụng đang gặp lỗi",
        _ => "Đang thiết lập kết nối thiết bị",
    };

    /// <summary>True khi app sẵn sàng (D16 = 1).</summary>
    [ObservableProperty]
    public partial bool IsReady { get; set; }

    // ---------- Trạng thái thiết bị ----------

    /// <summary>Trạng thái camera.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCameraConnected))]
    [NotifyPropertyChangedFor(nameof(CameraLedClass))]
    [NotifyPropertyChangedFor(nameof(CameraCardClass))]
    [NotifyPropertyChangedFor(nameof(IsCameraBlinking))]
    public partial string CameraStatusText { get; set; } = "Chưa kết nối";

    /// <summary>True khi camera đang kết nối.</summary>
    public bool IsCameraConnected => CameraStatusText == "Đã kết nối";

    /// <summary>Class cho LED camera (on / off / warn).</summary>
    public string CameraLedClass => CameraStatusText switch
    {
        "Đã kết nối" => "on",
        "Đang kết nối lại" => "warn",
        _ => "off",
    };

    /// <summary>
    /// Class cho card thiết bị camera: viền + nền theo trạng thái.
    /// Khi đang kết nối lại thì thêm "blink" để LED và viền chớp nhấp nháy.
    /// </summary>
    public string CameraCardClass => CameraStatusText switch
    {
        "Đã kết nối" => "ok",
        "Đang kết nối lại" => "warn blink",
        _ => "fault",
    };

    /// <summary>True khi camera đang kết nối lại (LED chớp).</summary>
    public bool IsCameraBlinking => CameraStatusText == "Đang kết nối lại";

    /// <summary>Trạng thái PLC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlcConnected))]
    [NotifyPropertyChangedFor(nameof(PlcLedClass))]
    [NotifyPropertyChangedFor(nameof(PlcCardClass))]
    [NotifyPropertyChangedFor(nameof(IsPlcBlinking))]
    public partial string PlcStatusText { get; set; } = "Chưa kết nối";

    /// <summary>True khi PLC kết nối được.</summary>
    public bool IsPlcConnected => PlcStatusText == "Đã kết nối";

    /// <summary>Class cho LED PLC (on / off / warn).</summary>
    public string PlcLedClass => PlcStatusText switch
    {
        "Đã kết nối" => "on",
        "Đang kết nối lại" => "warn",
        _ => "off",
    };

    /// <summary>Class cho card thiết bị PLC: viền + nền theo trạng thái.</summary>
    public string PlcCardClass => PlcStatusText switch
    {
        "Đã kết nối" => "ok",
        "Đang kết nối lại" => "warn blink",
        _ => "fault",
    };

    /// <summary>True khi PLC đang kết nối lại (LED chớp).</summary>
    public bool IsPlcBlinking => PlcStatusText == "Đang kết nối lại";

    // ---------- Đồng hồ ----------

    [ObservableProperty]
    public partial string ClockText { get; set; } = "--:--:--";

    [ObservableProperty]
    public partial string DateText { get; set; } = string.Empty;

    // ---------- Chỉ số ----------

    /// <summary>Tổng số lần quét.</summary>
    [ObservableProperty]
    public partial long TotalScans { get; set; } = -1;

    /// <summary>Số mã hợp lệ (Pass).</summary>
    [ObservableProperty]
    public partial long PassCount { get; set; } = -1;

    /// <summary>Số mã lỗi (Fail).</summary>
    [ObservableProperty]
    public partial long FailCount { get; set; } = -1;

    /// <summary>Tỷ lệ đạt (%), 0 khi chưa có lần quét nào.</summary>
    [ObservableProperty]
    public partial double PassRate { get; set; }

    /// <summary>Mã vừa quét gần nhất.</summary>
    [ObservableProperty]
    public partial string LastScanText { get; set; } = "—";

    /// <summary>Thời điểm lần quét gần nhất.</summary>
    [ObservableProperty]
    public partial string LastScanTimeText { get; set; } = "—";

    // ---------- License ----------

    /// <summary>
    /// Trình chỉnh sửa cấu hình (tab Cấu hình).
    /// </summary>
    public ConfigEditorViewModel ConfigEditor => _configEditor;

    /// <summary>
    /// Trang lịch sử thao tác (tab Lịch sử, mục nhà phát triển).
    /// </summary>
    public HistoryViewModel HistoryView => _historyView;

    /// <summary>
    /// Trang quản lý tài khoản (tab Tài khoản, nhóm Quản trị).
    /// </summary>
    public AccountsViewModel AccountsView => _accountsView;

    /// <summary>
    /// Trang chỉnh PLC (tab Chỉnh PLC: webview camera, tham số ô nhớ, recipe).
    /// </summary>
    public PlcSettingsViewModel PlcSettings => _plcSettingsView;

    /// <summary>
    /// Trang Dev (tab Dev: trạng thái runtime, bộ đếm, bộ nhớ, log kỹ thuật).
    /// </summary>
    public DevViewModel DevView => _devView;

    /// <summary>
    /// Trang tra cứu mã (tab Tra cứu mã: nhập tay / handheld cầm tay).
    /// </summary>
    public CodeLookupViewModel CodeLookup => _codeLookupView;

    /// <summary>
    /// Bảng thông tin sản xuất (tab Thông tin sản xuất trong InfoView).
    /// </summary>
    public ProductionInfoViewModel ProductionInfo => _productionInfo;

    /// <summary>
    /// Trang truy xuất sản xuất (tab Truy xuất Sản xuất Local: quản lý PO).
    /// </summary>
    public ProductionOrdersViewModel ProductionOrders => _productionOrders;

    /// <summary>
    /// Bàn phím ảo cho máy cảm ứng (hiện khi chạm vào ô nhập).
    /// </summary>
    public VirtualKeyboardViewModel Keyboard => _keyboard;

    // ---------- Phiên đăng nhập & phân quyền ----------

    /// <summary>Tên đăng nhập của người đang dùng app.</summary>
    [ObservableProperty]
    public partial string CurrentUserName { get; set; } = "—";

    /// <summary>Tên hiển thị của người đang dùng app.</summary>
    [ObservableProperty]
    public partial string CurrentUserDisplayName { get; set; } = "—";

    /// <summary>Vai trò của người đang dùng app (tiếng Việt).</summary>
    [ObservableProperty]
    public partial string CurrentRoleText { get; set; } = "—";

    /// <summary>Chữ cái đầu tiên của tên hiển thị (dùng cho avatar tròn).</summary>
    [ObservableProperty]
    public partial string CurrentUserInitial { get; set; } = "?";

    /// <summary>
    /// Class style cho badge vai trò (theo màu: worker / operator / admin / dev).
    /// </summary>
    public string CurrentRoleBadgeClass => _session.CurrentRole switch
    {
        UserRole.Worker => "idle",
        UserRole.Operator => "running",
        UserRole.Administrator => "accent",
        UserRole.Developer => "developer",
        _ => "idle",
    };

    /// <summary>True nếu vai trò hiện tại là Nhân viên (Worker).</summary>
    public bool IsRoleWorker => _session.CurrentRole == UserRole.Worker;

    /// <summary>True nếu vai trò hiện tại là Vận hành (Operator).</summary>
    public bool IsRoleOperator => _session.CurrentRole == UserRole.Operator;

    /// <summary>True nếu vai trò hiện tại là Quản trị (Administrator).</summary>
    public bool IsRoleAdministrator => _session.CurrentRole == UserRole.Administrator;

    /// <summary>True nếu vai trò hiện tại là Lập trình viên (Developer).</summary>
    public bool IsRoleDeveloper => _session.CurrentRole == UserRole.Developer;

    /// <summary>True khi người dùng hiện tại có quyền quản lý tài khoản.</summary>
    public bool CanManageUsers => _session.Can(Permission.ManageUsers);

    /// <summary>
    /// Đăng xuất: kết thúc phiên và hiện lại overlay đăng nhập.
    ///
    /// KHÔNG đóng cửa sổ chính — overlay đăng nhập phủ lên lại, người dùng
    /// đăng nhập tiếp mà không phải dựng lại cửa sổ (hết giật).
    /// </summary>
    [RelayCommand]
    private void Logout()
    {
        _actionLog.Log(
            "Auth.Logout",
            "User",
            $"Dang xuat tai khoan {_session.CurrentUser?.Username ?? "?"}",
            UserActionResults.Success);

        _session.SignOut();

        // Hiện lại overlay đăng nhập + tạm dừng app (dừng poll, timer tab Dev).
        ShowLoginOverlay();
    }

    /// <summary>
    /// Cập nhật thông tin người dùng hiện tại + các cờ quyền hiển thị.
    /// </summary>
    private void RefreshCurrentUser()
    {
        var user = _session.CurrentUser;

        CurrentUserName = user?.Username ?? "—";
        CurrentUserDisplayName = string.IsNullOrWhiteSpace(user?.DisplayName)
            ? (user?.Username ?? "—")
            : user.DisplayName;
        CurrentRoleText = user?.RoleName ?? "—";
        CurrentUserInitial = string.IsNullOrWhiteSpace(CurrentUserDisplayName)
            ? "?"
            : CurrentUserDisplayName[..1].ToUpperInvariant();

        OnPropertyChanged(nameof(CurrentRoleBadgeClass));
        OnPropertyChanged(nameof(CanManageUsers));
        OnPropertyChanged(nameof(IsRoleWorker));
        OnPropertyChanged(nameof(IsRoleOperator));
        OnPropertyChanged(nameof(IsRoleAdministrator));
        OnPropertyChanged(nameof(IsRoleDeveloper));

        // Cập nhật luôn cờ hiển thị tab theo quyền mới.
        RefreshPermissionFlags();
        RefreshPlcCounters();
        RefreshPrinterRemotePresentation();
    }

    /// <summary>
    /// Xử lý khi phiên đăng nhập thay đổi (đăng nhập / đăng xuất).
    /// </summary>
    private void OnSessionChanged(object? sender, EventArgs e)
    {
        // Event có thể bắn từ luồng khác -> đưa về luồng UI.
        Dispatcher.UIThread.Post(RefreshCurrentUser);
    }

    /// <summary>Trạng thái license: "Hợp lệ" / "Không hợp lệ" / "Sắp hết hạn".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLicenseValid))]
    [NotifyPropertyChangedFor(nameof(IsLicenseRunning))]
    [NotifyPropertyChangedFor(nameof(IsLicenseWarning))]
    [NotifyPropertyChangedFor(nameof(IsLicenseFault))]
    [NotifyPropertyChangedFor(nameof(AppStateDetail))]
    public partial string LicenseStatusText { get; set; } = "Không hợp lệ";

    /// <summary>True khi license hợp lệ (kể cả sắp hết hạn).</summary>
    public bool IsLicenseValid => LicenseStatusText is "Hợp lệ" or "Sắp hết hạn";

    /// <summary>Class style cho badge license.</summary>
    public string LicenseBadgeClass => LicenseStatusText switch
    {
        "Hợp lệ" => "running",
        "Sắp hết hạn" => "warning",
        _ => "fault",
    };

    /// <summary>true khi license hợp lệ và còn hạn (badge xanh).</summary>
    public bool IsLicenseRunning => LicenseStatusText == "Hợp lệ";

    /// <summary>true khi license sắp hết hạn (badge vàng).</summary>
    public bool IsLicenseWarning => LicenseStatusText == "Sắp hết hạn";

    /// <summary>true khi license không hợp lệ (badge đỏ).</summary>
    public bool IsLicenseFault => LicenseStatusText == "Không hợp lệ";

    /// <summary>Tên khách hàng trong license.</summary>
    [ObservableProperty]
    public partial string LicenseCustomerText { get; set; } = "—";

    /// <summary>Ngày hết hạn license.</summary>
    [ObservableProperty]
    public partial string LicenseExpiryText { get; set; } = "—";

    /// <summary>Quyền module được cấp theo license.</summary>
    [ObservableProperty]
    public partial string LicenseModulesText { get; set; } = "—";

    /// <summary>Số ngày còn lại.</summary>
    [ObservableProperty]
    public partial string LicenseDaysLeftText { get; set; } = "—";

    /// <summary>Thông báo lỗi license (nếu có).</summary>
    [ObservableProperty]
    public partial string LicenseMessageText { get; set; } = string.Empty;

    /// <summary>Mã máy để gửi cho nhà cung cấp cấp license.</summary>
    [ObservableProperty]
    public partial string HwidText { get; set; } = "—";

    /// <summary>
    /// Nhãn nút sao chép mã máy — tạm đổi sang "Đã sao chép" vài giây
    /// để người dùng biết lệnh copy đã thành công.
    /// </summary>
    [ObservableProperty]
    public partial string CopyHwidButtonText { get; set; } = "Sao chép";

    /// <summary>Chống bấm nhiều lần trong lúc đang sao chép.</summary>
    private bool _hwidCopyBusy;

    /// <summary>
    /// Tắt ứng dụng: đóng cửa sổ chính (hoặc cả ứng dụng nếu không có cửa sổ).
    /// </summary>
    [RelayCommand]
    private void ShutdownApp()
    {
        var window = _window;
        if (window is not null)
        {
            window.Close();
            return;
        }

        // Dự phòng: không có cửa sổ tham chiếu -> yêu cầu cả ứng dụng dừng.
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    /// <summary>
    /// Mở hộp thoại quản lý license.
    /// </summary>
    [RelayCommand]
    private async Task ShowLicenseWindow()
    {
        var owner = _window;

        // Owner phải đã hiển thị mới mở được dialog. Nếu cửa sổ chính chưa
        // sẵn sàng (ví dụ gọi từ trình xem trước trong IDE) thì bỏ qua.
        if (owner is null || !owner.IsVisible)
            return;

        var dialog = new LicenseWindow
        {
            DataContext = this,
        };

        try
        {
            // ShowDialog là hàm của DIALOG, tham số là cửa sổ cha.
            // Gọi owner.ShowDialog(dialog) sẽ sai chiều và làm app crash.
            await dialog.ShowDialog(owner);

            _actionLog.Log("License.Open", "License", "Mo hop thoai quan ly license", UserActionResults.Success);
        }
        catch (InvalidOperationException ex)
        {
            // Owner có thể vừa đóng trong lúc đang mở -> không làm crash app.
            LicenseMessageText = "Không mở được hộp thoại license: " + ex.Message;

            _actionLog.Log(
                "License.Open",
                "License",
                $"Loi khi mo hop thoai: {ex.Message}",
                UserActionResults.Failed);
        }
    }

    /// <summary>
    /// Mở hộp thoại chọn file license, sau đó nhập vào thư mục ứng dụng.
    /// </summary>
    [RelayCommand]
    private async Task ImportLicenseAsync()
    {
        var storage = _window?.StorageProvider;
        if (storage is null || !storage.CanOpen)
            return;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Chọn file license.lic",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("License (*.lic)")
            {
                Patterns = ["*.lic"],
            }],
        });

        if (files.Count == 0)
        {
            _actionLog.Log("License.Import", "License", "Nguoi dung huy chon file", UserActionResults.Cancelled);
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var source = files[0].TryGetLocalPath();
            if (source is null)
            {
                IsLicenseImportError = true;
                LicenseImportMessage = "Không đọc được đường dẫn file đã chọn.";
                _actionLog.Log(
                    "License.Import",
                    "License",
                    "Khong doc duoc duong dan file da chon",
                    UserActionResults.Failed);
                return;
            }

            var result = _license.Import(source);
            ShowLicenseImportResult(result);

            _actionLog.Log(
                "License.Import",
                "License",
                $"Nhap file {Path.GetFileName(source)}",
                result.Ok ? UserActionResults.Success : UserActionResults.Failed);
        });
    }

    /// <summary>
    /// Hủy license: xoá file license khỏi thư mục ứng dụng.
    /// </summary>
    [RelayCommand]
    private void RevokeLicense()
    {
        LicenseImportMessage = string.Empty;
        _license.Revoke();
        RefreshLicenseInfo();

        _actionLog.Log("License.Revoke", "License", "Huy license hien tai", UserActionResults.Success);
    }

    /// <summary>
    /// Sao chép mã máy (HWID) vào clipboard — tiện khi gửi cho nhà cung cấp
    /// cấp file license.lic thay vì gõ tay.
    /// </summary>
    [RelayCommand]
    private async Task CopyHwidAsync()
    {
        var hwid = HwidText.Trim();
        if (_hwidCopyBusy || hwid.Length == 0 || hwid == "—")
            return;

        var clipboard = _window?.Clipboard;
        if (clipboard is null)
            return;

        _hwidCopyBusy = true;
        try
        {
            await clipboard.SetTextAsync(hwid);

            CopyHwidButtonText = "Đã sao chép";
            _actionLog.Log("License.CopyHwid", "License", "Sao chep ma may HWID", UserActionResults.Success);

            await Task.Delay(2000);
            CopyHwidButtonText = "Sao chép";
        }
        catch (Exception ex)
        {
            LicenseMessageText = "Không sao chép được mã máy: " + ex.Message;
            _actionLog.Log(
                "License.CopyHwid",
                "License",
                $"Loi sao chep HWID: {ex.Message}",
                UserActionResults.Failed);
        }
        finally
        {
            _hwidCopyBusy = false;
        }
    }

    /// <summary>
    /// Bắt đầu: nối kênh kết quả và bật timer poll trạng thái.
    /// Gọi từ <c>MainWindow.OnOpened</c>.
    /// </summary>
    public void Start(Window? window = null)
    {
        _window = window;
        Internet.Start();
        _configEditor.ConfirmConnectionChangesAsync = async message =>
        {
            if (_window is null || !_window.IsVisible || _disposed) return false;
            return await new ConnectionConfigurationConfirmWindow(message).ShowDialog<bool>(_window);
        };

        // Trang Lịch sử cần cửa sổ chính để mở hộp thoại lưu file xuất.
        if (window is not null)
        {
            _historyView.Attach(window);

            // Trang Tài khoản cần cửa sổ chính để mở hộp thoại tạo/sửa.
            _accountsView.Attach(window);

            // Trang Chỉnh PLC cần cửa sổ chính để mở hộp thoại thêm/sửa tham số.
            _plcSettingsView.Attach(window);
        }

        // Đăng nhập lại sau khi đăng xuất -> subscribe lại sự kiện phiên.
        _session.Changed -= OnSessionChanged;
        _session.Changed += OnSessionChanged;

        // Cập nhật lại thông tin người dùng + cờ quyền hiển thị tab.
        RefreshCurrentUser();

        // Nạp danh sách PO ngay từ lúc mở app: tab mặc định là "Thông tin",
        // trong khi trước đây chỉ có ShowProductionOrdersTab() gọi Load().
        // Load() có guard Orders.Count == 0 nên gọi lại sau đăng nhập không đọc DB thừa.
        ProductionOrders.Load();
        ResumeScannerTab();

        if (_pollTimer != null) return;

        UpdateClock();
        RefreshAppState();
        RefreshLicenseInfo();

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _pollTimer.Tick += (_, _) =>
        {
            UpdateClock();
            RefreshAppState();
            RefreshPrinterRemotePresentation();
        };
        _pollTimer.Start();

        // Đọc kênh kết quả ở nền, dispatch sang luồng UI khi có bản ghi.
        // Chỉ tạo 1 task consumer cho cả đời app: sau khi đăng xuất, Start()
        // được gọi lại nhưng consumer cũ vẫn đang chạy -> không tạo thêm.
        _feedTask ??= Task.Run(() => ConsumeFeedAsync(_cts.Token));
    }

    private async Task ConsumeFeedAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var record in _feed.ReadAllAsync(ct))
            {
                // Chuyển sang luồng UI trước khi chạm vào ObservableCollection.
                await Dispatcher.UIThread.InvokeAsync(() => AddScan(record));
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown bình thường.
        }
        catch (Exception ex)
        {
            // KHÔNG để consumer chết: nếu task này kết thúc thì không ai đọc
            // ScanFeed nữa -> hàng đợi kết quả phình to theo thời gian
            // (rò bộ nhớ không kiểm soát). Vì vậy bắt mọi exception, log lại
            // và tiếp tục vòng lặp.
            _logger.LogError(ex, "Lỗi trong luồng đọc kênh kết quả quét mã.");
        }
    }

    private void OnDeviceConfigurationApplied(object? sender, EventArgs e)
    {
        _plcSettingsView.RefreshCameraConfiguration();
        RefreshAppState();
    }

    private void OnRuntimeConfigurationApplied(object? sender, EventArgs e) => ApplyRuntimeWebConfiguration();

    private void OnHistoryViewPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or nameof(HistoryViewModel.IsHistoryEnabled))
        {
            OnPropertyChanged(nameof(CanViewHistory));
            OnPropertyChanged(nameof(IsHistoryVisible));
        }
    }

    private void ApplyRuntimeWebConfiguration()
    {
        var options = _webOptions.Value;
        var url = string.IsNullOrWhiteSpace(options.Url) || !Uri.TryCreate(options.Url, UriKind.Absolute, out _)
            ? DefaultWebUrl
            : options.Url.Trim();
        var urlChanged = !string.Equals(WebUrl, url, StringComparison.Ordinal);
        var enabledChanged = IsWebEnabled != options.Enabled;
        WebUrl = url;
        IsWebEnabled = options.Enabled;
        if (urlChanged) OnPropertyChanged(nameof(WebUrl));
        if (enabledChanged)
        {
            OnPropertyChanged(nameof(IsWebEnabled));
            OnPropertyChanged(nameof(IsWebDisabled));
        }

        if (!IsWebEnabled)
        {
            _webRequested = false;
            WebSource = new Uri("about:blank");
            IsWebLoading = false;
            HasWebError = false;
            WebStatusText = "Tính năng web đang bị tắt trong tab Cấu hình.";
            return;
        }

        if ((_webRequested && urlChanged)
            || (!_webRequested && CurrentSection == AppSection.Production))
        {
            _webRequested = true;
            IsWebLoading = true;
            HasWebError = false;
            WebStatusText = "Đang tải...";
            WebSource = new Uri(WebUrl);
        }
    }

    /// <summary>
    /// Đọc trạng thái hiện tại từ <see cref="AppStateManager"/> và cập nhật UI.
    /// </summary>
    private void RefreshAppState()
    {
        var state = GlobalVariables.CurrentAppState;
        var text = state switch
        {
            e_AppState.Ready => "Sẵn sàng",
            e_AppState.Stopped => "Đã dừng",
            e_AppState.Error => "Lỗi",
            _ => "Đang khởi động",
        };

        if (_productionOrders.IsHalted) text = "Đã dừng";

        if (AppStateText != text)
            AppStateText = text;

        var ready = state == e_AppState.Ready && !_productionOrders.IsHalted;
        if (IsReady != ready)
            IsReady = ready;

        var camera = GlobalVariables.CameraStatus switch
        {
            CameraStatus.Connected => "Đã kết nối",
            CameraStatus.Reconnecting => "Đang kết nối lại",
            CameraStatus.Error => "Lỗi camera",
            _ => "Chưa kết nối",
        };
        if (CameraStatusText != camera)
            CameraStatusText = camera;

        var plc = GlobalVariables.PLCStatus switch
        {
            PLCStatus.Connected => "Đã kết nối",
            PLCStatus.Reconnecting => "Đang kết nối lại",
            _ => "Chưa kết nối",
        };
        if (PlcStatusText != plc)
            PlcStatusText = plc;

        RefreshPlcCounters();
    }

    /// <summary>Cập nhật thông tin license hiển thị trên UI.</summary>
    private void RefreshLicenseInfo()
    {
        var check = _license.Current;
        Print.RefreshLicense();
        RefreshPrinterRemotePresentation();

        HwidText = _license.Hwid;

        if (check.Ok && check.Payload is not null)
        {
            LicenseStatusText = check.DaysLeft <= 30 ? "Sắp hết hạn" : "Hợp lệ";
            LicenseCustomerText = string.IsNullOrWhiteSpace(check.Payload.Customer)
                ? "—"
                : check.Payload.Customer;
            LicenseExpiryText = check.Payload.ExpiresUtc.ToLocalTime().ToString("dd/MM/yyyy", ViCulture);
            LicenseModulesText = LicenseEntitlements.HasFeature(check, LicenseFeatures.Printer)
                ? "Máy in + gói bán kèm"
                : "Không có quyền máy in";
            LicenseDaysLeftText = $"còn {check.DaysLeft} ngày";
            LicenseMessageText = string.Empty;
        }
        else
        {
            LicenseStatusText = "Không hợp lệ";
            LicenseCustomerText = "—";
            LicenseExpiryText = "—";
            LicenseModulesText = "—";
            LicenseDaysLeftText = "—";
            LicenseMessageText = check.Message;
        }
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText = now.ToString("HH:mm:ss", ViCulture);
        DateText = now.ToString("dddd, dd/MM/yyyy", ViCulture);
    }

    /// <summary>
    /// Dọn tài nguyên (timer, kênh dữ liệu, cancellation token).
    ///
    /// Hàm này có thể được gọi 2 lần: một lần từ
    /// <c>MainWindow.OnClosed</c>, một lần từ DI scope khi host dispose.
    /// Vì vậy phải idempotent — nếu không sẽ ném
    /// <see cref="ObjectDisposedException"/> khi <c>_cts.Cancel()</c> chạy
    /// trên token source đã dispose.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        RefreshPrinterRemotePresentation();
        Print.Dispose();
        ManualActivation.Dispose();
        _historyView.Dispose();
        _codeLookupView.Dispose();
        Internet.Dispose();
        _configEditor.DeviceConfigurationApplied -= OnDeviceConfigurationApplied;
        _configEditor.RuntimeConfigurationApplied -= OnRuntimeConfigurationApplied;
        _historyView.PropertyChanged -= OnHistoryViewPropertyChanged;
        _configEditor.ConfirmConnectionChangesAsync = null;
        _configEditor.SaveCommand.Cancel();

        // Ngừng theo dõi phiên đăng nhập (tránh giữ tham chiếu tới VM).
        _session.Changed -= OnSessionChanged;

        _pollTimer?.Stop();
        _pollTimer = null;

        // Dung timer an overlay dang nhap.
        DisposeLoginOverlay();

        // Tắt timer của tab Dev (state + tail log).
        _devView.Dispose();

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Đã dispose rồi — bỏ qua.
        }

        _feed.Complete();

        try
        {
            _cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Đã dispose rồi — bỏ qua.
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Dừng hoạt động tạm thời (khi đăng xuất) nhưng giữ lại VM để dùng lại
    /// được khi đăng nhập lại.
    ///
    /// Khác với <see cref="Dispose"/>: không huỷ <see cref="CancellationTokenSource"/>
    /// và không hoàn tất feed — nên có thể gọi <see cref="Start"/> lại.
    /// </summary>
    public void Stop()
    {
        _pollTimer?.Stop();
        _pollTimer = null;

        // Tắt timer của tab Dev (đăng nhập lại sẽ bật lại khi mở tab).
        _devView.Deactivate();
        ManualActivation.Deactivate();
        _codeLookupView.Deactivate();

        // Ngừng theo dõi phiên (đăng nhập lại sẽ subscribe lại trong Start).
        _session.Changed -= OnSessionChanged;
    }
}
