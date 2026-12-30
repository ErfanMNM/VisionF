using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using ClassLibraryMT.Checkee;
using ClassLibraryMT.Auth;
using ClassLibraryMT.Licensing;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Scans;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TanTienQR;
using TanTienQR.Services;
using TanTienQR.ViewModels;
using TanTienQR.Views;

// ===================================================================
// KIEM THU UI OFF-SCREEN cho trang Cấu hình.
//
// Chạy: dotnet run --project tools\ConfigUiTests
//
// Dùng Avalonia.Headless + Skia: KHÔNG mở cửa sổ thật, KHÔNG chụp màn
// hình desktop, KHÔNG ảnh hưởng phiên làm việc của người dùng.
//
// Kiểm tra:
//   [1] Form nạp đủ các thông số camera / PLC / scanner / PO / web
//   [2] Sửa 1 ô -> badge "Chưa lưu" hiện, nút Lưu được bật
//   [3] Hoàn tác -> badge tắt
//   [4] Camera / PLC xác nhận rồi áp dụng nóng; huỷ giữ nguyên file và runtime
//   [5] Các mục khác vẫn chờ restart; nhiều lần lưu không xoá mất banner
//   [6] Lưu giá trị không đổi -> KHÔNG yêu cầu restart
//   [7] Validation: IP sai -> không lưu được, hiện thông báo lỗi
//   [8] File appsettings.json trong sandbox được ghi đúng
// ===================================================================

int passed = 0, failed = 0;

void Check(string label, bool ok, string detail = "")
{
    if (ok)
    {
        passed++;
        Console.WriteLine($"  [OK]   {label}");
    }
    else
    {
        failed++;
        Console.WriteLine($"  [FAIL] {label}" + (detail.Length > 0 ? $" -- {detail}" : ""));
    }
}

Console.WriteLine("========================================");
Console.WriteLine("  KIEM THU UI OFF-SCREEN - TRANG CAU HINH");
Console.WriteLine("========================================");

// ---------------------------------------------------------------
// [0] Chu bi moi (headless, Skia -> bitmap, khong cua so that)
// ---------------------------------------------------------------
AppBuilder.Configure<App>()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .UseSkia()
    .WithInterFont()
    .SetupWithoutStarting();

Console.WriteLine("[Harness] Avalonia headless (Skia) khoi dong.");

var confirmationOutputIndex = Array.IndexOf(args, "--confirmation-artifacts");
var confirmationOutput = confirmationOutputIndex >= 0 && confirmationOutputIndex + 1 < args.Length
    ? Path.GetFullPath(args[confirmationOutputIndex + 1])
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/connection-confirmation"));
ConnectionConfirmationChecks.Run(Check, confirmationOutput);
if (args.Contains("--confirmation-only"))
{
    Console.WriteLine($"KẾT QUẢ HỘP THOẠI: {passed} pass / {failed} fail");
    return failed == 0 ? 0 : 1;
}

// ---------------------------------------------------------------
// Sandbox rieng cho test: config goc + thu muc ghi rieng
// ---------------------------------------------------------------
var root = Path.Combine(AppContext.BaseDirectory, "config-ui-test");
var configPath = Path.Combine(root, "appsettings.json");
if (Directory.Exists(root))
{
    Directory.Delete(root, true);
}

Directory.CreateDirectory(root);
var logs = Path.Combine(root, "logs");
Directory.CreateDirectory(logs);
Directory.CreateDirectory(Path.Combine(logs, "po"));

File.WriteAllText(Path.Combine(root, "appsettings.json"), """
{
  "Camera": { "Ip": "127.0.0.1", "Port": 9000 },
  "Plc": { "Ip": "127.0.0.1", "Port": 9600, "RemoteNode": 0, "LocalNode": 1, "TimeoutMs": 1000, "Retries": 0, "ResultAddress": "D12", "ReadyAddress": "D16", "RefreshIntervalMs": 1000 },
  "Web": { "Url": "https://estrace.checkee.vn", "Enabled": true },
  "Scanner": { "Enabled": true, "Mode": "TcpServer", "TcpHost": "127.0.0.1", "TcpPort": 6999, "ComPort": "COM3", "BaudRate": 9600 },
  "Po": { "BaseUrl": "http://127.0.0.1:5080", "DbRoot": "logs/po", "CodeSampleSize": 100 },
  "Auth": { "DbPath": "logs/users.db", "MaxFailedAttempts": 5, "LockoutMinutes": 5, "Pbkdf2Iterations": 210000, "SeedAdminUser": "admin", "SeedAdminPassword": "admin" },
  "Logging": { "Sqlite": { "Path": "logs/app.db", "MinLevel": "Warning", "RetentionDays": 30, "EnableUserActions": true, "BatchSize": 100, "FlushIntervalMs": 1000, "PruneIntervalMs": 3600000 }, "History": { "Enabled": true, "PageSize": 200 } },
  "PlcSettings": { "DbPath": "logs/plc.db" },
  "Scans": { "DbPath": "logs/scans.db", "BatchSize": 100, "FlushIntervalMs": 1000, "QueueCapacity": 20000, "RetentionDays": 0, "PruneIntervalMs": 3600000 }
}
""");

// ---------------------------------------------------------------
// DI container (mirror App)
// ---------------------------------------------------------------
var builder = Host.CreateApplicationBuilder();
builder.Configuration
    .SetBasePath(root)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Config:BasePath"] = root,
    });

builder.Logging.AddConsole();
builder.Logging.SetMinimumLevel(LogLevel.Error);
builder.Services.AddTanTienServices(builder.Configuration);
var licensePath = Path.Combine(root, "license.lic");
var licenseManager = new LicenseManager(NullLogger<LicenseManager>.Instance, licensePath);
var licenseHandler = new TestLicenseHandler();
using var licenseHttp = new HttpClient(licenseHandler);
builder.Services.AddSingleton(licenseManager);
builder.Services.AddSingleton(new LicensePortalClient(licenseHttp));
// Thay coordinator thật để test không đổi kết nối camera/PLC trên máy.
var deviceApplier = new FakeDeviceConfigurationApplier();
builder.Services.AddSingleton<IDeviceConfigurationApplier>(deviceApplier);
var scannerTransports = new System.Collections.Concurrent.ConcurrentQueue<(HandheldOptions Options, ConfigScannerTransport Transport)>();
builder.Services.Replace(ServiceDescriptor.Singleton<HandheldScannerService>(sp => new(
    sp.GetRequiredService<IOptions<HandheldOptions>>(), NullLogger<HandheldScannerService>.Instance,
    sp.GetRequiredService<ScanIntakeGate>(), options =>
    {
        var transport = new ConfigScannerTransport { FailOpen = options.ComPort == "FAIL" };
        scannerTransports.Enqueue((options, transport));
        return transport;
    })));
using var host = builder.Build();

var services = host.Services;
var vmType = typeof(TanTienQR.App).Assembly.GetType("TanTienQR.ViewModels.ConfigEditorViewModel")!;
var vm = (object)services.GetRequiredService(vmType);

// Helper reflection
object? Get(string prop) => vmType.GetProperty(prop,
    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(vm);

void Invoke(string method)
{
    vmType.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!
        .Invoke(vm, null);
}

void CompleteUiTask(Task task)
{
    var deadline = Environment.TickCount64 + 20000;
    while (!task.IsCompleted && Environment.TickCount64 < deadline)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(5);
    }
    if (!task.IsCompleted) throw new TimeoutException("Lenh UI khong hoan tat trong 20 giay.");
    task.GetAwaiter().GetResult();
    Dispatcher.UIThread.RunJobs();
}

void WaitUntil(Func<bool> condition, string operation)
{
    var deadline = Environment.TickCount64 + 10000;
    while (!condition() && Environment.TickCount64 < deadline)
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(5);
    }
    if (!condition()) throw new TimeoutException($"Timed out while waiting for {operation}.");
}

void ExecOn(object target, string commandProp)
{
    var cmd = target.GetType().GetProperty(commandProp,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target);
    cmd!.GetType().GetMethod("Execute", BindingFlags.Public | BindingFlags.Instance)!
        .Invoke(cmd, new object?[] { null });
    if (cmd.GetType().GetProperty("ExecutionTask")?.GetValue(cmd) is Task task)
        CompleteUiTask(task);
    else
        Dispatcher.UIThread.RunJobs();
}

void Exec(string commandProp) => ExecOn(vm, commandProp);

void SetConfirmation(object target, Func<string, Task<bool>> callback) =>
    target.GetType().GetProperty("ConfirmConnectionChangesAsync",
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, callback);

var confirmationCount = 0;
var acceptConnectionChanges = true;
var confirmationMessages = new List<string>();
SetConfirmation(vm, message =>
{
    confirmationCount++;
    confirmationMessages.Add(message);
    return Task.FromResult(acceptConnectionChanges);
});

