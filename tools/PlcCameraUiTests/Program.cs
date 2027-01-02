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
using ClassLibraryMT.Plc;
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

            var view = new PlcSettingsView { DataContext = main, Background = new SolidColorBrush(Color.Parse("#F5F8FB")) };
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
            CheckTouchLayout(window, view, plc, output);
            CheckEditor(host.Services.GetRequiredService<IPlcSettingsService>(), output);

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
            Text = "Xem trước camera",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            FontSize = 16,
            Foreground = Brushes.SlateGray,
        });
        return browser;
    }

    private static void CheckTouchLayout(Window window, PlcSettingsView view, object plc, string output)
    {
        // Trừ 232 px thanh bên và khoảng 120 px cho hai hàng điều hướng của QRbox.
        var originalWidth = window.Width;
        var originalHeight = window.Height;
        window.Width = 1048;
        window.Height = 734;
        Pump(window);
        Capture(view, output, "plc-draft-qrbox");
        var keyboard = Get<TanTienQR.ViewModels.VirtualKeyboardViewModel>(view.DataContext!, "Keyboard");
        keyboard.IsVisible = true;
        window.Height = 350;
        Pump(window);
        Check(view.FindControl<ScrollViewer>("ParameterScroll")!.Bounds.Height >= 150,
            "Bảng vẫn cuộn và nhập được khi bàn phím ảo chiếm nửa màn hình");
        keyboard.IsVisible = false;
        window.Height = 734;
        Pump(window);
        var drafts = Get<System.Collections.IList>(plc, "DraftRows");
        drafts.Clear();
        var rows = Get<System.Collections.IList>(plc, "ParameterRows");
        var rowType = rows.GetType().GetGenericArguments()[0];
        void Add(string name, string address, PlcValueType type, string current, string input)
        {
            var parameter = new PlcParameter { Id = rows.Count + 1, Name = name, Address = address,
                ValueType = type, AccessMode = PlcAccessMode.ReadWrite };
            var row = Activator.CreateInstance(rowType, parameter)!;
            Set(row, "CurrentValue", current);
            Set(row, "InputValue", input);
            rows.Add(row);
        }
        Add("Trễ camera", "D100", PlcValueType.Int16, "120", "125");
        Add("Thời gian đẩy", "D102", PlcValueType.Int32, "350", "350");
        Add("Cảm biến", "D105.02", PlcValueType.Bool, "ON", "true");
        Add("Tốc độ băng tải", "D110", PlcValueType.Int16, "80", "80");
        Add("Độ trễ tín hiệu", "D112", PlcValueType.Int16, "40", "40");
        Set(plc, "StatusMessage", "Đã cập nhật 5 ô nhớ từ PLC.");
        Get<ICommand>(plc, "SelectRowCommand").Execute(rows[0]);
        Pump(window);
        Capture(view, output, "plc-touch-qrbox");
        var controls = view.GetVisualDescendants().OfType<Button>()
            .Where(button => button.Classes.Contains("iconbtn") && button.IsEffectivelyVisible).ToArray();
        Check(controls.Length >= 15 && controls.All(button => button.Bounds.Height >= 48 && button.Bounds.Width >= 48),
            "Vùng chạm các nút trên QRbox đạt ít nhất 48 × 48");
        var step = controls.First(button => Equals(button.Content, "+") && ReferenceEquals(button.DataContext, rows[1]));
        var center = step.TranslatePoint(new Point(step.Bounds.Width / 2, step.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Pump(window);
        Check(ReferenceEquals(Get<object>(plc, "SelectedRow"), rows[1]) && Get<string>(rows[1]!, "InputValue") == "351"
            && Get<string>(rows[0]!, "InputValue") == "125", "Chạm tăng giá trị chọn đúng ô nhớ và giữ nguyên dòng trước");
        Get<ICommand>(plc, "OpenKeypadCommand").Execute(rows[1]);
        Pump(window);
        Capture(view, output, "plc-keypad-qrbox");
        Get<ICommand>(plc, "CloseKeypadCommand").Execute(null);
        var prompt = view.FindControl<Border>("DeletePrompt")!;
        controls.First(button => Equals(ToolTip.GetTip(button), "Xóa ô nhớ")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window);
        Check(prompt.IsEffectivelyVisible && rows.Count == 5, "Chạm thùng rác chỉ mở xác nhận xóa");
        prompt.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Hủy"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window);
        Check(!prompt.IsVisible && rows.Count == 5, "Hủy xóa giữ nguyên danh sách ô nhớ");
        var toggle = Get<ICommand>(plc, "ToggleParameterPanelCommand");
        toggle.Execute(null);
        Pump(window);
        Check(view.FindControl<Border>("CameraPanel")!.Bounds.Width >= 1000
            && view.FindControl<Border>("CameraRecipeFooter")!.Bounds.Height == 0,
            "Chỉ xem camera dùng hết vùng làm việc và ẩn thao tác recipe");
        toggle.Execute(null);
        window.Width = originalWidth;
        window.Height = originalHeight;
        Pump(window);
    }

    private static void CheckEditor(IPlcSettingsService service, string output)
    {
        var type = typeof(PlcParamEditWindow).Assembly.GetType("TanTienQR.ViewModels.PlcParamEditViewModel", true)!;
        var parameter = new PlcParameter { Id = 1, Name = "Trễ camera", Address = "D100", SortOrder = 2,
            ValueType = PlcValueType.Int16, AccessMode = PlcAccessMode.ReadWrite };
        var dialog = new PlcParamEditWindow { DataContext = Activator.CreateInstance(type, service, parameter) };
        dialog.Show();
        Pump(dialog);
        var buttons = dialog.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("editAction")).ToList();
        Check(buttons.Count == 4 && buttons.All(button => button.Bounds.Width >= 48 && button.Bounds.Height >= 48),
            "Nút lưu, hủy và thay đổi thứ tự trong hộp thoại sửa có vùng chạm ít nhất 48 × 48");
        Capture(dialog, output, "plc-edit");
        dialog.Close();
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
    private static void Capture(Control window, string output, string name)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height), new Vector(96, 96));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
