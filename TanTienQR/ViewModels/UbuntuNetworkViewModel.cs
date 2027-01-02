using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TanTienQR.Services;

namespace TanTienQR.ViewModels;

public sealed partial class UbuntuNetworkViewModel : ObservableObject
{
    private readonly IUbuntuNetworkService _networkService;

    public UbuntuNetworkViewModel(IUbuntuNetworkService networkService)
    {
        _networkService = networkService;
    }

    public bool IsSupported => _networkService.IsSupported;

    public ObservableCollection<NetworkDevice> WifiDevices { get; } = [];
    public ObservableCollection<NetworkDevice> EthernetDevices { get; } = [];
    public ObservableCollection<WifiAccessPoint> AvailableNetworks { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshDevicesCommand))]
    [NotifyCanExecuteChangedFor(nameof(ScanWifiCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConnectWifiCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReloadEthernetSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIpv4SettingsCommand))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanWifiCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConnectWifiCommand))]
    private NetworkDevice? selectedWifiDevice;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectWifiCommand))]
    private WifiAccessPoint? selectedAccessPoint;

    [ObservableProperty]
    private string wifiPassword = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReloadEthernetSettingsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIpv4SettingsCommand))]
    private NetworkDevice? selectedEthernetDevice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStaticConfiguration))]
    [NotifyCanExecuteChangedFor(nameof(ApplyIpv4SettingsCommand))]
    private bool useDhcp = true;

    [ObservableProperty]
    private string addressCidr = string.Empty;

    [ObservableProperty]
    private string gateway = string.Empty;

    [ObservableProperty]
    private string dnsAddresses = string.Empty;

    [ObservableProperty]
    private string currentAddress = string.Empty;

    [ObservableProperty]
    private string currentGateway = string.Empty;

    [ObservableProperty]
    private string currentDnsAddresses = string.Empty;

    [ObservableProperty]
    private string statusMessage = "Nhấn Làm mới để tải các cổng mạng.";

    [ObservableProperty]
    private bool hasError;

    public bool IsStaticConfiguration
    {
        get => !UseDhcp;
        set => UseDhcp = !value;
    }

    partial void OnSelectedWifiDeviceChanged(NetworkDevice? oldValue, NetworkDevice? newValue)
    {
        if (oldValue?.InterfaceName == newValue?.InterfaceName) return;

        AvailableNetworks.Clear();
        SelectedAccessPoint = null;
    }

    partial void OnSelectedAccessPointChanged(WifiAccessPoint? value) => WifiPassword = string.Empty;

    partial void OnSelectedEthernetDeviceChanged(NetworkDevice? value)
    {
        if (value is not null && !IsBusy)
            _ = LoadEthernetSettingsForSelectionAsync(value);
    }

    [RelayCommand(CanExecute = nameof(CanRefreshDevices))]
    private async Task RefreshDevicesAsync()
    {
        await RunNetworkOperationAsync("Đang tìm thiết bị mạng…", async () =>
        {
            var devices = await _networkService.GetDevicesAsync();
            WifiDevices.Clear();
            EthernetDevices.Clear();

            foreach (var device in devices)
            {
                if (device.Type.Equals("wifi", StringComparison.OrdinalIgnoreCase))
                    WifiDevices.Add(device);
                else if (device.Type.Equals("ethernet", StringComparison.OrdinalIgnoreCase))
                    EthernetDevices.Add(device);
            }

            SelectedWifiDevice = WifiDevices.FirstOrDefault(device => device.IsConnected) ?? WifiDevices.FirstOrDefault();
            SelectedEthernetDevice = EthernetDevices.FirstOrDefault();

            if (SelectedEthernetDevice is not null)
                await LoadEthernetSettingsAsync(SelectedEthernetDevice);

            StatusMessage = $"{WifiDevices.Count} bộ điều hợp Wi-Fi  ·  {EthernetDevices.Count} cổng Ethernet";
            if (WifiDevices.Count == 0 && EthernetDevices.Count == 0)
                StatusMessage = "Không tìm thấy Wi-Fi hoặc Ethernet do NetworkManager quản lý.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanScanWifi))]
    private async Task ScanWifiAsync()
    {
        var device = SelectedWifiDevice;
        if (device is null) return;

        await RunNetworkOperationAsync("Đang quét Wi-Fi…", async () =>
        {
            var networks = await _networkService.ScanWifiAsync(device.InterfaceName);
            AvailableNetworks.Clear();
            foreach (var network in networks)
                AvailableNetworks.Add(network);
            SelectedAccessPoint = AvailableNetworks.FirstOrDefault();
            StatusMessage = networks.Count == 0
                ? $"Không tìm thấy Wi-Fi gần đây trên {device.InterfaceName}."
                : $"Tìm thấy {networks.Count} mạng Wi-Fi trên {device.InterfaceName}.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanConnectWifi))]
    private async Task ConnectWifiAsync()
    {
        var device = SelectedWifiDevice;
        var accessPoint = SelectedAccessPoint;
        if (IsBusy || device is null || accessPoint is null) return;

        var password = WifiPassword;
        try
        {
            await RunNetworkOperationAsync($"Đang kết nối với {accessPoint.Ssid}…", async () =>
            {
                try
                {
                    await _networkService.ConnectWifiAsync(device.InterfaceName, accessPoint, password);
                    StatusMessage = $"Đã gửi yêu cầu kết nối tới Wi-Fi '{accessPoint.Ssid}'.";
                }
                finally
                {
                    await RefreshDeviceStatusAsync(device);
                }
            });
        }
        finally
        {
            WifiPassword = string.Empty;
        }
    }

    [RelayCommand(CanExecute = nameof(CanReloadEthernetSettings))]
    private Task ReloadEthernetSettingsAsync()
    {
        if (SelectedEthernetDevice is not { } device) return Task.CompletedTask;
        return LoadEthernetSettingsForSelectionAsync(device);
    }

    [RelayCommand(CanExecute = nameof(CanApplyIpv4Settings))]
    private async Task ApplyIpv4SettingsAsync()
    {
        if (IsBusy || SelectedEthernetDevice is not { } device) return;

        if (!UseDhcp && !UbuntuIpv4SettingsValidator.TryValidateStatic(
                AddressCidr, Gateway, DnsAddresses, out var validationError))
        {
            HasError = true;
            StatusMessage = validationError;
            return;
        }

        await RunNetworkOperationAsync("Đang áp dụng cấu hình Ethernet…", async () =>
        {
            var settings = new EthernetIpv4Settings(
                UseDhcp,
                AddressCidr.Trim(),
                Gateway.Trim(),
                DnsAddresses.Trim(),
                CurrentAddress,
                CurrentGateway,
                CurrentDnsAddresses);
            await _networkService.ApplyEthernetIpv4SettingsAsync(device.InterfaceName, settings);
            await LoadEthernetSettingsAsync(device);
            StatusMessage = UseDhcp
                ? $"Đã áp dụng DHCP cho {device.InterfaceName}."
                : $"Đã áp dụng IPv4 tĩnh cho {device.InterfaceName}.";
            await RefreshDeviceStatusAsync(device);
        });
    }

    [RelayCommand]
    private Task RefreshWifiStatusAsync() =>
        !IsBusy && SelectedWifiDevice is { } device
            ? RefreshDeviceStatusAsync(device, background: true)
            : Task.CompletedTask;

    private async Task RefreshDeviceStatusAsync(NetworkDevice device, bool background = false)
    {
        // Chỉ cập nhật cổng vừa thay đổi, không tải lại biểu mẫu đang nhập ở cột bên cạnh.
        var isWifi = device == SelectedWifiDevice;
        var devices = isWifi ? WifiDevices : EthernetDevices;
        IReadOnlyList<NetworkDevice> snapshot;
        try
        {
            snapshot = await _networkService.GetDevicesAsync();
        }
        catch (Exception)
        {
            if (!background)
                StatusMessage += " Nhấn Làm mới để kiểm tra trạng thái kết nối.";
            snapshot = [];
        }

        // Bỏ qua kết quả cũ nếu người dùng vừa đổi card hoặc đang kết nối.
        if (background && IsBusy) return;
        if (!ReferenceEquals(device, isWifi ? SelectedWifiDevice : SelectedEthernetDevice)) return;
        var index = devices.IndexOf(device);
        if (index < 0) return;

        var updated = snapshot.FirstOrDefault(item => item.InterfaceName == device.InterfaceName);
        if (isWifi && updated is null)
            updated = device with { State = "unavailable", ConnectionName = "", Ipv4Address = "" };
        if (updated is null || updated == device) return;

        // Thay trực tiếp phần tử đang chọn khiến ComboBox tạm trả về null và xóa danh sách Wi-Fi.
        devices.Insert(index + 1, updated);
        if (isWifi) SelectedWifiDevice = updated;
        else SelectedEthernetDevice = updated;
        devices.RemoveAt(index);
    }

    private bool CanRefreshDevices() => !IsBusy;
    private bool CanScanWifi() => !IsBusy && SelectedWifiDevice is not null;
    private bool CanConnectWifi() => !IsBusy && SelectedWifiDevice is not null && SelectedAccessPoint is not null;
    private bool CanReloadEthernetSettings() => !IsBusy && SelectedEthernetDevice is not null;
    private bool CanApplyIpv4Settings() => !IsBusy && SelectedEthernetDevice is not null;

    private async Task LoadEthernetSettingsForSelectionAsync(NetworkDevice device)
    {
        await RunNetworkOperationAsync("Đang đọc cấu hình Ethernet…", async () =>
        {
            await LoadEthernetSettingsAsync(device);
            StatusMessage = $"Đã tải cấu hình IPv4 của {device.InterfaceName}.";
        });
    }

    private async Task LoadEthernetSettingsAsync(NetworkDevice device)
    {
        var settings = await _networkService.GetEthernetIpv4SettingsAsync(device.InterfaceName);
        UseDhcp = settings.UseDhcp;
        AddressCidr = settings.AddressCidr;
        Gateway = settings.Gateway;
        DnsAddresses = settings.DnsAddresses;
        CurrentAddress = settings.CurrentAddress;
        CurrentGateway = settings.CurrentGateway;
        CurrentDnsAddresses = settings.CurrentDnsAddresses;
    }

    private async Task RunNetworkOperationAsync(string progress, Func<Task> operation)
    {
        if (IsBusy) return;

        IsBusy = true;
        HasError = false;
        StatusMessage = progress;
        try
        {
            await operation();
        }
        catch (Exception exception)
        {
            HasError = true;
            StatusMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