// ---------------------------------------------------------------
// Truy cap field theo schema (form nay SINH DONG tu [ConfigField]).
// Moi truong duoc dinh danh bang JsonPath nhu "Camera:Ip", "Plc:TimeoutMs".
// ---------------------------------------------------------------
IEnumerable<object> AllFieldsOf(object target)
{
    var prop = target.GetType().GetProperty("AllFields",
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;
    return ((IEnumerable)prop.GetValue(target)!).Cast<object>();
}

object FieldOf(object target, string jsonPath)
{
    var field = AllFieldsOf(target).Cast<object>().FirstOrDefault(f =>
        (string?)f.GetType().GetProperty("JsonPath")!.GetValue(f) == jsonPath);
    if (field is null)
    {
        throw new InvalidOperationException($"Khong tim thay field '{jsonPath}'.");
    }

    return field;
}

object? FieldValue(object target, string jsonPath) =>
    FieldOf(target, jsonPath).GetType().GetProperty("Value")!.GetValue(FieldOf(target, jsonPath));

string SavedScannerMode()
{
    using var document = JsonDocument.Parse(File.ReadAllText(configPath));
    return document.RootElement.GetProperty("Scanner").GetProperty("Mode").GetString()!;
}

void SetField(object target, string jsonPath, object? value)
{
    var field = FieldOf(target, jsonPath);
    field.GetType().GetProperty("Value")!.SetValue(field, value);
}

Console.WriteLine($"[Harness] Config:BasePath = {builder.Configuration["Config:BasePath"]}");

// Mo phong app khoi dong lai: dung host moi, doc config tu file da luu.
IHost RestartHost(string basePath)
{
    var b = Host.CreateApplicationBuilder();
    b.Configuration
        .SetBasePath(basePath)
        .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Config:BasePath"] = basePath,
        });

    b.Logging.AddConsole();
    b.Logging.SetMinimumLevel(LogLevel.Error);
    b.Services.AddTanTienServices(b.Configuration);
    b.Services.AddSingleton<IDeviceConfigurationApplier>(new FakeDeviceConfigurationApplier());
    b.Services.Replace(ServiceDescriptor.Singleton<HandheldScannerService>(sp => new(
        sp.GetRequiredService<IOptions<HandheldOptions>>(), NullLogger<HandheldScannerService>.Instance,
        sp.GetRequiredService<ScanIntakeGate>(), options =>
        {
            var transport = new ConfigScannerTransport { FailOpen = options.ComPort == "FAIL" };
            scannerTransports.Enqueue((options, transport));
            return transport;
        })));
    return b.Build();
}

// ---------------------------------------------------------------
// [1] Form nap day du thong so
// ---------------------------------------------------------------
Console.WriteLine("\n[1] Form nap thong so");

Invoke("Load");

Check("Camera IP nap dung", (string?)FieldValue(vm, "Camera:Ip") == "127.0.0.1", (string?)FieldValue(vm, "Camera:Ip") ?? "");
Check("Camera Port nap dung", (int?)FieldValue(vm, "Camera:Port") == 9000);
Check("Form Camera chi co IP va port", AllFieldsOf(vm)
    .Select(field => (string?)field.GetType().GetProperty("JsonPath")!.GetValue(field))
    .Where(path => path?.StartsWith("Camera:", StringComparison.Ordinal) == true)
    .OrderBy(path => path).SequenceEqual(new[] { "Camera:Ip", "Camera:Port" }));
Check("PLC IP nap dung", (string?)FieldValue(vm, "Plc:Ip") == "127.0.0.1");
Check("PLC Port nap dung", (int?)FieldValue(vm, "Plc:Port") == 9600);
Check("PLC Timeout nap dung", (int?)FieldValue(vm, "Plc:TimeoutMs") == 1000);
Check("Scanner host nap dung", (string?)FieldValue(vm, "Scanner:TcpHost") == "127.0.0.1");
Check("Scanner port nap dung", (int?)FieldValue(vm, "Scanner:TcpPort") == 6999);
Check("Scanner COM nap dung", (string?)FieldValue(vm, "Scanner:ComPort") == "COM3");
Check("Scanner baud nap dung", (int?)FieldValue(vm, "Scanner:BaudRate") == 9600);
Check("PO BaseUrl nap dung", (string?)FieldValue(vm, "Po:BaseUrl") == "http://127.0.0.1:5080");
Check("Web URL nap dung", (string?)FieldValue(vm, "Web:Url") == "https://estrace.checkee.vn");
Check("Logging retention nap dung", (int?)FieldValue(vm, "Logging:Sqlite:RetentionDays") == 30);
Check("Auth seed password nap dung", (string?)FieldValue(vm, "Auth:SeedAdminPassword") == "admin");
Check("Scan queue capacity nap dung", (int?)FieldValue(vm, "Scans:QueueCapacity") == 20000);
Check("Khong co banner restart luc dau", (bool?)Get("RestartRequired") == false);
Check("Khong co thay doi chua luu luc dau", (bool?)Get("HasUnsavedChanges") == false);
Check("Nut Luu bi khoa khi khong co thay doi", (bool?)Get("CanSave") == false);

