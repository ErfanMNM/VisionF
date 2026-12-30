using ClassLibraryMT.Auth;
using ClassLibraryMT.Checkee;
using ClassLibraryMT.Communications.CodeReaderProtocol;
using ClassLibraryMT.Communications.Plc;
using ClassLibraryMT.Configuration;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Licensing;
using ClassLibraryMT.Plc;
using ClassLibraryMT.Po;
using ClassLibraryMT.PoServer;
using ClassLibraryMT.Print;
using ClassLibraryMT.MultiConnect;
using ClassLibraryMT.Scans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TanTienQR.ViewModels;

namespace TanTienQR.Services;

/// <summary>
/// Đăng ký toàn bộ dịch vụ của TanTienQR vào DI container.
///
/// KHÔNG đăng ký Checkee middleware API từ trước; từ phiên bản này đã có
/// luồng gửi mã kích hoạt lên Checkee (xem <c>CheckeeSendWorker</c>).
/// </summary>
public static class TanTienAppServices
{
    public const string CameraSectionName = "Camera";
    public const string PlcSectionName = "Plc";
    public const string WebSectionName = "Web";

    public static IServiceCollection AddTanTienServices(
        this IServiceCollection services, IConfiguration configuration)
    {
        // ---- Log SQLite (log kỹ thuật + thao tác người dùng) ----
        // Đăng ký TRƯỚC các worker để mọi ILogger<T> của worker đều được
        // ghi xuống SQLite ngay từ đầu.
        services.AddSqliteLogging(configuration);

        // ---- Lưu bản ghi quét mã từ camera vào SQLite ----
        // Đăng ký TRƯỚC CameraSignalWorker để IScanRecordWriter có mặt khi
        // worker được khởi tạo (worker này ghi mọi mã camera vào DB).
        services.AddScanStore(configuration);

        // ---- Xác thực & phân quyền (tài khoản, phiên đăng nhập) ----
        // Đăng ký SAU AddSqliteLogging vì AddAuth cần implement IUserContext
        // (interface của lib Logging) để nhật ký thao tác có tên người dùng.
        services.AddAuth(configuration);

        // ---- Quản lý tham số PLC & recipe (tab "Chỉnh PLC") ----
        services.AddPlcSettings(configuration);
        services.AddSingleton<IPlcMemoryClientFactory, RuntimePlcMemoryClientFactory>();

        // ---- Quản lý Production Order (PO) ----
        // Đăng ký TRƯỚC CameraSignalWorker vì worker này cần
        // ProductionOrderService để gate mã quét theo PO đang chạy.
        services.AddProductionOrders(configuration);
        services.AddPrinting(configuration);
        services.AddPrinterRemote(configuration);
        services.AddSingleton<IPrintLicenseGate, PrinterLicenseGate>();
        services.AddSingleton<PrinterMonitorService>();
        services.AddHostedService(sp => sp.GetRequiredService<PrinterMonitorService>());
        services.AddSingleton<ScanIntakeGate>();

        // Cầu nối: cho luồng PO đọc lịch sử quét mã (chống trùng lịch sử
        // toàn cục). Đăng ký sau AddProductionOrders vì ProductionOrderService
        // phụ thuộc IPoScanHistoryReader này.
        services.AddSingleton<IPoScanHistoryReader, PoScanHistoryReader>();

        // ---- Checkee Middleware API: gửi mã kích hoạt định kỳ ----
        // Đăng ký sau AddScanStore vì worker gửi mã đọc trạng thái gửi trong
        // cùng bảng ScanRecords (logs/scans.db).
        services.AddCheckee(configuration);
        services.AddOptions<CheckeeOutboundOptions>().Configure(o =>
            o.AuditLogPath = ConfigReader.GetString(configuration, "Checkee:AuditLogPath", o.AuditLogPath));

        services.AddOptions<ManualActivationOptions>().Configure(o =>
        {
            const string section = "ManualActivation";
            o.QueueCapacity = ConfigReader.GetInt(configuration, $"{section}:QueueCapacity", o.QueueCapacity);
            o.HistoryPath = ConfigReader.GetString(configuration, $"{section}:HistoryPath", o.HistoryPath);
            o.HttpPrefix = ConfigReader.GetString(configuration, $"{section}:HttpPrefix", o.HttpPrefix);
            o.PublicBaseUrl = ConfigReader.GetString(configuration, $"{section}:PublicBaseUrl", o.PublicBaseUrl);
            o.MaxCodeLength = ConfigReader.GetInt(configuration, $"{section}:MaxCodeLength", o.MaxCodeLength);
            o.MaxBodyBytes = ConfigReader.GetInt(configuration, $"{section}:MaxBodyBytes", o.MaxBodyBytes);
            o.MaxConcurrentRequests = ConfigReader.GetInt(configuration, $"{section}:MaxConcurrentRequests", o.MaxConcurrentRequests);
            o.RequestTimeoutSeconds = ConfigReader.GetInt(configuration, $"{section}:RequestTimeoutSeconds", o.RequestTimeoutSeconds);
        });
        services.AddSingleton<ManualActivationHistoryStore>();
        services.AddSingleton<ManualActivationService>();

        // ---- HTTP server nhận PO từ MES (POST /api/po) ----
        // Đăng ký SAU AddProductionOrders vì PoHttpServer dùng chung PoStore
        // (cùng thư mục DB với luồng cào PO) để PO nhận về hiện luôn trong
        // danh sách "Truy xuất Sản xuất (Local)".
        services.AddPoServer(configuration);

        // ---- MultiConnect: Serial/TCP client/UDP sang TCP server ----
        // Mặc định tắt. Khi bật, mỗi kênh mở một TCP server riêng để app (hoặc
        // thiết bị khác) có thể trỏ Camera:Ip/Port tới mà không đổi code app.
        services.AddMultiConnect(configuration);

        // ---- Camera: bind cấu hình thủ công (tương thích Native AOT) ----
        services.AddOptions<CameraOptions>()
            .Configure<IConfiguration>((o, cfg) =>
            {
                o.Ip = ConfigReader.GetString(cfg, $"{CameraSectionName}:Ip", o.Ip);
                o.Port = ConfigReader.GetInt(cfg, $"{CameraSectionName}:Port", o.Port);
            })
            .Validate(o => !string.IsNullOrWhiteSpace(o.Ip), "Camera:Ip không được để trống.")
            .Validate(o => o.Port is > 0 and <= 65535, "Camera:Port phải từ 1 đến 65535.")
            .ValidateOnStart();

        // Reader: singleton, dùng chung một kết nối socket.
        services.AddSingleton(sp =>
        {
            var cam = sp.GetRequiredService<IOptions<CameraOptions>>().Value;
            return new Reader(cam.Ip, cam.Port);
        });

        // ---- PLC Omron: options + client singleton + writer ----
        services.AddOptions<PlcOptions>()
            .Configure<IConfiguration>((o, cfg) =>
            {
                o.Ip = ConfigReader.GetString(cfg, $"{PlcSectionName}:Ip", o.Ip);
                o.Enabled = ConfigReader.GetBool(cfg, $"{PlcSectionName}:Enabled", o.Enabled);
                o.Port = ConfigReader.GetInt(cfg, $"{PlcSectionName}:Port", o.Port);
                o.RemoteNode = (byte)ConfigReader.GetInt(cfg, $"{PlcSectionName}:RemoteNode", o.RemoteNode);
                o.LocalNode = (byte)ConfigReader.GetInt(cfg, $"{PlcSectionName}:LocalNode", o.LocalNode);
                o.TimeoutMs = ConfigReader.GetInt(cfg, $"{PlcSectionName}:TimeoutMs", o.TimeoutMs);
                o.Retries = ConfigReader.GetInt(cfg, $"{PlcSectionName}:Retries", o.Retries);
                o.ResultAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:ResultAddress", o.ResultAddress);
                o.ReadyAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:ReadyAddress", o.ReadyAddress);
                o.RefreshIntervalMs = ConfigReader.GetInt(cfg, $"{PlcSectionName}:RefreshIntervalMs", o.RefreshIntervalMs);
                o.CounterAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:CounterAddress", o.CounterAddress);
                o.ResetCounterAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:ResetCounterAddress", o.ResetCounterAddress);
                o.TotalCounterAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:TotalCounterAddress", o.TotalCounterAddress);
                o.PassCounterAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:PassCounterAddress", o.PassCounterAddress);
                o.FailCounterAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:FailCounterAddress", o.FailCounterAddress);
                o.TimeoutCounterAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:TimeoutCounterAddress", o.TimeoutCounterAddress);
                o.FailIncludesTimeout = ConfigReader.GetBool(cfg, $"{PlcSectionName}:FailIncludesTimeout", o.FailIncludesTimeout);
                o.CounterDisplaySource = ConfigReader.GetString(cfg, $"{PlcSectionName}:CounterDisplaySource", o.CounterDisplaySource).Trim();
                o.ClearErrorAddress = ConfigReader.GetString(cfg, $"{PlcSectionName}:ClearErrorAddress", o.ClearErrorAddress);
            })
            .Validate(o => !string.IsNullOrWhiteSpace(o.Ip), "Plc:Ip không được để trống.")
            .Validate(o => o.Port is > 0 and <= 65535, "Plc:Port phải từ 1 đến 65535.")
            .Validate(o => o.TimeoutMs > 0, "Plc:TimeoutMs phải lớn hơn 0.")
            .Validate(o => o.Retries >= 0, "Plc:Retries không được âm.")
            .Validate(o => o.RefreshIntervalMs > 0, "Plc:RefreshIntervalMs phải lớn hơn 0.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ResultAddress), "Plc:ResultAddress không được để trống.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.ReadyAddress), "Plc:ReadyAddress không được để trống.")
            .Validate(o => ConfigValidation.IsValidPlcWordAddress(o.CounterAddress, 10), "Plc:CounterAddress phải chứa đủ khối 5 Int32.")
            .Validate(o => string.IsNullOrWhiteSpace(o.ResetCounterAddress) || ConfigValidation.IsValidPlcWordAddress(o.ResetCounterAddress), "Plc:ResetCounterAddress phải là word D hợp lệ.")
            .Validate(o => new[] { o.TotalCounterAddress, o.PassCounterAddress, o.FailCounterAddress,
                o.TimeoutCounterAddress }.All(address => string.IsNullOrWhiteSpace(address)
                    || ConfigValidation.IsValidPlcWordAddress(address, 2)), "Địa chỉ bộ đếm PLC riêng phải đủ hai word D.")
            .Validate(o => string.IsNullOrWhiteSpace(o.ClearErrorAddress) || ConfigValidation.IsValidPlcWordAddress(o.ClearErrorAddress), "Plc:ClearErrorAddress phải là word D hợp lệ.")
            .Validate(o => o.CounterDisplaySource is "PLC" or "App", "Plc:CounterDisplaySource phải là PLC hoặc App.")
            .ValidateOnStart();

