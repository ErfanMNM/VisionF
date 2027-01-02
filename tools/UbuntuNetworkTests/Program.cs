using TanTienQR.Services;
using TanTienQR.ViewModels;

var passed = 0;
var failed = 0;

void Check(string label, bool result)
{
    if (result)
    {
        passed++;
        Console.WriteLine($"[OK]   {label}");
    }
    else
    {
        failed++;
        Console.WriteLine($"[FAIL] {label}");
    }
}

void CheckInvalid(string label, string address, string gateway = "", string dns = "") =>
    Check(label, !UbuntuIpv4SettingsValidator.TryValidateStatic(address, gateway, dns, out _));

Check("IPv4 CIDR hợp lệ", UbuntuIpv4SettingsValidator.TryValidateStatic("192.168.1.20/24", "192.168.1.1", "1.1.1.1, 8.8.8.8", out _));
Check("Gateway và DNS có thể để trống", UbuntuIpv4SettingsValidator.TryValidateStatic("10.0.0.8/16", "", "", out _));
CheckInvalid("Từ chối CIDR thiếu prefix", "192.168.1.20");
CheckInvalid("Từ chối IPv4 thiếu octet", "192.168.1/24");
CheckInvalid("Từ chối IPv4 shorthand dạng số", "1/24");
CheckInvalid("Từ chối octet lớn hơn 255", "192.168.256.20/24");
CheckInvalid("Từ chối prefix bằng 0", "192.168.1.20/0");
CheckInvalid("Từ chối prefix lớn hơn 32", "192.168.1.20/33");
CheckInvalid("Từ chối địa chỉ IPv6", "2001:db8::20/64");
CheckInvalid("Từ chối gateway không hợp lệ", "192.168.1.20/24", "router.local");
CheckInvalid("Từ chối DNS không hợp lệ", "192.168.1.20/24", "", "1.1.1.1, bad-dns");

var dns = UbuntuIpv4SettingsValidator.ParseDnsAddresses("1.1.1.1, 8.8.8.8; 9.9.9.9");
Check("Đọc DNS phân tách bởi dấu phẩy/chấm phẩy", dns.SequenceEqual(["1.1.1.1", "8.8.8.8", "9.9.9.9"]));

var service = new UbuntuNetworkService();
Check("Backend chỉ bật trên Linux", service.IsSupported == OperatingSystem.IsLinux());

if (args.Contains("--live-wifi"))
{
    var live = new UbuntuNetworkViewModel(service);
    await live.RefreshDevicesCommand.ExecuteAsync(null);
    var wifi = live.SelectedWifiDevice;
    var expected = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
        .FirstOrDefault(adapter => adapter.Name == wifi?.InterfaceName)?.GetIPProperties().UnicastAddresses;
    Check($"IPv4 Wi-Fi khớp với Ubuntu ({wifi?.InterfaceName}, {wifi?.Ipv4Address})",
        wifi is { IsConnected: true } && expected is not null &&
        expected.Any(entry => entry.Address.ToString() == wifi.Ipv4Address));
    if (live.HasError) Console.WriteLine(live.StatusMessage);
}

var fake = new FakeNetworkService();
var vm = new UbuntuNetworkViewModel(fake);
await vm.RefreshDevicesCommand.ExecuteAsync(null);

vm.IsStaticConfiguration = true;
Check("Chọn IP tĩnh tắt DHCP", vm.IsStaticConfiguration && !vm.UseDhcp);
vm.UseDhcp = true;
Check("Chọn DHCP tắt IP tĩnh", vm.UseDhcp && !vm.IsStaticConfiguration);

vm.UseDhcp = false;
vm.AddressCidr = "10.0.0.8/33";
await vm.ApplyIpv4SettingsCommand.ExecuteAsync(null);
var error = vm.StatusMessage;
Check("IP sai báo lỗi và không gửi cấu hình", vm.HasError && error.Contains("IPv4") && fake.Applied is null);
vm.AddressCidr = "10.0.0.8/24";
await vm.ApplyIpv4SettingsCommand.ExecuteAsync(null);
Check("Áp dụng IP hợp lệ xóa lỗi cũ", !vm.HasError && vm.StatusMessage != error
    && fake.Applied is { UseDhcp: false, AddressCidr: "10.0.0.8/24" });

await vm.ScanWifiCommand.ExecuteAsync(null);
vm.SelectedAccessPoint = vm.AvailableNetworks[0];
vm.WifiPassword = "test-one";
vm.SelectedAccessPoint = vm.AvailableNetworks[1];
Check("Đổi Wi-Fi bảo mật xóa mật khẩu cũ", vm.WifiPassword == "");
vm.WifiPassword = "test-two";
vm.SelectedAccessPoint = vm.AvailableNetworks[2];
Check("Chuyển sang mạng mở xóa mật khẩu", vm.SelectedAccessPoint is { IsSecured: false } && vm.WifiPassword == "");

