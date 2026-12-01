using System.Diagnostics;
using System.Reflection;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassLibraryMT.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TanTienQR.Models;
using TanTienQR.Services;
using TanTienQR.Views;
using ShapePath = Avalonia.Controls.Shapes.Path;

// Kiểm thử UI ngoài màn hình: không khởi động host, worker thiết bị hoặc WebView2.
// Giữ object WebView thật ngoài cây visual để kiểm tra identity/Source: chỉ
// IsVisible=false vẫn tạo WebView2 khi attach. Thay vùng native bằng nhãn fixture.
// Việc giữ native adapter cần smoke trên Windows có WebView2 thực tế.
internal static class Program
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int _passed;
    private static int _failed;

    private static int Main(string[] args)
    {
        try
        {
            AppBuilder.Configure<TanTienQR.App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .UseSkia().WithInterFont().SetupWithoutStarting();
            var sandbox = Path.Combine(Path.GetTempPath(), "VisionF-PlcCameraUi-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(sandbox);
            var output = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(sandbox, "screenshots");
            Directory.CreateDirectory(output);
            using var host = BuildHost(sandbox);
            var main = host.Services.GetRequiredService(typeof(TanTienQR.App).Assembly
                .GetType("TanTienQR.ViewModels.MainViewModel", true)!);
            host.Services.GetRequiredService<ISessionContext>().SignIn(new UserAccount
            {
                Id = 1, Username = "plc-ui-fixture", DisplayName = "Kiểm thử PLC", RoleValue = (int)UserRole.Developer,
            });
            Set(main, "IsLoginOverlayVisible", false);
            Set(main, "CurrentSection", AppSection.PlcSettings);
            var plc = Get<object>(main, "PlcSettings");
            Set(plc, "IsCameraWebEnabled", false);
            Get<ICommand>(plc, "AddParameterCommand").Execute(null);

            var view = new PlcSettingsView { DataContext = main };
            var browser = DetachNativeCamera(view);
            var tab = new LazyTabHost { Content = view };
            var root = new Grid { RowDefinitions = new RowDefinitions("54,*") };
            root.Children.Add(new TextBlock { Text = "Khung cửa sổ kiểm thử", FontSize = 20 });
            Grid.SetRow(tab, 1);
            root.Children.Add(tab);
            var window = new Window { Width = 1360, Height = 820, Content = root };
            window.Show();
            Pump(window);

            var panel = view.FindControl<Border>("CameraPanel")!;
            var originalParent = panel.Parent;
            var fullscreen = view.FindControl<Button>("CameraFullscreenButton")!;
            var label = view.FindControl<TextBlock>("CameraFullscreenLabel")!;
            var footer = view.FindControl<Border>("CameraRecipeFooter")!;
            var originalSource = browser.Source;
            var originalRootCount = root.Children.Count;
            var originalSize = panel.Bounds.Size;
            Check(label.Text == "Phóng to", "Nút camera dùng nhãn Phóng to");
            Check(!view.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "Mở trình duyệt"),
                "Trang PLC không còn nút mở trình duyệt ngoài");
            CheckIcons(view, plc);
            Capture(window, output, "plc-normal");

            void Toggle() { fullscreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(window); }
            void IsRestored(string reason)
            {
                Check(!Get<bool>(view, "IsCameraFullscreen") && ReferenceEquals(panel.Parent, originalParent)
                    && root.Children.Count == originalRootCount, reason + ": camera trở về đúng parent, không sót overlay");
                Check(window.WindowState == WindowState.Normal && label.Text == "Phóng to" && footer.IsVisible
                    && Grid.GetColumn(panel) == 1 && Grid.GetRowSpan(panel) == 1,
                    reason + ": khôi phục trạng thái cửa sổ, nhãn, footer và vị trí cột");
                Check(ReferenceEquals(browser, view.FindControl<NativeWebView>("CameraBrowser"))
                    && browser.Source == originalSource, reason + ": giữ nguyên WebView và Source");
            }

            Toggle();
            Check(Get<bool>(view, "IsCameraFullscreen") && window.WindowState == WindowState.FullScreen,
                "Bấm Phóng to chuyển cửa sổ thường sang FullScreen thật");
            Check(ReferenceEquals(panel.Parent, root) && Grid.GetRowSpan(panel) == root.RowDefinitions.Count
                && root.Children.Count == originalRootCount + 1 && panel.ZIndex < 1000,
                "Camera phủ toàn root Grid và vẫn ở dưới lớp đăng nhập");
            Check(panel.Bounds.Width >= root.Bounds.Width - 1 && panel.Bounds.Height >= root.Bounds.Height - 1,
                "Camera chiếm trọn chiều rộng và chiều cao cửa sổ");
            Check(label.Text == "Thu nhỏ" && !footer.IsVisible && fullscreen.Bounds.Height >= 34,
                "Toàn màn giữ nút Thu nhỏ đủ cao và ẩn thao tác ghi PLC");
            Check(ReferenceEquals(panel.DataContext, main), "Binding camera giữ ViewModel khi đổi logical parent");
            Capture(window, output, "plc-camera-fullscreen");
            Toggle();
            IsRestored("Nút Thu nhỏ");
            Check(Math.Abs(panel.Bounds.Width - originalSize.Width) <= 1
                && Math.Abs(panel.Bounds.Height - originalSize.Height) <= 1, "Thu nhỏ khôi phục kích thước bố cục PLC");

            foreach (var key in new[] { Key.Escape, Key.F11 })
            {
                Toggle();
                var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
                fullscreen.RaiseEvent(e);
                Pump(window);
                Check(e.Handled, key + " được camera xử lý trước phím tắt cửa sổ");
                IsRestored(key.ToString());
            }

            Toggle();
            tab.IsVisible = false;
            Pump(window);
            IsRestored("Ẩn tab host");
            tab.IsVisible = true;
            Pump(window);

            Toggle();
            Set(main, "CurrentSection", AppSection.Info);
            Pump(window);
            IsRestored("Đổi tab qua ViewModel");
            Set(main, "CurrentSection", AppSection.PlcSettings);
            Set(plc, "IsCameraWebEnabled", false);

            Toggle();
            Set(main, "IsLoginOverlayVisible", true);
            Pump(window);
            IsRestored("Hiện đăng nhập");
            Toggle();
            Check(!Get<bool>(view, "IsCameraFullscreen"), "Không phóng camera khi overlay đăng nhập đang hiện");
            Set(main, "IsLoginOverlayVisible", false);

            Toggle();
            tab.Content = null;
            Pump(window);
            IsRestored("View bị detach");
            tab.Content = view;
            Pump(window);

            for (var i = 0; i < 3; i++) { Toggle(); Toggle(); }
            IsRestored("Bật/tắt lặp");

            Toggle();
            window.Content = null;
            Pump(window);
            IsRestored("Tháo toàn bộ root khi camera đang phóng");
            window.Content = root;
            Pump(window);

            Toggle();
            root.Children.Remove(tab);
            Pump(window);
            root.Children.Add(tab);
            Pump(window);
            IsRestored("Tháo ancestor của PLC view");

            // Detach rồi attach lại trước khi dispatcher chạy cleanup: lần
            // zoom mới không được callback cũ đóng nhầm (guard generation).
            Toggle();
            tab.Content = null;
            tab.Content = view;
            fullscreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            fullscreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            Check(Get<bool>(view, "IsCameraFullscreen"),
                "Callback detach cũ không đóng lần zoom mới vừa mở");
            Toggle();
            IsRestored("Zoom mới sau detach nhanh");

            Toggle();
            EventHandler<WindowClosingEventArgs> cancelClose = (_, e) => e.Cancel = true;
            window.Closing += cancelClose;
            window.Close();
            Pump(window);
            Check(window.IsVisible, "Fixture hủy đóng giữ cửa sổ hoạt động");
            IsRestored("Hủy đóng cửa sổ");
            window.Closing -= cancelClose;
            Capture(window, output, "plc-restored");

            window.WindowState = WindowState.Maximized;
            Pump(window);
            Toggle(); Toggle();
            Check(window.WindowState == WindowState.Maximized,
                "Giữ đúng Maximized khi đó là trạng thái trước khi phóng camera");
            Toggle();
            window.Close();
            Pump();
            Check(!Get<bool>(view, "IsCameraFullscreen") && ReferenceEquals(panel.Parent, originalParent),
                "Đóng cửa sổ không để lại panel mồ côi hoặc trạng thái toàn màn");
            CheckMainWindowKeys(main, output);
            Console.WriteLine($"Kết quả: {_passed} đạt, {_failed} lỗi. Ảnh: {output}");
            return _failed == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static NativeWebView DetachNativeCamera(PlcSettingsView view)
    {
        var browser = view.FindControl<NativeWebView>("CameraBrowser")!;
        var cameraHost = (Panel)browser.Parent!;
        // Giữ Source binding khi object bị tháo khỏi cây logical/visual.
        browser.DataContext = view.DataContext;
        cameraHost.Children.Remove(browser);
        cameraHost.Children.Add(new TextBlock
        {
            Text = "CAMERA · FIXTURE GIAO DIỆN\nWebView2 không khởi tạo trong kiểm thử headless",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            FontSize = 16,
            Foreground = Brushes.SlateGray,
        });
        return browser;
    }

    private static void CheckMainWindowKeys(object main, string output)
    {
        var view = new PlcSettingsView { DataContext = main };
        var browser = DetachNativeCamera(view);
        var tab = new LazyTabHost { Content = view };
        var root = new Grid { RowDefinitions = new RowDefinitions("54,*") };
        root.Children.Add(new TextBlock { Text = "MainWindow · kiểm tra ưu tiên phím camera", FontSize = 20 });
        Grid.SetRow(tab, 1);
        root.Children.Add(tab);
        // Dùng đúng lớp MainWindow và OnKeyDown sản phẩm. Thay nội dung bằng
        // fixture trước Show để không khởi tạo native view hoặc vm.Start/worker.
        // DataContext chỉ đặt tại view: MainWindow.OnOpened vẫn đồng bộ cờ F11.
        var window = new MainWindow { Content = root };
        window.Show();
        Pump(window);
        var fullscreen = view.FindControl<Button>("CameraFullscreenButton")!;
        var originalSource = browser.Source;
        foreach (var key in new[] { Key.Escape, Key.F11 })
        {
            window.SetFullScreen(true);
            Pump(window);
            fullscreen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(window);
            Check(Get<bool>(view, "IsCameraFullscreen"), "MainWindow: Phóng to camera khi cửa sổ đã FullScreen");
            var cameraKey = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
            fullscreen.RaiseEvent(cameraKey);
            Pump(window);
            Check(cameraKey.Handled && !Get<bool>(view, "IsCameraFullscreen")
                && window.WindowState == WindowState.FullScreen,
                "MainWindow: " + key + " đầu tiên chỉ thoát camera và giữ FullScreen ban đầu");
            var windowKey = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
            fullscreen.RaiseEvent(windowKey);
            Pump(window);
            Check(windowKey.Handled && window.WindowState == WindowState.Maximized,
                "MainWindow: " + key + " kế tiếp mới chuyển cửa sổ sang Maximized");
            Check(browser.Source == originalSource, "MainWindow: " + key + " không đổi Source camera");
        }
        Capture(window, output, "plc-mainwindow-restored");
        window.Close();
        Pump();
    }

    private static void CheckIcons(PlcSettingsView view, object plc)
    {
        Button CommandButton(string name) => view.GetVisualDescendants().OfType<Button>()
            .Single(x => ReferenceEquals(x.Command, Get<ICommand>(plc, name)));
        foreach (var (command, geometry) in new[]
        {
            ("ReadSelectedCommand", "Icon.PlcDownload"),
            ("WriteSelectedCommand", "Icon.PlcUpload"),
            ("EditSelectedCommand", "Icon.PlcEdit"),
        })
        {
            var path = CommandButton(command).GetVisualDescendants().OfType<ShapePath>().Single();
            Check(ReferenceEquals(path.Data, view.Resources[geometry]) && path.Stroke is not null
                && path.StrokeThickness > 0 && path.Bounds.Width >= 12 && path.Bounds.Height >= 12,
                command + ": dùng icon nét cục bộ đúng chức năng và có kích thước nhìn thấy");
        }
        foreach (var command in new[] { "AddParameterCommand", "ApplyAndSaveRecipeCommand" })
        {
            var path = CommandButton(command).GetVisualDescendants().OfType<ShapePath>().Single();
            Check(path.Stroke is ISolidColorBrush { Color: var color } && color == Colors.White
                && path.StrokeThickness >= 1.8, command + ": icon Plus/Check có nét trắng thực sự");
        }
    }

    private static IHost BuildHost(string root)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Config:BasePath"] = root, ["Camera:Ip"] = "127.0.0.1", ["Camera:Port"] = "1",
            ["Plc:Enabled"] = "false", ["Plc:Ip"] = "127.0.0.1", ["Plc:Port"] = "1",
            ["Scanner:Enabled"] = "false", ["Web:Enabled"] = "false", ["Checkee:Enabled"] = "false",
            ["Print:Enabled"] = "false", ["Print:Remote:Enabled"] = "false", ["PoServer:Enabled"] = "false",
            ["MultiConnect:Enabled"] = "false", ["Po:BaseUrl"] = "http://127.0.0.1:1",
            ["Po:DbRoot"] = Path.Combine(root, "po"), ["Auth:DbPath"] = Path.Combine(root, "users.db"),
            ["Scans:DbPath"] = Path.Combine(root, "scans.db"), ["PlcSettings:DbPath"] = Path.Combine(root, "plc.db"),
            ["Logging:Sqlite:Path"] = Path.Combine(root, "app.db"),
            ["ManualActivation:HistoryPath"] = Path.Combine(root, "manual-activation.db"),
            ["Checkee:AuditLogPath"] = Path.Combine(root, "checkee-audit.jsonl"),
        });
        builder.Logging.ClearProviders();
        builder.Services.AddTanTienServices(builder.Configuration);
        return builder.Build();
    }

    private static T Get<T>(object source, string property) =>
        (T)source.GetType().GetProperty(property, Instance)!.GetValue(source)!;
    private static void Set(object source, string property, object value) =>
        source.GetType().GetProperty(property, Instance)!.SetValue(source, value);
    private static void Check(bool ok, string label)
    {
        if (ok) _passed++; else _failed++;
        Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {label}");
    }
    private static void Pump(Window? window = null)
    {
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 80)
        {
            Dispatcher.UIThread.RunJobs();
            window?.UpdateLayout();
            Thread.Sleep(5);
        }
    }
    private static void Capture(Window window, string output, string name)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