        // OmronPlc: singleton, dùng chung một kết nối UDP cho cả ghi kết quả
        // (D12) và heartbeat (D16).
        services.AddSingleton(sp =>
        {
            var opt = sp.GetRequiredService<IOptions<PlcOptions>>().Value;
            return new OmronPlc(
                opt.Ip,
                opt.Port,
                opt.RemoteNode,
                opt.LocalNode,
                opt.TimeoutMs,
                opt.Retries,
                opt.Enabled);
        });

        // PlcWriter: serialize các lệnh ghi vì OmronPlc không thread-safe.
        services.AddSingleton<PlcWriter>();

        // ---- Kênh kết quả quét mã (worker -> UI) ----
        services.AddSingleton<ScanFeed>();

        // ---- Máy quét cầm tay (handheld) ----
        // COM/TCP chỉ kết nối trong vòng đời tab Tra cứu hoặc Thêm mã.
        services.AddOptions<HandheldOptions>()
            .Configure<IConfiguration>((o, cfg) =>
            {
                o.Enabled = ConfigReader.GetBool(cfg, $"{HandheldOptions.SectionName}:Enabled", o.Enabled);
                o.TcpHost = ConfigReader.GetString(cfg, $"{HandheldOptions.SectionName}:TcpHost", o.TcpHost);
                o.TcpPort = ConfigReader.GetInt(cfg, $"{HandheldOptions.SectionName}:TcpPort", o.TcpPort);
                o.ComPort = ConfigReader.GetString(cfg, $"{HandheldOptions.SectionName}:ComPort", o.ComPort);
                o.BaudRate = ConfigReader.GetInt(cfg, $"{HandheldOptions.SectionName}:BaudRate", o.BaudRate);

                var mode = ConfigReader.GetString(cfg, $"{HandheldOptions.SectionName}:Mode", "Serial");
                o.Mode = mode.ToUpperInvariant() switch
                {
                    "TCPSERVER" => HandheldMode.TcpServer,
                    "TCPCLIENT" => HandheldMode.TcpClient,
                    _ => HandheldMode.Serial,
                };
            })
            .Validate(o => !string.IsNullOrWhiteSpace(o.TcpHost), "Scanner:TcpHost không được để trống.")
            .Validate(o => o.TcpPort is > 0 and <= 65535, "Scanner:TcpPort phải từ 1 đến 65535.")
            .Validate(o => o.BaudRate > 0, "Scanner:BaudRate phải lớn hơn 0.")
            .ValidateOnStart();