vm.SelectedAccessPoint = vm.AvailableNetworks[0];
vm.WifiPassword = "test-three";
vm.AddressCidr = "";
vm.IsBusy = true;
var status = vm.StatusMessage;
await vm.ApplyIpv4SettingsCommand.ExecuteAsync(null);
Check("Khi bận không ghi đè trạng thái bằng lỗi IP", vm.IsBusy && !vm.HasError && vm.StatusMessage == status);
await vm.ConnectWifiCommand.ExecuteAsync(null);
Check("Khi bận không xóa mật khẩu Wi-Fi", vm.WifiPassword == "test-three");
vm.IsBusy = false;

await vm.ConnectWifiCommand.ExecuteAsync(null);
Check("Kết nối cập nhật trạng thái mà không mất danh sách Wi-Fi hoặc thay đổi IP đang nhập",
    vm.SelectedWifiDevice is { IsConnected: true, ConnectionName: "Office" }
    && vm.WifiDevices.Count == 1 && vm.SelectedAccessPoint?.Ssid == "Office" && vm.AvailableNetworks.Count == 3
    && vm.WifiPassword == "" && vm.IsStaticConfiguration && vm.AddressCidr == "");

Check("Kết nối Wi-Fi có thể chưa được cấp IP", vm.SelectedWifiDevice?.Ipv4Address == "");
fake.Wifi = fake.Wifi with { Ipv4Address = "192.168.1.12" };
await vm.RefreshWifiStatusCommand.ExecuteAsync(null);
Check("Hiện IPv4 khi DHCP cấp trễ", vm.SelectedWifiDevice?.Ipv4Address == "192.168.1.12");
vm.WifiPassword = "new-password";
vm.AddressCidr = "10.0.0.15/24";
fake.Wifi = fake.Wifi with { Ipv4Address = "192.168.1.25" };
await vm.RefreshWifiStatusCommand.ExecuteAsync(null);
Check("Đổi IP không xóa dữ liệu Wi-Fi và Ethernet đang nhập",
    vm.SelectedWifiDevice?.Ipv4Address == "192.168.1.25" && vm.WifiDevices.Count == 1
    && vm.WifiPassword == "new-password" && vm.AddressCidr == "10.0.0.15/24");
var reopened = new UbuntuNetworkViewModel(fake);
await reopened.RefreshDevicesCommand.ExecuteAsync(null);
Check("Hiện đúng IP khi đã kết nối từ trước", reopened.SelectedWifiDevice?.Ipv4Address == "192.168.1.25");
fake.Wifi = new("wlan0", "wifi", "disconnected", "");
await vm.RefreshWifiStatusCommand.ExecuteAsync(null);
Check("Ngắt kết nối xóa IP cũ", vm.SelectedWifiDevice is { IsConnected: false, Ipv4Address: "" });

vm.WifiPassword = "test-four";
vm.SelectedWifiDevice = new("wlan1", "wifi", "disconnected", "");
Check("Đổi bộ điều hợp xóa lựa chọn và danh sách Wi-Fi cũ",
    vm.SelectedAccessPoint is null && vm.AvailableNetworks.Count == 0 && vm.WifiPassword == "");

Console.WriteLine($"\nPassed: {passed}; failed: {failed}");
return failed == 0 ? 0 : 1;

sealed class FakeNetworkService : IUbuntuNetworkService
{
    public bool IsSupported => true;
    public EthernetIpv4Settings? Applied { get; private set; }

    public NetworkDevice Wifi { get; set; } = new("wlan0", "wifi", "disconnected", "");

    public Task<IReadOnlyList<NetworkDevice>> GetDevicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<NetworkDevice>>([new("eth0", "ethernet", "connected", "LAN"), Wifi]);

    public Task<IReadOnlyList<WifiAccessPoint>> ScanWifiAsync(string interfaceName, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<WifiAccessPoint>>([
            new("Office", "02:00:00:00:00:01", 90, "WPA2"),
            new("Lab", "02:00:00:00:00:02", 80, "WPA2"),
            new("Guest", "02:00:00:00:00:03", 70, "--")]);

    public Task ConnectWifiAsync(string interfaceName, WifiAccessPoint accessPoint, string? password,
        CancellationToken cancellationToken = default)
    {
        Wifi = new(interfaceName, "wifi", "connected", accessPoint.Ssid);
        return Task.CompletedTask;
    }

    public Task<EthernetIpv4Settings> GetEthernetIpv4SettingsAsync(string interfaceName, CancellationToken cancellationToken = default) =>
        Task.FromResult(Applied ?? new EthernetIpv4Settings(true, "", "", "", "", "", ""));

    public Task ApplyEthernetIpv4SettingsAsync(string interfaceName, EthernetIpv4Settings settings,
        CancellationToken cancellationToken = default)
    {
        Applied = settings;
        return Task.CompletedTask;
    }
}
