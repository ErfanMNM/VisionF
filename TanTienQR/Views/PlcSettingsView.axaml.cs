using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TanTienQR.ViewModels;
using TanTienQR.Services;

namespace TanTienQR.Views;

/// <summary>
/// Tab "Chỉnh PLC": webview xem camera + bảng tham số PLC + khung recipe.
///
/// <c>NativeWebView</c> dùng engine native của hệ điều hành (WebView2 trên
/// Windows) nên không cần nhúng Chromium — nhẹ hơn nhiều so với CefSharp.
/// </summary>
public partial class PlcSettingsView : UserControl
{
    private Grid? _cameraFullscreenRoot;
    private Window? _cameraFullscreenWindow;
    private LazyTabHost? _cameraFullscreenTabHost;
    private MainViewModel? _cameraFullscreenViewModel;
    private WindowState _cameraPreviousWindowState;
    private int _cameraPanelIndex;
    private int _cameraFullscreenGeneration;
    private bool _isViewDetached;

    public PlcSettingsView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnNumericInputPointerPressed,
            RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void OnContentSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        // Sau thanh bên, QRbox còn khoảng 1.016 px cho cả bảng và camera.
        ParameterPanel.Width = Math.Clamp(e.NewSize.Width * 0.60, 536, 780);
    }

    private void OnAddParameterClick(object? sender, RoutedEventArgs e) =>
        ParameterScroll.ScrollToHome();

    private void OnRequestDelete(object? sender, RoutedEventArgs e) => DeletePrompt.IsVisible = true;

    private void OnDismissDelete(object? sender, RoutedEventArgs e) => DeletePrompt.IsVisible = false;

    /// <summary>Camera đang phủ toàn bộ cửa sổ, dùng chính WebView hiện tại.</summary>
    internal bool IsCameraFullscreen => _cameraFullscreenRoot is not null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (IsCameraFullscreen && (change.Property == DataContextProperty
            || (change.Property == IsVisibleProperty && !IsVisible)))
        {
            RequestCameraFullscreenExit();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isViewDetached = false;
        base.OnAttachedToVisualTree(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isViewDetached = true;
        // Parent có thể đang duyệt các visual con để detach. Không được sửa
        // root.Children ngay trong vòng duyệt đó (camera là sibling của view).
        DeferCameraFullscreenExit();
        base.OnDetachedFromVisualTree(e);
    }

    private void RequestCameraFullscreenExit()
    {
        if (_isViewDetached)
        {
            DeferCameraFullscreenExit();
        }
        else
        {
            ExitCameraFullscreen();
        }
    }

    private void DeferCameraFullscreenExit()
    {
        if (_cameraFullscreenWindow is not { } window)
        {
            return;
        }

        var generation = _cameraFullscreenGeneration;
        Dispatcher.UIThread.Post(() =>
        {
            // Callback của lần zoom trước không được đóng lần zoom vừa mở lại.
            if (IsCameraFullscreen && generation == _cameraFullscreenGeneration)
            {
                ExitCameraFullscreen(restoreWindowState: window.IsVisible);
            }
        });
    }

    /// <summary>Chạm hoặc focus ô giá trị số sẽ mở đúng keypad PLC.</summary>
    private void OpenNumericKeypad(object? sender)
    {
        if (sender is TextBox { DataContext: PlcParamRowViewModel { IsNumericType: true } row })
        {
            var command = ViewModel?.PlcSettings.OpenKeypadCommand;
            if (command?.CanExecute(row) == true)
            {
                command.Execute(row);
            }
        }
    }

    private void OnNumericInputGotFocus(object? sender, RoutedEventArgs e) => OpenNumericKeypad(sender);

    private void OnFloatInputGotFocus(object? sender, RoutedEventArgs e)
    {
        // Float dùng keyboard số toàn cục; không để keypad số nguyên che cùng lúc.
        ViewModel?.PlcSettings.CloseKeypadCommand.Execute(null);
    }

    private void OnNumericInputPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source)
        {
            // Chọn dòng trước khi nút hoặc ô nhập nhận sự kiện chạm.
            var item = source.GetSelfAndVisualAncestors().OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("param"));
            if (item?.DataContext is PlcParamRowViewModel row && ViewModel is { } vm
                && !ReferenceEquals(vm.PlcSettings.SelectedRow, row))
                vm.PlcSettings.SelectRowCommand.Execute(row);

            var textBox = source as TextBox ?? source.FindAncestorOfType<TextBox>();
            if (textBox?.Tag is KeyboardService.PlcKeypadTag)
            {
                OpenNumericKeypad(textBox);
            }
        }
    }

    private void OnNumericInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel?.PlcSettings.Keypad.Commit();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Tải lại trang camera (khi trang trắng hoặc lỗi thì điều hướng lại từ đầu).
    /// </summary>
    private void OnReloadCameraClick(object? sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm is null)
        {
            return;
        }

        var uri = vm.PlcSettings.CameraMonitorUri;
        if (uri.AbsoluteUri == "about:blank")
        {
            return;
        }

        if (CameraBrowser.Source is null || CameraBrowser.Source.AbsoluteUri == "about:blank")
        {
            CameraBrowser.Navigate(uri);
        }
        else
        {
            CameraBrowser.Refresh();
        }
    }

    /// <summary>
    /// Phóng camera lên toàn màn hình / trả lại bố cục PLC.
    /// Header giữ nút thu nhỏ ngoài vùng native để luôn thao tác được.
    /// </summary>
    private void OnCameraFullscreenClick(object? sender, RoutedEventArgs e)
    {
        if (IsCameraFullscreen)
        {
            ExitCameraFullscreen();
            return;
        }

        // MainWindow dùng Grid làm lớp gốc; không tạo cửa sổ/WebView thứ hai.
        if (TopLevel.GetTopLevel(this) is not Window { Content: Grid root } window
            || CameraPanel.Parent != PlcContent
            || ViewModel is { IsLoginOverlayVisible: true })
        {
            return;
        }

        _cameraFullscreenRoot = root;
        _cameraFullscreenWindow = window;
        _cameraFullscreenGeneration++;
        _cameraPreviousWindowState = window.WindowState;
        _cameraPanelIndex = PlcContent.Children.IndexOf(CameraPanel);
        _cameraFullscreenTabHost = this.FindAncestorOfType<LazyTabHost>();
        _cameraFullscreenViewModel = ViewModel;

        // Giữ binding ổn định khi panel đổi logical parent trong cùng cửa sổ.
        CameraPanel.DataContext = DataContext;
        CameraRecipeFooter.IsVisible = false;
        SetCameraFullscreenPresentation(true);

        // API WebView 12 giữ native adapter sống khi đổi parent; nếu không có
        // scope này, thao tác detach sẽ hủy trang/session camera đang xem.
        using (CameraBrowser.BeginReparenting())
        {
            PlcContent.Children.Remove(CameraPanel);
            Grid.SetRow(CameraPanel, 0);
            Grid.SetColumn(CameraPanel, 0);
            Grid.SetRowSpan(CameraPanel, Math.Max(1, root.RowDefinitions.Count));
            Grid.SetColumnSpan(CameraPanel, Math.Max(1, root.ColumnDefinitions.Count));
            CameraPanel.ZIndex = 900; // Overlay đăng nhập của MainWindow là 1000.
            CameraPanel.CornerRadius = new CornerRadius(0);
            root.Children.Add(CameraPanel);
        }

        window.AddHandler(KeyDownEvent, OnCameraFullscreenKeyDown, RoutingStrategies.Tunnel);
        window.Closing += OnCameraWindowClosing;
        window.Closed += OnCameraWindowClosed;
        if (_cameraFullscreenTabHost is { } tabHost)
        {
            tabHost.PropertyChanged += OnCameraTabPropertyChanged;
        }
        if (_cameraFullscreenViewModel is { } vm)
        {
            vm.PropertyChanged += OnCameraViewModelPropertyChanged;
        }

        window.WindowState = WindowState.FullScreen;
        CameraFullscreenButton.Focus();
    }

    private void ExitCameraFullscreen(bool restoreWindowState = true)
    {
        if (_cameraFullscreenRoot is not { } root
            || _cameraFullscreenWindow is not { } window)
        {
            return;
        }

        // Xóa trạng thái trước khi đổi cây visual để tránh dọn dẹp lặp.
        _cameraFullscreenRoot = null;
        _cameraFullscreenWindow = null;
        window.RemoveHandler(KeyDownEvent, OnCameraFullscreenKeyDown);
        window.Closing -= OnCameraWindowClosing;
        window.Closed -= OnCameraWindowClosed;
        if (_cameraFullscreenTabHost is { } tabHost)
        {
            tabHost.PropertyChanged -= OnCameraTabPropertyChanged;
            _cameraFullscreenTabHost = null;
        }
        if (_cameraFullscreenViewModel is { } vm)
        {
            vm.PropertyChanged -= OnCameraViewModelPropertyChanged;
            _cameraFullscreenViewModel = null;
        }

        using (CameraBrowser.BeginReparenting())
        {
            root.Children.Remove(CameraPanel);
            Grid.SetRow(CameraPanel, 0);
            Grid.SetColumn(CameraPanel, 1);
            Grid.SetRowSpan(CameraPanel, 1);
            Grid.SetColumnSpan(CameraPanel, 1);
            CameraPanel.ClearValue(ZIndexProperty);
            CameraPanel.ClearValue(Border.CornerRadiusProperty);
            PlcContent.Children.Insert(Math.Min(_cameraPanelIndex, PlcContent.Children.Count), CameraPanel);
        }
        CameraPanel.ClearValue(DataContextProperty);
        CameraRecipeFooter.IsVisible = true;
        SetCameraFullscreenPresentation(false);
        if (restoreWindowState)
        {
            window.WindowState = _cameraPreviousWindowState;
        }
    }

    private void SetCameraFullscreenPresentation(bool fullscreen)
    {
        CameraExpandIcon.IsVisible = !fullscreen;
        CameraRestoreIcon.IsVisible = fullscreen;
        CameraFullscreenLabel.Text = fullscreen ? "Thu nhỏ" : "Phóng to";
        ToolTip.SetTip(CameraFullscreenButton, fullscreen
            ? "Thu nhỏ camera (Esc)" : "Phóng to camera toàn màn hình");
    }

    private void OnCameraFullscreenKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F11)
        {
            RequestCameraFullscreenExit();
            e.Handled = true;
        }
    }

    private void OnCameraTabPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && _cameraFullscreenTabHost is { IsVisible: false })
        {
            RequestCameraFullscreenExit();
        }
    }

    private void OnCameraViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if ((e.PropertyName == nameof(MainViewModel.IsPlcSettingsVisible)
                && _cameraFullscreenViewModel is { IsPlcSettingsVisible: false })
            || (e.PropertyName == nameof(MainViewModel.IsLoginOverlayVisible)
                && _cameraFullscreenViewModel is { IsLoginOverlayVisible: true }))
        {
            RequestCameraFullscreenExit();
        }
    }

    private void OnCameraWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        // Closing xảy ra trước khi cửa sổ bắt đầu detach toàn bộ visual tree.
        ExitCameraFullscreen();
    }

    private void OnCameraWindowClosed(object? sender, EventArgs e)
    {
        // Dự phòng đường đóng native không phát Closing; chờ traversal kết thúc.
        DeferCameraFullscreenExit();
    }

    private void OnCameraNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        // Không cần xử lý thêm: trạng thái đã hiển thị qua thông báo chung.
    }

    private void OnCameraNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        // Không cần xử lý thêm: trạng thái đã hiển thị qua thông báo chung.
    }
}