        services.AddSingleton<HandheldScannerService>();

        // ---- Web Checkee nhúng (tab Sản xuất) ----
        services.AddOptions<WebOptions>()
            .Configure<IConfiguration>((o, cfg) =>
            {
                o.Url = ConfigReader.GetString(cfg, $"{WebSectionName}:Url", o.Url);
                o.Enabled = ConfigReader.GetBool(cfg, $"{WebSectionName}:Enabled", o.Enabled);
            })
            .Validate(o => !string.IsNullOrWhiteSpace(o.Url), "Web:Url không được để trống.")
            .ValidateOnStart();

        // ---- Quản lý license ----
        services.AddSingleton<LicenseManager>();
        services.AddOptions<LicensePortalOptions>()
            .Configure<IConfiguration>((o, cfg) => o.BaseUrl = cfg["LicensePortal:BaseUrl"]?.Trim() ?? "");
        services.AddHttpClient<LicensePortalClient>(http => http.Timeout = TimeSpan.FromSeconds(30))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers(); // Link tải có thể chứa token trong đường dẫn hoặc query.
        services.AddHttpClient(nameof(UpdateClient), http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddSingleton<UpdateClient>();

        // ---- Đọc/ghi file cấu hình (tab Cấu hình) ----
        // Base path của file cấu hình lấy từ chính nguồn cấu hình đang chạy
        // (IConfiguration) để đọc/ghi LUÔN cùng file mà app nạp lúc khởi động.
        // Mặc định (app thật) là thư mục ứng dụng; công cụ kiểm thử headless
        // có thể trỏ sang thư mục sandbox qua "Config:BasePath".
        services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<ConfigStore>>();
            var basePath = configuration["Config:BasePath"];
            return new ConfigStore(
                logger,
                string.IsNullOrWhiteSpace(basePath) ? AppContext.BaseDirectory : basePath);
        });
        services.AddSingleton<RuntimeConfigOptions>();
        services.AddSingleton<ConfigEditorViewModel>();
        services.AddSingleton<IDeviceConfigurationApplier, DeviceConfigurationApplier>();

        // One application persistence worker owns scan batching and PO outbox replay.
        // Replace the library's lazy legacy writer before any consumer resolves it.
        services.RemoveAll<IScanRecordWriter>();
        services.AddSingleton<ScanPersistenceWorker>();
        services.AddSingleton<IScanRecordWriter>(sp => sp.GetRequiredService<ScanPersistenceWorker>());
        services.AddHostedService(sp => sp.GetRequiredService<ScanPersistenceWorker>());

        // ---- Worker chạy nền ----
        services.AddSingleton<CameraSignalWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<CameraSignalWorker>());

        // PDA intake remains available independently of desktop tab visibility.
        services.AddSingleton<ManualActivationHttpServer>();
        services.AddHostedService(sp => sp.GetRequiredService<ManualActivationHttpServer>());

        // Heartbeat PLC: ghi trạng thái Ready xuống D16 mỗi chu kỳ.
        services.AddHostedService<PlcHeartbeatService>();

        // Worker gửi mã đã quét lên Checkee định kỳ (Checkee:SendIntervalMs).
        // Đăng ký singleton + hosted service để UI đọc được trạng thái worker.
        services.AddSingleton<CheckeeSendWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<CheckeeSendWorker>());

        // Worker bật HTTP server nhận PO từ MES (PoServer:Enabled / Port).
        // Đăng ký singleton + hosted service để UI đọc được trạng thái listener.
        services.AddSingleton<PoServerWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<PoServerWorker>());

        // ---- Bộ đếm runtime (tab Dev) ----
        // Singleton: gom số liệu từ nhiều service, dùng Interlocked.
        services.AddSingleton<RuntimeCounters>();

        // ---- Danh sách service DI (tab Dev) ----
        // Đăng ký bằng factory nên danh sách được chụp LÚC container build
        // (sau khi mọi service đã đăng ký) -> không bỏ sót service nào.
        services.AddSingleton(sp => new DevServiceRegistry(services.ToList()));

        // ---- ViewModel ----
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<AccountsViewModel>();
        services.AddSingleton<PlcSettingsViewModel>();
        services.AddSingleton<DevViewModel>();
        services.AddSingleton<CodeLookupViewModel>();
        services.AddSingleton<ManualActivationViewModel>();
        services.AddSingleton<ProductionInfoViewModel>();
        services.AddSingleton<ProductionOrdersViewModel>();
        services.AddSingleton<PrintViewModel>();
        services.AddSingleton<MultiConnectViewModel>();
        services.AddSingleton<IUbuntuNetworkService, UbuntuNetworkService>();
        services.AddSingleton<UbuntuNetworkViewModel>();
        services.AddSingleton<InternetStatusViewModel>(_ =>
        {
            var enabled = ConfigReader.GetBool(configuration, "InternetStatus:Enabled", true);
            return new InternetStatusViewModel(new InternetConnectionMonitor(enabled: enabled));
        });

        // ---- Bàn phím ảo cho máy cảm ứng ----
        // VM bàn phím là singleton để mọi cửa sổ dùng chung một trạng thái
        // (chỉ một ô nhập được focus tại một thời điểm).
        services.AddSingleton<VirtualKeyboardViewModel>();
        services.AddSingleton<KeyboardService>();

// LoginViewModel: Singleton vì overlay đăng nhập nằm trong MainWindow và
// được dùng lại qua nhiều lần đăng nhập / đăng xuất. Trạng thái form
// được Reset() khi đăng xuất -> mỗi lần đăng nhập vẫn có form sạch.
services.AddSingleton<LoginViewModel>();

        return services;
    }
}