// Form duoc sinh dong tu schema: co day du section + field.
var sectionCount = ((IEnumerable)vmType.GetProperty("Sections",
    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Cast<object>().Count();
Check("Form co nhieu section (sinh dong)", sectionCount >= 9, "sections=" + sectionCount);
Check("Schema co dung 90 field (sinh dong)", AllFieldsOf(vm).Cast<object>().Count() == 90,
    "fields=" + AllFieldsOf(vm).Cast<object>().Count());
var tabs = ((IEnumerable)vmType.GetProperty("Tabs",
    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Cast<object>().ToArray();
var tabTitles = tabs.Select(tab => (string)tab.GetType().GetProperty("Title")!.GetValue(tab)!).ToArray();
Check("Co du 5 tab dung thu tu", tabTitles.SequenceEqual(new[]
    { "Thiết bị", "Dịch vụ & tích hợp", "Máy in", "Lưu trữ & lịch sử", "Bảo mật & license" }));
var tabFieldPaths = tabs.SelectMany(tab => ((IEnumerable)tab.GetType().GetProperty("Sections")!.GetValue(tab)!)
    .Cast<object>().SelectMany(section => ((IEnumerable)section.GetType().GetProperty("Fields")!.GetValue(section)!)
        .Cast<object>().Select(field => (string)field.GetType().GetProperty("JsonPath")!.GetValue(field)!))).ToArray();
var allFieldPaths = AllFieldsOf(vm).Cast<object>()
    .Select(field => (string)field.GetType().GetProperty("JsonPath")!.GetValue(field)!).ToArray();
Check("Cac tab chua moi field dung mot lan", tabFieldPaths.Length == allFieldPaths.Length
    && tabFieldPaths.OrderBy(path => path).SequenceEqual(allFieldPaths.OrderBy(path => path)));
var scannerFields = AllFieldsOf(vm).Where(field =>
    ((string)field.GetType().GetProperty("JsonPath")!.GetValue(field)!).StartsWith("Scanner:", StringComparison.Ordinal)).ToArray();
Check("Ca 6 truong Scanner deu hot, khong can restart", scannerFields.Length == 6
    && scannerFields.All(field => !(bool)field.GetType().GetProperty("RequiresRestart")!.GetValue(field)!));
var printerTab = tabs.Single(tab => (string)tab.GetType().GetProperty("Title")!.GetValue(tab)! == "Máy in");
var printerPaths = ((IEnumerable)printerTab.GetType().GetProperty("Sections")!.GetValue(printerTab)!).Cast<object>()
    .SelectMany(section => ((IEnumerable)section.GetType().GetProperty("Fields")!.GetValue(section)!).Cast<object>())
    .Select(field => (string)field.GetType().GetProperty("JsonPath")!.GetValue(field)!).ToArray();
Check("Tab May in gom ca Print va Print Remote", printerPaths.Length == 17
    && printerPaths.Count(path => path.StartsWith("Print:Remote:", StringComparison.Ordinal)) == 7
    && printerPaths.All(path => path.StartsWith("Print:", StringComparison.Ordinal)));
Check("Khong hien section cha Logging rong", ((IEnumerable)vmType.GetProperty("Sections")!
    .GetValue(vm)!).Cast<object>().All(section => (string)section.GetType().GetProperty("Key")!.GetValue(section)! != "Logging"));
Check("Mac dinh chon tab Thiet bi", (string?)Get("SelectedTab")?.GetType().GetProperty("Title")!.GetValue(Get("SelectedTab")) == "Thiết bị");

// ---------------------------------------------------------------
// [2] Sua 1 o -> dirty
// ---------------------------------------------------------------
Console.WriteLine("\n[2] Sua o -> danh dau chua luu");

SetField(vm, "Plc:TimeoutMs", 2500);

Check("Co thay doi chua luu", (bool?)Get("HasUnsavedChanges") == true);
Check("IsDirty = true", (bool?)Get("IsDirty") == true);
Check("Nut Luu duoc bat", (bool?)Get("CanSave") == true);

// ---------------------------------------------------------------
// [3] Hoan tac -> dirty tat
// ---------------------------------------------------------------
Console.WriteLine("\n[3] Hoan tac -> het thay doi chua luu");

Exec("ResetCommand");

Check("Sau Hoan tac: khong co thay doi chua luu", (bool?)Get("HasUnsavedChanges") == false);
Check("Sau Hoan tac: nut Luu bi khoa", (bool?)Get("CanSave") == false);
Check("Sau Hoan tac: Timeout ve lai gia tri cu", (int?)FieldValue(vm, "Plc:TimeoutMs") == 1000);

// ---------------------------------------------------------------
// [4] Xac nhan Camera/PLC truoc khi luu va ap dung nong
// ---------------------------------------------------------------
Console.WriteLine("\n[4] Camera/PLC: khong doi, huy va xac nhan ap dung nong");

var initialFile = File.ReadAllText(configPath);
Exec("SaveCommand");
Check("Khong doi gi -> khong hoi xac nhan", confirmationCount == 0);
Check("Khong doi gi -> khong doi ket noi", deviceApplier.ApplyCount == 0);
Check("Khong doi gi -> file giu nguyen", File.ReadAllText(configPath) == initialFile);

acceptConnectionChanges = false;
SetField(vm, "Camera:Ip", "192.168.9.50");
SetField(vm, "Plc:Ip", "192.168.9.9");
Exec("SaveCommand");
Check("Doi Camera va PLC cung luc chi hoi mot lan", confirmationCount == 1);
Check("Tu choi -> khong doi ket noi", deviceApplier.ApplyCount == 0);
Check("Tu choi -> khong luu file", File.ReadAllText(configPath) == initialFile);
Check("Tu choi -> form van chua luu", (bool?)Get("IsDirty") == true);
Check("Tu choi -> giu gia tri dang soan de sua tiep",
    (string?)FieldValue(vm, "Camera:Ip") == "192.168.9.50"
    && (string?)FieldValue(vm, "Plc:Ip") == "192.168.9.9");
Exec("ResetCommand");
Check("Hoan tac sau khi huy -> van dung ket noi cu",
    (string?)FieldValue(vm, "Camera:Ip") == "127.0.0.1"
    && (string?)FieldValue(vm, "Plc:Ip") == "127.0.0.1");

acceptConnectionChanges = true;
SetField(vm, "Camera:Ip", "192.168.9.50");
SetField(vm, "Camera:Port", 9001);
SetField(vm, "Plc:Ip", "192.168.9.9");
Exec("SaveCommand");
Check("Xac nhan -> mot lan ap dung bat dong bo", confirmationCount == 2 && deviceApplier.ApplyCount == 1);
Check("Coordinator nhan dung target Camera/PLC",
    deviceApplier.LastTarget?.Camera.Ip == "192.168.9.50"
    && deviceApplier.LastTarget.Camera.Port == 9001
    && deviceApplier.LastTarget.Plc.Ip == "192.168.9.9");
Check("Coordinator nhan runtime cu de rollback",
    deviceApplier.LastRunning?.Camera.Ip == "127.0.0.1"
    && deviceApplier.LastRunning.Plc.Ip == "127.0.0.1");
Check("Dialog co noi dung de xem truoc khi ap dung", confirmationMessages.All(message => !string.IsNullOrWhiteSpace(message)));
Check("Chi Camera/PLC -> khong yeu cau restart", (bool?)Get("RestartRequired") == false);
Check("Chi Camera/PLC -> khong bat nut restart", (bool?)Get("CanRestartNow") == false);
Check("Thong bao bao da luu", ((string?)Get("ConfigMessageText"))?.Contains("Đã lưu") == true);
Check("Nut Luu bi khoa sau khi luu", (bool?)Get("CanSave") == false);
Check("Khong co thay doi chua luu sau khi luu", (bool?)Get("HasUnsavedChanges") == false);

// File da duoc ghi?
var savedText = File.ReadAllText(configPath);
Check("File appsettings da ghi IP PLC moi", savedText.Contains("192.168.9.9"));
Check("File appsettings da ghi IP camera moi", savedText.Contains("192.168.9.50"));
Check("File appsettings giu section Auth", savedText.Contains("\"Auth\""));
Check("File appsettings giu section Logging", savedText.Contains("\"Logging\""));
Check("File appsettings giu section Scanner", savedText.Contains("\"Scanner\""));
Check("File appsettings giu section Po", savedText.Contains("\"Po\""));
Check("File appsettings luu Logging retention", savedText.Contains("\"RetentionDays\": 30"));
Check("File appsettings luu seed password da nhap", savedText.Contains("\"SeedAdminPassword\": \"admin\""));
Check("File appsettings luu Scans queue capacity", savedText.Contains("\"QueueCapacity\": 20000"));

// IConfiguration van la snapshot khoi dong: reset khong duoc tra IP ve cu.
SetField(vm, "Plc:TimeoutMs", 3333);
Exec("ResetCommand");
Check("Hoan tac giu Camera/PLC da hot-apply du IConfiguration cu",
    (string?)FieldValue(vm, "Camera:Ip") == "192.168.9.50"
    && (int?)FieldValue(vm, "Camera:Port") == 9001
    && (string?)FieldValue(vm, "Plc:Ip") == "192.168.9.9");
Check("Hoan tac bo thay doi PLC chua luu", (int?)FieldValue(vm, "Plc:TimeoutMs") == 1000);
Check("Hoan tac khong tu tao banner restart Camera/PLC", (bool?)Get("RestartRequired") == false);
Check("Luu xong roi Hoan tac: khong co thay doi chua luu", (bool?)Get("HasUnsavedChanges") == false);

// ---------------------------------------------------------------
// [5] Scanner reconnect hot; pending restart cua queue duoc giu qua lan luu sau
// ---------------------------------------------------------------
Console.WriteLine("\n[5] Scanner hot va giu banner pending restart qua nhieu lan luu");

var beforeOtherConfirmation = confirmationCount;
SetField(vm, "Scanner:TcpPort", 7001);
Exec("SaveCommand");
Check("Doi rieng Scanner khong hoi doi ket noi Camera/PLC", confirmationCount == beforeOtherConfirmation);
Check("Scanner TCP port duoc ap dung nong, khong yeu cau restart", (bool?)Get("RestartRequired") == false);
Check("Snapshot da luu Scanner TCP port moi", File.ReadAllText(configPath).Contains("\"TcpPort\": 7001"));

var handheldScanner = services.GetRequiredService<HandheldScannerService>();
var scannerModes = new[]
{
    (Name: "Serial", Expected: HandheldMode.Serial),
    (Name: "TcpServer", Expected: HandheldMode.TcpServer),
    (Name: "TcpClient", Expected: HandheldMode.TcpClient),
};
foreach (var mode in scannerModes)
{
    SetField(vm, "Scanner:Mode", mode.Name);
    Exec("SaveCommand");
    Check($"Scanner mode {mode.Name} duoc ghi dung vao JSON", SavedScannerMode() == mode.Name);
    Invoke("Load");
    Check($"Reload nap lai Scanner mode {mode.Name}", (string?)FieldValue(vm, "Scanner:Mode") == mode.Name);

    var countBeforeActivation = scannerTransports.Count;
    handheldScanner.Activate();
    WaitUntil(() => scannerTransports.Count > countBeforeActivation && scannerTransports.Last().Transport.Opened,
        $"scanner transport for {mode.Name}");
    var openedTransport = scannerTransports.Last();
    Check($"RuntimeConfigOptions gui dung mode {mode.Name} toi transport fake",
        openedTransport.Options.Mode == mode.Expected);
    handheldScanner.Deactivate();
    WaitUntil(() => openedTransport.Transport.Disposed, $"scanner {mode.Name} transport disposal");

    // Tạo host mới để xác minh cold-start IConfiguration binder -> IOptions -> transport.
    var beforeColdStart = scannerTransports.Count;
    using var coldHost = RestartHost(root);
    var coldScanner = coldHost.Services.GetRequiredService<HandheldScannerService>();
    coldScanner.Activate();
    WaitUntil(() => scannerTransports.Count > beforeColdStart && scannerTransports.Last().Transport.Opened,
        $"cold-start scanner transport for {mode.Name}");
    var coldTransport = scannerTransports.Last();
    Check($"Cold-start binder gui dung mode {mode.Name} toi transport fake",
        coldTransport.Options.Mode == mode.Expected);
    coldScanner.Deactivate();
    WaitUntil(() => coldTransport.Transport.Disposed, $"cold-start scanner {mode.Name} transport disposal");
}

// Một mode lạ cùng Enabled=false vẫn phải bị chặn trước persist/runtime dispatch.
var lastValidMode = SavedScannerMode();
var stableFileBeforeInvalidMode = File.ReadAllText(configPath);
var countBeforeInvalidModeSession = scannerTransports.Count;
handheldScanner.Activate();
WaitUntil(() => scannerTransports.Count > countBeforeInvalidModeSession && scannerTransports.Last().Transport.Opened,
    "active scanner before invalid mode save");
var transportBeforeInvalidMode = scannerTransports.Last();
var stableTransportCount = scannerTransports.Count;
SetField(vm, "Scanner:Mode", "TcpRelay");
SetField(vm, "Scanner:Enabled", false);
Exec("SaveCommand");
Check("Mode la khi Scanner tat khong duoc ghi JSON", File.ReadAllText(configPath) == stableFileBeforeInvalidMode);
Check("Mode la khi Scanner tat gan loi dung field va chon tab Thiet bi",
    (string?)FieldValue(vm, "Scanner:Mode") == "TcpRelay"
    && (bool)FieldOf(vm, "Scanner:Mode").GetType().GetProperty("HasError")!.GetValue(FieldOf(vm, "Scanner:Mode"))!
    && ((string?)FieldOf(vm, "Scanner:Mode").GetType().GetProperty("Error")!.GetValue(FieldOf(vm, "Scanner:Mode")))?.Contains("Serial, TcpServer hoặc TcpClient", StringComparison.Ordinal) == true
    && (string?)Get("SelectedTab")?.GetType().GetProperty("Title")!.GetValue(Get("SelectedTab")) == "Thiết bị");
Check("Mode la khi Scanner tat khong dispatch runtime hay dong transport dang chay",
    scannerTransports.Count == stableTransportCount && handheldScanner.IsActive
    && !transportBeforeInvalidMode.Transport.Disposed);

var invalidRuntimeSnapshot = new AppConfigSnapshot();
invalidRuntimeSnapshot.Scanner.Enabled = false;
invalidRuntimeSnapshot.Scanner.Mode = "TcpRelay";
var runtimeConfigType = typeof(TanTienQR.App).Assembly.GetType("TanTienQR.Services.RuntimeConfigOptions")!;
var runtimeConfig = services.GetRequiredService(runtimeConfigType);
var applyLive = (Task)runtimeConfigType.GetMethod("ApplyLiveAsync")!.Invoke(runtimeConfig,
    new object?[] { invalidRuntimeSnapshot, CancellationToken.None })!;
var runtimeRejectedInvalidMode = false;
try { CompleteUiTask(applyLive); }
catch (InvalidOperationException ex) { runtimeRejectedInvalidMode = ex.Message.Contains("Scanner:Mode", StringComparison.Ordinal); }
Check("RuntimeConfigOptions fail ro rang khi nhan mode khong ho tro", runtimeRejectedInvalidMode
    && handheldScanner.IsActive && !transportBeforeInvalidMode.Transport.Disposed);
Invoke("Load");
Check("Reload khoi phuc mode hop le sau validation loi", (string?)FieldValue(vm, "Scanner:Mode") == lastValidMode);
handheldScanner.Deactivate();
WaitUntil(() => transportBeforeInvalidMode.Transport.Disposed, "invalid-mode test scanner cleanup");

SetField(vm, "Scans:QueueCapacity", 20001);
Exec("SaveCommand");
Check("Queue capacity yeu cau restart", (bool?)Get("RestartRequired") == true && (bool?)Get("CanRestartNow") == true);
Check("Banner chi ro queue capacity", ((string?)Get("RestartBannerText"))?.Contains("Dung lượng hàng đợi") == true);

SetField(vm, "Logging:Sqlite:RetentionDays", 31);
Exec("SaveCommand");
Check("Luu policy khac khong xoa banner queue dang cho restart",
    (bool?)Get("RestartRequired") == true
    && ((string?)Get("RestartBannerText"))?.Contains("Dung lượng hàng đợi") == true
    && ((string?)Get("RestartBannerText"))?.Contains("Số ngày lưu log") != true);

SetField(vm, "Plc:Ip", "192.168.9.10");
var beforeMixedConfirmation = confirmationCount;
Exec("SaveCommand");
Check("Luu PLC trong khi queue pending van xac nhan dung mot lan",
    confirmationCount == beforeMixedConfirmation + 1);
Check("Lan ap dung sau dung runtime PLC da ap dung lan truoc",
    deviceApplier.LastRunning?.Plc.Ip == "192.168.9.9");
Check("Coordinator nhan snapshot Scanner da ap dung nong",
    deviceApplier.LastRunning?.Scanner.TcpPort == 7001);
Check("Hot-apply PLC khong xoa banner queue pending",
    (bool?)Get("RestartRequired") == true
    && ((string?)Get("RestartBannerText"))?.Contains("Dung lượng hàng đợi") == true
    && ((string?)Get("RestartBannerText"))?.Contains("IP PLC") != true);
SetField(vm, "Plc:TimeoutMs", 3333);
Exec("ResetCommand");
Check("Reset giu runtime PLC moi va Scanner da luu",
    (string?)FieldValue(vm, "Plc:Ip") == "192.168.9.10"
    && (int?)FieldValue(vm, "Scanner:TcpPort") == 7001);
Check("Reset giu banner pending muc chua ap dung", (bool?)Get("RestartRequired") == true);

Exec("RestartLaterCommand");
Check("RestartLater khong lam tat banner", (bool?)Get("RestartRequired") == true);
Check("RestartLater co thong bao", !string.IsNullOrWhiteSpace((string?)Get("ConfigMessageText")));

// ---------------------------------------------------------------
// [6] Luu gia tri KHONG doi -> khong yeu cau restart
// ---------------------------------------------------------------
Console.WriteLine("\n[6] Luu gia tri khong doi -> khong yeu cau restart");

// Tao host moi tu file da luu = mo phong app khoi dong lai.
var restarted = RestartHost(root);
var restartedVmType = typeof(TanTienQR.App).Assembly.GetType("TanTienQR.ViewModels.ConfigEditorViewModel")!;
var restartedVm = restarted.Services.GetRequiredService(restartedVmType);
restartedVmType.GetMethod("Load", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!
    .Invoke(restartedVm, null);

object? RGet(string prop) => restartedVmType.GetProperty(prop,
    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(restartedVm);

Check("Sau restart: config moi da duoc nap", (string?)FieldValue(restartedVm, "Plc:Ip") == "192.168.9.10",
    (string?)FieldValue(restartedVm, "Plc:Ip") ?? "");
Check("Sau restart: banner restart tat", (bool?)RGet("RestartRequired") == false);
Check("Sau restart: khong co thay doi chua luu", (bool?)RGet("HasUnsavedChanges") == false);

var restartConfirmations = 0;
SetConfirmation(restartedVm, _ =>
{
    restartConfirmations++;
    return Task.FromResult(true);
});
ExecOn(restartedVm, "SaveCommand");

Check("Luu khong doi gi -> khong yeu cau restart", (bool?)RGet("RestartRequired") == false);
Check("Luu khong doi sau restart -> khong xac nhan", restartConfirmations == 0);

restarted.Dispose();

Console.WriteLine("\n[6b] Ap dung ket noi that bai khong commit file/baseline");
var beforeFailureFile = File.ReadAllText(configPath);
var beforeFailurePersist = deviceApplier.PersistCount;
var checkeeOptions = services.GetRequiredService<IOptions<CheckeeOptions>>().Value;
var beforeFailureCheckeePolicy = checkeeOptions.GetRuntimePolicy();
deviceApplier.Failure = new IOException("Mo phong ket noi moi that bai.");
SetField(vm, "Plc:Ip", "192.168.9.11");
SetField(vm, "Checkee:SendIntervalMs", beforeFailureCheckeePolicy.SendIntervalMs + 500);
Exec("SaveCommand");
Check("Ap dung loi -> file cu duoc giu nguyen", File.ReadAllText(configPath) == beforeFailureFile);
Check("Ap dung loi -> chua goi persist", deviceApplier.PersistCount == beforeFailurePersist);
Check("Ap dung loi -> rollback policy Checkee trong process",
    checkeeOptions.GetRuntimePolicy() == beforeFailureCheckeePolicy);
Check("Ap dung loi -> form van dirty va co thong bao loi",
    (bool?)Get("IsDirty") == true && (bool?)Get("HasErrorMessage") == true);
deviceApplier.Failure = null;
Exec("ResetCommand");
Check("Hoan tac sau apply loi khong nhan target loi lam baseline",
    (string?)FieldValue(vm, "Plc:Ip") == "192.168.9.10");

Console.WriteLine("\n[6c] Save dispatch policy va Web trong cung process");
var authOptions = services.GetRequiredService<IOptions<AuthOptions>>().Value;
var logOptions = services.GetRequiredService<IOptions<SqliteLoggingOptions>>().Value;
var historyOptions = services.GetRequiredService<IOptions<LoggingHistoryOptions>>().Value;
var scanOptions = services.GetRequiredService<IOptions<ScanStoreOptions>>().Value;
var liveMainType = typeof(App).Assembly.GetType("TanTienQR.ViewModels.MainViewModel")!;
var liveMain = services.GetRequiredService(liveMainType);
object? MainGet(string name) => liveMainType.GetProperty(name)!.GetValue(liveMain);
liveMainType.GetProperty("CurrentSection")!.SetValue(liveMain, TanTienQR.Models.AppSection.Production);
SetField(vm, "Checkee:Enabled", false);
SetField(vm, "Checkee:SendIntervalMs", 333);
SetField(vm, "Checkee:BatchSize", 2);
SetField(vm, "Checkee:SerialType", "RANDOM");
SetField(vm, "Auth:MaxFailedAttempts", 3);
SetField(vm, "Auth:LockoutMinutes", 7);
SetField(vm, "Auth:Pbkdf2Iterations", 12000);
SetField(vm, "Logging:Sqlite:MinLevel", "Error");
SetField(vm, "Logging:Sqlite:BatchSize", 2);
SetField(vm, "Logging:Sqlite:FlushIntervalMs", 77);
SetField(vm, "Logging:Sqlite:PruneIntervalMs", 31_536_000_000L);
SetField(vm, "Logging:History:Enabled", false);
SetField(vm, "Logging:History:PageSize", 3);
SetField(vm, "Scans:BatchSize", 3);
SetField(vm, "Scans:FlushIntervalMs", 88);
SetField(vm, "Scans:RetentionDays", 7);
SetField(vm, "Scans:PruneIntervalMs", 31_536_000_000L);
SetField(vm, "Web:Url", "https://runtime.checkee.vn");
Exec("SaveCommand");
Check("Save dispatch Checkee policy va enable vao options chung",
    checkeeOptions.GetRuntimePolicy() == new CheckeeRuntimePolicy(333, 2, "RANDOM") && !checkeeOptions.Enabled);
Check("Save dispatch Auth policy vao options chung", authOptions.GetRuntimePolicy() == new AuthRuntimePolicy(3, 7, 12000));
Check("Save dispatch Logging policy bao gom long interval", logOptions.GetRuntimePolicy() == new SqliteLoggingRuntimePolicy(LogLevel.Error, 31, true, 2, 77, 31_536_000_000L));
Check("Save dispatch History policy", historyOptions.GetRuntimePolicy() == new LoggingHistoryRuntimePolicy(false, 3));
Check("Save dispatch Scans policy", scanOptions.GetRuntimePolicy() == new ScanStoreRuntimePolicy(3, 88, 7, 31_536_000_000L));
Check("Save URL doi MainViewModel/WebSource da ton tai", (string?)MainGet("WebUrl") == "https://runtime.checkee.vn"
    && ((Uri?)MainGet("WebSource"))?.Host == "runtime.checkee.vn");
Check("Hot policy khong xoa queue pending restart", (bool?)Get("RestartRequired") == true
    && ((string?)Get("RestartBannerText"))?.Contains("Dung lượng hàng đợi") == true
    && ((string?)Get("RestartBannerText"))?.Contains("Số ngày lưu") != true);
SetField(vm, "Web:Enabled", false);
Exec("SaveCommand");
Check("Save disable Web cap nhat VM va dieu huong about blank", (bool?)MainGet("IsWebEnabled") == false
    && ((Uri?)MainGet("WebSource"))?.AbsoluteUri == "about:blank");
SetField(vm, "Web:Enabled", true);
SetField(vm, "Web:Url", "https://runtime2.checkee.vn");
Exec("SaveCommand");
Check("Save bat lai Web dang mo nap URL moi", (bool?)MainGet("IsWebEnabled") == true
    && ((Uri?)MainGet("WebSource"))?.Host == "runtime2.checkee.vn");

var beforePersistFailure = File.ReadAllText(configPath);
var beforePersistLogPolicy = logOptions.GetRuntimePolicy();
var logPolicyEvents = 0;
Action countLogPolicy = () => logPolicyEvents++;
logOptions.RuntimePolicyChanged += countLogPolicy;
Directory.CreateDirectory(configPath + ".tmp");
SetField(vm, "Logging:Sqlite:RetentionDays", 2);
Exec("SaveCommand");
Directory.Delete(configPath + ".tmp");
logOptions.RuntimePolicyChanged -= countLogPolicy;
Check("Persist loi khong publish retention/prune truoc commit", logPolicyEvents == 0
    && logOptions.GetRuntimePolicy() == beforePersistLogPolicy && File.ReadAllText(configPath) == beforePersistFailure);
Exec("ResetCommand");

var oldAuthPolicy = authOptions.GetRuntimePolicy();
var failNextPolicy = true;
Action failPolicy = () => { if (failNextPolicy) { failNextPolicy = false; throw new IOException("Mo phong dispatch policy that bai."); } };
historyOptions.RuntimePolicyChanged += failPolicy;
SetField(vm, "Auth:MaxFailedAttempts", 4);
Exec("SaveCommand");
historyOptions.RuntimePolicyChanged -= failPolicy;
Check("Dispatch loi sau persist giu file da luu va rollback policy cu", File.ReadAllText(configPath).Contains("\"MaxFailedAttempts\": 4")
    && authOptions.GetRuntimePolicy() == oldAuthPolicy);
Check("Dispatch loi bao da luu/chua ap dung va cho phep retry", (bool?)Get("HasUnsavedChanges") == false
    && (bool?)Get("CanSave") == true && (bool?)Get("RestartRequired") == true && (bool?)Get("HasErrorMessage") == true);
Exec("ResetCommand");
Check("Reset khong xoa pending apply failure", (bool?)Get("CanSave") == true && (bool?)Get("RestartRequired") == true);
Exec("SaveCommand");
Check("Retry Save ap dung policy da luu va xoa loi runtime", authOptions.GetRuntimePolicy().MaxFailedAttempts == 4
    && (bool?)Get("CanSave") == false && (bool?)Get("HasErrorMessage") == false);

// ---------------------------------------------------------------
// [7] Validation: IP sai -> khong luu
// ---------------------------------------------------------------
Console.WriteLine("\n[7] Validation: gia tri sai bi tu choi");

Invoke("Load");
var fileBefore = File.ReadAllText(Path.Combine(root, "appsettings.json"));
var beforeInvalidConfirmation = confirmationCount;
var beforeInvalidApply = deviceApplier.ApplyCount;

var servicesTab = ((IEnumerable)vmType.GetProperty("Tabs")!.GetValue(vm)!).Cast<object>()
    .Single(tab => (string)tab.GetType().GetProperty("Title")!.GetValue(tab)! == "Dịch vụ & tích hợp");
vmType.GetProperty("SelectedTab")!.SetValue(vm, servicesTab);
SetField(vm, "Plc:Ip", "192.168.1.999");
Exec("SaveCommand");

Check("IP sai -> khong ghi file", File.ReadAllText(Path.Combine(root, "appsettings.json")) == fileBefore);
Check("IP sai -> co thong bao loi", (bool?)Get("HasErrorMessage") == true, (string?)Get("ConfigMessageText") ?? "");
Check(
    "IP sai -> thong bao nhac IP",
    ((string?)Get("ConfigMessageText"))?.Contains("IP PLC") == true,
    (string?)Get("ConfigMessageText") ?? "");
Check("Validation nhay ve tab loi va gan loi vao field",
    (string?)Get("SelectedTab")?.GetType().GetProperty("Title")!.GetValue(Get("SelectedTab")) == "Thiết bị"
    && FieldOf(vm, "Plc:Ip").GetType().GetProperty("Error")!.GetValue(FieldOf(vm, "Plc:Ip")) is not null);

Invoke("Load");
SetField(vm, "Camera:Port", 0);
Exec("SaveCommand");
Check("Port 0 -> khong ghi file", File.ReadAllText(Path.Combine(root, "appsettings.json")) == fileBefore);
Check("Port 0 -> co thong bao loi", (bool?)Get("HasErrorMessage") == true);

Invoke("Load");
SetField(vm, "Po:BaseUrl", "khong phai url");
Exec("SaveCommand");
Check("PO URL sai -> khong ghi file", File.ReadAllText(Path.Combine(root, "appsettings.json")) == fileBefore);

Invoke("Load");
SetField(vm, "Po:BaseUrl", "ftp://localhost:5080");
Exec("SaveCommand");
Check("PO URL sai scheme -> nhay toi tab va field loi",
    (string?)Get("SelectedTab")?.GetType().GetProperty("Title")!.GetValue(Get("SelectedTab")) == "Dịch vụ & tích hợp"
    && FieldOf(vm, "Po:BaseUrl").GetType().GetProperty("Error")!.GetValue(FieldOf(vm, "Po:BaseUrl")) is not null);

Invoke("Load");
SetField(vm, "Scanner:TcpPort", 99999);
Exec("SaveCommand");
Check("Scanner port sai -> khong ghi file", File.ReadAllText(Path.Combine(root, "appsettings.json")) == fileBefore);
Check("Cau hinh sai duoc chan truoc dialog va coordinator",
    confirmationCount == beforeInvalidConfirmation && deviceApplier.ApplyCount == beforeInvalidApply);

// ---------------------------------------------------------------
// [8] View thuc te render duoc (compiled binding khong loi)
// ---------------------------------------------------------------
Console.WriteLine("\n[8] View that render off-screen");

try
{
    Invoke("Load");
    var viewType = typeof(TanTienQR.App).Assembly.GetType("TanTienQR.Views.ConfigView")!;
    var view = (Control)Activator.CreateInstance(viewType)!;

    // Form nay SINH DONG tu schema nen can DataContext that
    // (MainViewModel chua ConfigEditor) de cac field duoc render.
    var mainVmType = typeof(TanTienQR.App).Assembly.GetType("TanTienQR.ViewModels.MainViewModel")!;
    var mainVm = services.GetRequiredService(mainVmType);
    view.DataContext = mainVm;

    var window = new Window
    {
        Width = 1360,
        Height = 820,
        Content = view,
    };

    window.Show();
    Dispatcher.UIThread.RunJobs();

    var viewCount = CountVisuals(view);
    Check("ConfigView tao duoc va render", viewCount > 50, "visuals=" + viewCount);

    var allTextBoxes = view.GetVisualDescendants().OfType<TextBox>().ToList();
    Check("Co TextBox trong form", allTextBoxes.Count > 0, "textboxes=" + allTextBoxes.Count);

    var secretBox = allTextBoxes.FirstOrDefault(x => x.PasswordChar != '\0');

    // Cac loai control deu duoc render tu schema.
    Check("Form render ComboBox", view.GetVisualDescendants().OfType<ComboBox>().Any());
    var switches = view.GetVisualDescendants().OfType<ToggleSwitch>().ToList();
    var currentTab = Get("SelectedTab")!;
    var currentTabSections = ((IEnumerable)currentTab.GetType().GetProperty("Sections")!.GetValue(currentTab)!).Cast<object>();
    var expectedVisibleBoolCount = currentTabSections.SelectMany(section =>
        ((IEnumerable)section.GetType().GetProperty("Fields")!.GetValue(section)!).Cast<object>())
        .Count(field => field is BoolField);
    Check("Form render cong tac cho cac truong bool cua tab dang mo", switches.Count > 0
        && switches.Count == expectedVisibleBoolCount,
        "switches=" + switches.Count);
    Check("Form khong con CheckBox", !view.GetVisualDescendants().OfType<CheckBox>().Any());
    Check("Cong tac co vung cham cao it nhat 44px", switches.All(toggle => toggle.Bounds.Height >= 44));
    Check("Cong tac giu nhan huong dan va ten truy cap", switches.All(toggle =>
        toggle.DataContext is BoolField field && Equals(toggle.Content, field.HelpText)
        && AutomationProperties.GetName(toggle) == field.Label));

    var boundSwitch = switches.First();
    var boundField = (BoolField)boundSwitch.DataContext!;
    var originalValue = (bool)boundField.Value!;
    boundSwitch.SetCurrentValue(ToggleSwitch.IsCheckedProperty, !originalValue);
    Dispatcher.UIThread.RunJobs();
    Check("Bat/tat cong tac cap nhat cau hinh va danh dau chua luu",
        Equals(boundField.Value, !originalValue) && (bool?)Get("IsDirty") == true);
    boundField.Value = originalValue;
    Dispatcher.UIThread.RunJobs();
    Check("Cau hinh cap nhat lai trang thai cong tac", boundSwitch.IsChecked == originalValue);
    var numericControls = view.GetVisualDescendants().OfType<NumericUpDown>().ToList();
    Check("Form render NumericUpDown", numericControls.Count > 0);
    Check("Ô số ẩn spinner mũi tên và có nút giảm/tăng hai bên", numericControls.All(input =>
        !input.ShowButtonSpinner && input.Parent is Grid grid
        && grid.Children.OfType<Button>().Count() == 2
        && grid.Children.OfType<Button>().All(button => !button.Focusable && button.MinHeight >= 44)));
    var numericField = (NumberField)numericControls.First().DataContext!;
    var numericOriginal = numericField.Value;
    numericField.Value = numericField.Maximum;
    Check("Nút tăng cấu hình khóa khi đạt giới hạn trên", !numericField.IncreaseCommand.CanExecute(null));
    numericField.Value = numericField.Minimum;
    Check("Nút giảm cấu hình khóa khi đạt giới hạn dưới", !numericField.DecreaseCommand.CanExecute(null));
    numericField.IncreaseCommand.Execute(null);
    Check("Nút tăng cấu hình dùng bước của schema", Convert.ToDouble(numericField.Value) == numericField.Minimum + numericField.Increment);
    numericField.Value = numericOriginal;
    Dispatcher.UIThread.RunJobs();

    // Đổi tab bằng selection state không làm mất draft ở tab trước; tab Bảo mật
    // tiếp tục render field Password từ cùng bộ field chung.
    var securityTab = tabs.Single(tab => (string)tab.GetType().GetProperty("Title")!.GetValue(tab)! == "Bảo mật & license");
    var plcTimeoutField = (NumberField)FieldOf(vm, "Plc:TimeoutMs");
    var timeoutDraft = plcTimeoutField.Value;
    plcTimeoutField.Value = Convert.ToDecimal(timeoutDraft) + 100;
    vmType.GetProperty("SelectedTab")!.SetValue(vm, securityTab);
    Dispatcher.UIThread.RunJobs();
    Check("Doi tab giu draft va dirty state", Equals(plcTimeoutField.Value, Convert.ToDecimal(timeoutDraft) + 100)
        && (bool?)Get("IsDirty") == true);
    var selectedTabControl = view.GetVisualDescendants().OfType<TabControl>().Single();
    Check("TabControl dong bo selection sang tab Bao mat", Equals(selectedTabControl.SelectedItem, securityTab));
    Check("Field password duoc che khi mo tab Bao mat", view.GetVisualDescendants().OfType<TextBox>()
        .Any(textBox => (char)textBox.PasswordChar != (char)0));
    selectedTabControl.SetCurrentValue(TabControl.SelectedItemProperty, tabs[0]);
    Dispatcher.UIThread.RunJobs();
    Check("Chon tab trong view cap nhat selection cua ViewModel", Equals(Get("SelectedTab"), tabs[0]));
    vmType.GetProperty("SelectedTab")!.SetValue(vm, tabs[0]);
    plcTimeoutField.Value = timeoutDraft;
    Dispatcher.UIThread.RunJobs();

    // Save lỗi trong tab đang ẩn phải chọn tab Thiết bị, cuộn field sâu vào viewport
    // và chuyển focus tới NumericUpDown thật trong ConfigView.
    window.Height = 520;
    vmType.GetProperty("SelectedTab")!.SetValue(vm, securityTab);
    Invoke("Load");
    SetField(vm, "Scanner:TcpPort", 99999);
    Exec("SaveCommand");
    for (var frame = 0; frame < 8; frame++)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
    var scannerPortField = FieldOf(vm, "Scanner:TcpPort");
    var scannerPortRow = view.GetVisualDescendants().OfType<Grid>()
        .FirstOrDefault(control => ReferenceEquals(control.DataContext, scannerPortField));
    var scannerPortEditor = scannerPortRow?.GetVisualDescendants().OfType<NumericUpDown>().FirstOrDefault();
    var scannerPortScroll = scannerPortRow?.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
    var scannerPortPosition = scannerPortRow is null || scannerPortScroll is null
        ? (Point?)null
        : scannerPortRow.TranslatePoint(new Point(), scannerPortScroll);
    var focusedControl = window.FocusManager?.GetFocusedElement() as Control;
    var scannerPortHasFocus = scannerPortEditor is not null && focusedControl is not null
        && (ReferenceEquals(focusedControl, scannerPortEditor)
            || focusedControl.GetVisualAncestors().Any(ancestor => ReferenceEquals(ancestor, scannerPortEditor)));
    Check("View validation chon tab Thiet bi cho scanner port loi", Equals(selectedTabControl.SelectedItem, tabs[0])
        && Equals(Get("SelectedTab"), tabs[0])
        && (bool)scannerPortField.GetType().GetProperty("HasError")!.GetValue(scannerPortField)!);
    Check("View validation focus vao NumericUpDown loi", scannerPortEditor is not null
        && scannerPortHasFocus);
    Check("View validation cuon field scanner loi vao viewport", scannerPortRow is not null
        && scannerPortScroll is not null && scannerPortPosition is { } portPosition
        && portPosition.Y >= 0
        && portPosition.Y + scannerPortRow.Bounds.Height <= scannerPortScroll.Viewport.Height + 1);
    Invoke("Load");
    window.Height = 820;
    vmType.GetProperty("SelectedTab")!.SetValue(vm, tabs[0]);
    Dispatcher.UIThread.RunJobs();

    CaptureWindow(window, "config-switches.png");

    window.Close();
    Dispatcher.UIThread.RunJobs();
}
catch (Exception ex)
{
    Check("ConfigView tao duoc va render", false, ex.Message);
}

// Cong tac van dung input native: cham vao ca nhan, Space va trang thai disabled.
Console.WriteLine("\n[8b] Cong tac cam ung + ban phim + disabled");
try
{
    var theme = (Avalonia.Styling.ControlTheme)Application.Current!.Resources["IosToggleSwitchTheme"]!;
    var offSwitch = new ToggleSwitch { Theme = theme, Content = "Tắt · chạm để bật", IsChecked = false };
    var onSwitch = new ToggleSwitch { Theme = theme, Content = "Bật", IsChecked = true };
    var disabledOff = new ToggleSwitch { Theme = theme, Content = "Tắt · đã khoá", IsChecked = false, IsEnabled = false };
    var disabledOn = new ToggleSwitch { Theme = theme, Content = "Bật · đã khoá", IsChecked = true, IsEnabled = false };
    var window = new Window
    {
        Width = 460,
        Height = 330,
        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Công tắc", FontSize = 20, FontWeight = FontWeight.Bold },
                offSwitch, onSwitch, disabledOff, disabledOn,
            },
        },
    };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    CaptureWindow(window, "switch-states.png");

    void Click(ToggleSwitch toggle)
    {
        // Chạm vào nhãn để kiểm tra toàn bộ hàng là vùng thao tác.
        var point = toggle.TranslatePoint(new Point(toggle.Bounds.Width - 6, toggle.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("Khong doi duoc toa do cong tac.");
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    Click(offSwitch);
    Check("Cham vao nhan van bat duoc cong tac", offSwitch.IsChecked == true);
    onSwitch.Focus();
    offSwitch.Focus(NavigationMethod.Tab);
    Dispatcher.UIThread.RunJobs();
    Check("Cong tac nhan focus tu ban phim", ReferenceEquals(window.FocusManager?.GetFocusedElement(), offSwitch));
    Check("Focus ban phim co vien nhin thay", offSwitch.GetVisualDescendants().OfType<Border>()
        .Any(border => border.Name == "SwitchFocusRing"
            && border.BorderBrush is ISolidColorBrush brush && brush.Color.A > 0));
    window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
    window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
    Dispatcher.UIThread.RunJobs();
    Check("Space doi trang thai cong tac", offSwitch.IsChecked == false);
    Click(disabledOff);
    Click(disabledOn);
    Check("Cong tac disabled khong doi trang thai khi cham", disabledOff.IsChecked == false && disabledOn.IsChecked == true);
    Check("Disabled van phan biet duoc trang thai nhung hien mo", disabledOff.Opacity < 1 && disabledOn.Opacity < 1);
    window.Close();
    Dispatcher.UIThread.RunJobs();
}
catch (Exception ex)
{
    Check("Cong tac native hoat dong", false, ex.ToString());
}

Console.WriteLine("\n[8c] Cong tac tu lam moi log giu binding hai chieu");
try
{
    var mainVm = services.GetRequiredService(typeof(App).Assembly.GetType("TanTienQR.ViewModels.MainViewModel")!);
    var devVm = mainVm.GetType().GetProperty("DevView")!.GetValue(mainVm)!;
    var autoRefresh = devVm.GetType().GetProperty("IsLogAutoRefresh")!;
    var originalValue = (bool)autoRefresh.GetValue(devVm)!;
    var view = new DevView { DataContext = mainVm };
    var window = new Window { Width = 1360, Height = 820, Content = view };
    window.Show();
    Dispatcher.UIThread.RunJobs();
    var toggle = view.GetVisualDescendants().OfType<ToggleSwitch>().Single();
    Check("Dev dung cong tac va giu nguyen nhan", Equals(toggle.Content, "Tự làm mới log")
        && !view.GetVisualDescendants().OfType<CheckBox>().Any());
    toggle.SetCurrentValue(ToggleSwitch.IsCheckedProperty, !originalValue);
    Dispatcher.UIThread.RunJobs();
    Check("Cong tac cap nhat co tu lam moi log", Equals(autoRefresh.GetValue(devVm), !originalValue));
    autoRefresh.SetValue(devVm, originalValue);
    Dispatcher.UIThread.RunJobs();
    Check("Co tu lam moi cap nhat lai cong tac", toggle.IsChecked == originalValue);
    CaptureWindow(window, "dev-switch.png");
    window.Close();
    Dispatcher.UIThread.RunJobs();
}
catch (Exception ex)
{
    Check("DevView render va bind cong tac", false, ex.ToString());
}

// [9] Tab Giới thiệu dùng MainViewModel thật, không khởi động host hoặc thiết bị.
Console.WriteLine("\n[9] Tab Giới thiệu render và bind off-screen");
try
{
    var appAssembly = typeof(TanTienQR.App).Assembly;
    var mainVm = services.GetRequiredService(appAssembly.GetType("TanTienQR.ViewModels.MainViewModel")!);
    var updates = mainVm.GetType().GetProperty("Updates")!.GetValue(mainVm)!;
    var updateType = updates.GetType();
    updateType.GetProperty("Status")!.SetValue(updates, "Gói đã được xác minh. Chỉ cài khi dây chuyền đã dừng.");
    updateType.GetProperty("AvailableVersion")!.SetValue(updates, "1.2.3");
    updateType.GetProperty("Notes")!.SetValue(updates, "Bản cập nhật có khôi phục khi khởi động thất bại. " +
        "Giữ nguyên cấu hình, license, người dùng và lịch sử sản xuất.");
    updateType.GetProperty("CanDownload")!.SetValue(updates, true);
    updateType.GetProperty("CanInstall")!.SetValue(updates, true);
    var about = new AboutView { DataContext = mainVm };
    var window = new Window { Width = 1360, Height = 820, Content = about };
    window.Show();
    Dispatcher.UIThread.RunJobs();

    Check("View thật render được (không lỗi XAML)", CountVisuals(about) > 50);

    var text = about.GetVisualDescendants().OfType<TextBlock>().ToList();
    Check("AboutView hiển thị giấy phép", text.Any(block => block.Text == "GIẤY PHÉP SỬ DỤNG"));
    Check("AboutView hiển thị mã máy (HWID)", text.Any(block => block.Text == "MÃ MÁY (HWID)"));
    Check("AboutView hiển thị card cập nhật", text.Any(block => block.Text == "CẬP NHẬT PHẦN MỀM"));
    Check("Card bind phiên bản mới", text.Any(block => block.Text == "BẢN MỚI")
                                     && text.Any(block => block.Text == "1.2.3"));
    Check("Card bind trạng thái tiếng Việt", text.Any(block => block.Text?.StartsWith("Gói đã được xác minh.") == true));

    // Nút giờ có icon + TextBlock bên trong (HorizontalContentAlignment=Center)
    // nên tìm theo nhãn thay vì ép kiểu Content sang string.
    var updateButtons = about.GetVisualDescendants().OfType<Button>().Where(button =>
        button.GetVisualDescendants().OfType<TextBlock>().Any(label =>
            label.Text is "Kiểm tra bản mới" or "Tải bản cập nhật" or "Cài đặt và khởi động lại")).ToList();
    Check("Card có ba nút cập nhật với command thật", updateButtons.Count == 3 && updateButtons.All(button => button.Command is not null));
    Check("Các nút cập nhật có kích thước trong cột bên phải", updateButtons.All(button =>
        button.Bounds.Width is > 0 and <= 640 && button.Bounds.Height > 0),
        string.Join(", ", updateButtons.Select(button => $"{button.GetVisualDescendants().OfType<TextBlock>().First().Text}={button.Bounds.Width:0}x{button.Bounds.Height:0}")));
    var installButton = updateButtons.Single(button =>
        button.GetVisualDescendants().OfType<TextBlock>().Any(label => label.Text == "Cài đặt và khởi động lại"));
    Check("Cài đặt truy cập được qua ScrollViewer", installButton.GetVisualAncestors().OfType<ScrollViewer>().Any());

    window.Width = 1024;
    window.Height = 600;
    Dispatcher.UIThread.RunJobs();
    installButton.BringIntoView();
    Dispatcher.UIThread.RunJobs();
    Check("Card vẫn bố trí được trên cửa sổ nhỏ", installButton.Bounds.Width is > 0 and <= 520);

    var licenseVm = (MainViewModel)mainVm;
    var download = about.GetVisualDescendants().OfType<LicenseDownloadView>().Single();
    var link = download.GetVisualDescendants().OfType<TextBox>().Single();
    var activate = download.GetVisualDescendants().OfType<Button>().Single();
    Check("Tab Giới thiệu có ô link và nút tải license", link.Bounds.Width > 100
        && activate.Command == licenseVm.DownloadLicenseCommand && activate.Bounds.Width > 0);
    File.WriteAllText(licensePath, "existing-license");
    var originalLicense = licenseManager.Current;
    link.SetCurrentValue(TextBox.TextProperty, "https://license.example.test/download?token=test");
    Dispatcher.UIThread.RunJobs();
    activate.Command!.Execute(null);
    Dispatcher.UIThread.RunJobs();
    Check("Khóa nhập và hủy license trong lúc tải", licenseVm.DownloadLicenseCommand.IsRunning
        && !link.IsEffectivelyEnabled && !activate.IsEffectivelyEnabled
        && about.GetVisualDescendants().OfType<Button>().Single(b => b.Command == licenseVm.ImportLicenseCommand).IsEffectivelyEnabled == false
        && about.GetVisualDescendants().OfType<Button>().Single(b => b.Command == licenseVm.RevokeLicenseCommand).IsEffectivelyEnabled == false);
    licenseHandler.Response.SetResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("{}") });
    WaitUntil(() => !licenseVm.DownloadLicenseCommand.IsRunning, "tải license");
    Dispatcher.UIThread.RunJobs();
    Check("File sai không thay đổi license hoặc để lại file tạm", ReferenceEquals(licenseManager.Current, originalLicense)
        && File.ReadAllText(licensePath) == "existing-license" && !Directory.EnumerateFiles(root, "license.lic.*.tmp").Any());
    Check("Hiện lỗi xác thực và cho phép thử lại", licenseVm.IsLicenseImportError && activate.IsEffectivelyEnabled
        && download.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsVisible && t.Text?.StartsWith("Không thể kích hoạt:") == true));

    var dialog = new LicenseWindow { DataContext = mainVm };
    dialog.Show();
    Dispatcher.UIThread.RunJobs();
    var dialogDownload = dialog.GetVisualDescendants().OfType<LicenseDownloadView>().Single();
    Check("Hộp thoại kích hoạt dùng chung link và lệnh tải", dialogDownload.GetVisualDescendants().OfType<TextBox>().Single().Text == link.Text
        && dialogDownload.GetVisualDescendants().OfType<Button>().Single().Command == activate.Command);

    licenseVm.HwidText = "0123-4567-89AB-CDEF-0123-4567-89AB-CDEF";
    licenseVm.LicenseDownloadUrl = "";
    licenseVm.LicenseImportMessage = "";
    licenseVm.LicenseMessageText = LicenseValidator.Validate(Path.Combine(root, "missing.lic")).Message;
    var licenseTabs = dialog.GetVisualDescendants().OfType<TabControl>().Single();
    var scroll = licenseTabs.GetVisualAncestors().OfType<ScrollViewer>().First();
    var activateButton = dialogDownload.GetVisualDescendants().OfType<Button>().Single();
    var linkInput = dialogDownload.GetVisualDescendants().OfType<TextBox>().Single();
    CaptureWindow(dialog, "license-activation.png");
    Check("Ô link và nút tải cùng hàng, cùng chiều cao", linkInput.Bounds.Height == activateButton.Bounds.Height
        && linkInput.Bounds.Height >= 44 && linkInput.Bounds.Y == activateButton.Bounds.Y
        && linkInput.Bounds.Right < activateButton.Bounds.Left);
    var activateLabel = activateButton.GetVisualDescendants().OfType<TextBlock>().Single();
    var labelCenter = activateLabel.TranslatePoint(new Point(activateLabel.Bounds.Width / 2, activateLabel.Bounds.Height / 2), activateButton);
    Check("Chữ Tải và kích hoạt nằm giữa nút", labelCenter is { } center
        && Math.Abs(center.X - activateButton.Bounds.Width / 2) <= 1
        && Math.Abs(center.Y - activateButton.Bounds.Height / 2) <= 1);
    Check("Kích hoạt không cần cuộn trên QRbox", scroll.Extent.Height <= scroll.Viewport.Height + 1);

    // Chạm khoảng trống cạnh chữ, không chỉ chạm đúng nhãn của tab.
    var requestTab = licenseTabs.GetVisualDescendants().OfType<TabItem>().Last();
    var tabPoint = requestTab.TranslatePoint(new Point(16, requestTab.Bounds.Height / 2), dialog)!.Value;
    dialog.MouseDown(tabPoint, MouseButton.Left, RawInputModifiers.None);
    dialog.MouseUp(tabPoint, MouseButton.Left, RawInputModifiers.None);
    CaptureWindow(dialog, "license-request.png");
    Check("Chạm vùng trống trên tab mở được yêu cầu cấp license", licenseTabs.SelectedIndex == 1);
    Check("Form yêu cầu hiện đủ 4 ô và nút gửi, không cần cuộn", licenseTabs.GetVisualDescendants().OfType<TextBox>().Count() == 4
        && licenseTabs.GetVisualDescendants().OfType<Button>().Any(b => b.Command == licenseVm.RequestLicenseCommand)
        && scroll.Extent.Height <= scroll.Viewport.Height + 1);
    licenseTabs.SelectedIndex = 0;
    dialog.Width = 420;
    dialog.Height = 480;
    CaptureWindow(dialog, "license-small.png");
    var exit = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Command == licenseVm.ShutdownAppCommand);
    Check("Nút thoát luôn ngoài vùng cuộn trên màn hình nhỏ", exit.IsEffectivelyVisible
        && !exit.GetVisualAncestors().OfType<ScrollViewer>().Any()
        && exit.TranslatePoint(new Point(), dialog) is { } origin && origin.X >= 0 && origin.Y >= 0
        && origin.X + exit.Bounds.Width <= dialog.ClientSize.Width && origin.Y + exit.Bounds.Height <= dialog.ClientSize.Height);
    dialog.DataContext = null;
    dialog.Close();

    updateType.GetProperty("IsBusy")!.SetValue(updates, true);
    Dispatcher.UIThread.RunJobs();
    Check("Đang tải/cài thì khóa các nút cập nhật", updateButtons.All(button => !button.IsEffectivelyEnabled));
    updateType.GetProperty("IsBusy")!.SetValue(updates, false);
    updateType.GetProperty("CanDownload")!.SetValue(updates, false);
    updateType.GetProperty("CanInstall")!.SetValue(updates, false);
    window.Close();
    Dispatcher.UIThread.RunJobs();
}
catch (Exception ex)
{
    Check("AboutView tạo được và render", false, ex.ToString());
}

static void CaptureWindow(Window window, string fileName)
{
    for (var frame = 0; frame < 3; frame++)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
    var output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/ios-switches"));
    Directory.CreateDirectory(output);
    using var bitmap = window.CaptureRenderedFrame()
        ?? throw new InvalidOperationException("Khong chup duoc anh off-screen.");
    bitmap.Save(Path.Combine(output, fileName), new PngBitmapEncoderOptions());
    Console.WriteLine("  [Shot] " + Path.Combine(output, fileName));
}

static int CountVisuals(Control root)
{
    var count = 1;
    var queue = new Queue<Control>();
    queue.Enqueue(root);

    while (queue.Count > 0)
    {
        var cur = queue.Dequeue();
        foreach (var child in cur.GetVisualChildren().OfType<Control>())
        {
            count++;
            queue.Enqueue(child);
        }
    }

    return count;
}

// ---------------------------------------------------------------
Console.WriteLine("\n========================================");
Console.WriteLine($"  KET QUA: {passed} pass / {failed} fail");
Console.WriteLine("========================================");

return failed == 0 ? 0 : 1;

// Chỉ kiểm tra contract VM/coordinator; không tạo socket hoặc kết nối thiết bị.
internal sealed class TestLicenseHandler : HttpMessageHandler
{
    public TaskCompletionSource<HttpResponseMessage> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        Response.Task.WaitAsync(ct);
}

internal sealed class FakeDeviceConfigurationApplier : IDeviceConfigurationApplier
{
    public int ApplyCount { get; private set; }
    public int PersistCount { get; private set; }
    public AppConfigSnapshot? LastTarget { get; private set; }
    public AppConfigSnapshot? LastRunning { get; private set; }
    public Exception? Failure { get; set; }

    public async Task ApplyAndSaveAsync(AppConfigSnapshot target, AppConfigSnapshot running,
        Func<bool> persist, CancellationToken ct)
    {
        ApplyCount++;
        LastTarget = Clone(target);
        LastRunning = Clone(running);
        // Bảo đảm harness thực sự đợi AsyncRelayCommand qua UI dispatcher.
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        if (Failure is not null) throw Failure;
        PersistCount++;
        if (!persist()) throw new IOException("Mo phong khong luu duoc cau hinh.");
    }

    private static AppConfigSnapshot Clone(AppConfigSnapshot value) =>
        JsonSerializer.Deserialize(
            JsonSerializer.Serialize(value, AppConfigJsonContext.Default.AppConfigSnapshot),
            AppConfigJsonContext.Default.AppConfigSnapshot)!;
}

// Transport giả: không mở thiết bị hay socket; ReadAsync chờ đến khi service đóng phiên.
internal sealed class ConfigScannerTransport : IHandheldScannerTransport
{
    private readonly CancellationTokenSource _closed = new();
    public bool FailOpen { get; init; }
    public volatile bool Opened;
    public volatile bool Disposed;

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailOpen) return Task.FromException(new IOException("Fake scanner transport failed to open."));
        Opened = true;
        return Task.CompletedTask;
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
        await Task.Delay(Timeout.InfiniteTimeSpan, linked.Token);
        return 0;
    }

    public void Dispose()
    {
        if (Disposed) return;
        Disposed = true;
        _closed.Cancel();
        _closed.Dispose();
    }
}
