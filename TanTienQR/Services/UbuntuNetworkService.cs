using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace TanTienQR.Services;

public sealed record NetworkDevice(string InterfaceName, string Type, string State, string ConnectionName)
{
    public string Ipv4Address { get; init; } = string.Empty;

    public string DisplayName => string.IsNullOrWhiteSpace(ConnectionName) || ConnectionName == "--"
        ? InterfaceName
        : $"{InterfaceName}  ·  {ConnectionName}";

    public bool IsConnected => State.StartsWith("connected", StringComparison.OrdinalIgnoreCase);

    public string StateLabel => State switch
    {
        _ when IsConnected => "Đã kết nối",
        _ when State.StartsWith("connecting", StringComparison.OrdinalIgnoreCase) => "Đang kết nối",
        "disconnected" => "Chưa kết nối",
        "disconnecting" => "Đang ngắt kết nối",
        "unavailable" => "Không khả dụng",
        "unmanaged" => "Không được quản lý",
        "failed" => "Kết nối thất bại",
        _ => State,
    };
}

public sealed record WifiAccessPoint(string Ssid, string Bssid, int Signal, string Security)
{
    public bool IsSecured => !string.IsNullOrWhiteSpace(Security) && Security != "--";
    public string DisplayName => $"{Ssid} · {Signal}% · {(IsSecured ? Security : "Mở")}";
    public string PasswordHint => Security.Contains("802.1X", StringComparison.OrdinalIgnoreCase)
        || Security.Contains("WEP", StringComparison.OrdinalIgnoreCase)
        ? "Mạng này cần hồ sơ đã lưu trong NetworkManager"
        : "Để trống nếu đã lưu mật khẩu";
}

public sealed record EthernetIpv4Settings(
    bool UseDhcp,
    string AddressCidr,
    string Gateway,
    string DnsAddresses,
    string CurrentAddress,
    string CurrentGateway,
    string CurrentDnsAddresses);

public interface IUbuntuNetworkService
{
    bool IsSupported { get; }

    Task<IReadOnlyList<NetworkDevice>> GetDevicesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WifiAccessPoint>> ScanWifiAsync(
        string interfaceName,
        CancellationToken cancellationToken = default);

    Task ConnectWifiAsync(
        string interfaceName,
        WifiAccessPoint accessPoint,
        string? password,
        CancellationToken cancellationToken = default);

    Task<EthernetIpv4Settings> GetEthernetIpv4SettingsAsync(
        string interfaceName,
        CancellationToken cancellationToken = default);

    Task ApplyEthernetIpv4SettingsAsync(
        string interfaceName,
        EthernetIpv4Settings settings,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// NetworkManager adapter for Ubuntu. Commands are passed as separate arguments;
/// Wi-Fi passwords are delivered through a private temporary passwd-file.
/// </summary>
public sealed class UbuntuNetworkService : IUbuntuNetworkService
{
    private static readonly TimeSpan ShortCommandTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(120);

    public bool IsSupported => OperatingSystem.IsLinux();

    public async Task<IReadOnlyList<NetworkDevice>> GetDevicesAsync(
        CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        var output = await RunNmcliAsync(
            ["--terse", "--escape", "yes", "--fields", "DEVICE,TYPE,STATE,CONNECTION", "device", "status"],
            ShortCommandTimeout,
            cancellationToken);

        var devices = ReadTerseRecords(output)
            .Where(fields => fields.Count >= 4 && IsSupportedInterfaceType(fields[1]))
            .Select(fields => new NetworkDevice(fields[0], fields[1], fields[2], fields[3]))
            .Where(device => IsValidInterfaceName(device.InterfaceName))
            .ToArray();

        for (var i = 0; i < devices.Length; i++)
        {
            var device = devices[i];
            if (!device.IsConnected || !device.Type.Equals("wifi", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                var addresses = await GetDeviceValueAsync("IP4.ADDRESS", device.InterfaceName, cancellationToken);
                var host = FirstValue(addresses).Split('/')[0];
                if (IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
                    devices[i] = device with { Ipv4Address = ip.ToString() };
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
            {
                // Card có thể vừa bị rút. Vẫn hiển thị các thiết bị còn lại.
            }
        }

        return devices;
    }

    public async Task<IReadOnlyList<WifiAccessPoint>> ScanWifiAsync(
        string interfaceName,
        CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        EnsureValidInterfaceName(interfaceName);

        var output = await RunNmcliAsync(
            ["--terse", "--escape", "yes", "--fields", "SSID,BSSID,SIGNAL,SECURITY",
                "device", "wifi", "list", "--rescan", "yes", "ifname", interfaceName],
            ShortCommandTimeout,
            cancellationToken);

        return ReadTerseRecords(output)
            .Where(fields => fields.Count >= 4
                && fields[0].Length > 0
                && IsValidBssid(fields[1]))
            .Select(fields => new WifiAccessPoint(
                fields[0],
                fields[1],
                int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var signal)
                    ? Math.Clamp(signal, 0, 100)
                    : 0,
                fields[3]))
            .GroupBy(accessPoint => accessPoint.Bssid, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderByDescending(accessPoint => accessPoint.Signal)
            .ThenBy(accessPoint => accessPoint.Ssid, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task ConnectWifiAsync(
        string interfaceName,
        WifiAccessPoint accessPoint,
        string? password,
        CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        EnsureValidInterfaceName(interfaceName);
        ArgumentNullException.ThrowIfNull(accessPoint);

        if (accessPoint.Ssid.Length == 0 || !IsValidBssid(accessPoint.Bssid))
            throw new ArgumentException("Điểm Wi-Fi được chọn không hợp lệ.", nameof(accessPoint));

        if (password is not null && (password.Contains('\n') || password.Contains('\r')))
            throw new ArgumentException("Mật khẩu Wi-Fi không được chứa ký tự xuống dòng.", nameof(password));

        var connectionUuid = await FindWifiProfileAsync(accessPoint.Ssid, interfaceName, cancellationToken);
        var profileCreated = connectionUuid is null;
        var keyManagement = GetKeyManagement(accessPoint.Security);
        var passwordProperty = GetPasswordProperty(accessPoint.Security);

        if (profileCreated && accessPoint.IsSecured && keyManagement is null)
        {
            throw new InvalidOperationException(
                "Mạng này cần hồ sơ bảo mật đã được cấu hình sẵn trong NetworkManager.");
        }

        if (profileCreated && accessPoint.IsSecured && string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Nhập mật khẩu Wi-Fi để kết nối mạng này.");

        string? passwordDirectory = null;
        try
        {
            string? passwordFile = null;
            if (!string.IsNullOrEmpty(password) && passwordProperty is not null)
            {
                (passwordDirectory, passwordFile) = await CreatePrivatePasswordFileAsync(
                    passwordProperty, password, cancellationToken);
            }

            if (profileCreated)
            {
                var profileName = CreateWifiProfileName(accessPoint.Ssid);
                var addArguments = new List<string>
                {
                    "connection", "add", "type", "wifi", "ifname", interfaceName,
                    "con-name", profileName, "ssid", accessPoint.Ssid,
                    "connection.autoconnect", "yes", "ipv4.method", "auto",
                };

                if (keyManagement is not null)
                    addArguments.AddRange(["wifi-sec.key-mgmt", keyManagement, "wifi-sec.psk-flags", "0"]);

                if (accessPoint.IsSecured)
                    addArguments.AddRange(["wifi-sec.key-mgmt", keyManagement!, "wifi-sec.psk-flags", "0"]);

                await RunNmcliAsync(addArguments, ShortCommandTimeout, cancellationToken);

                connectionUuid = await GetConnectionUuidByNameAsync(profileName, cancellationToken);
            }

            var upArguments = new List<string>
            {
                "--wait", "120", "connection", "up", "uuid", connectionUuid!,
                "ifname", interfaceName, "ap", accessPoint.Bssid,
            };
            if (passwordFile is not null)
                upArguments.AddRange(["passwd-file", passwordFile]);

            await RunNmcliAsync(upArguments, ConnectionTimeout, cancellationToken);
        }
        catch (Exception connectException)
        {
            if (!profileCreated || connectionUuid is null)
                throw;

            try
            {
                await RunNmcliAsync(
                    ["connection", "delete", "uuid", connectionUuid],
                    ShortCommandTimeout,
                    CancellationToken.None);
            }
            catch (Exception cleanupException)
            {
                throw new InvalidOperationException(
                    $"Không kết nối được Wi-Fi; profile do ứng dụng tạo chưa gỡ được. Hãy kiểm tra NetworkManager.",
                    new AggregateException(connectException, cleanupException));
            }

            throw new InvalidOperationException(
                "Không kết nối được Wi-Fi; profile tạm thời đã được gỡ.",
                connectException);
        }
        finally
        {
            if (passwordDirectory is not null)
                TryDeletePrivateDirectory(passwordDirectory);
        }
    }

    public async Task<EthernetIpv4Settings> GetEthernetIpv4SettingsAsync(
        string interfaceName,
        CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        EnsureValidInterfaceName(interfaceName);

        var activeUuid = await GetActiveConnectionUuidAsync(interfaceName, cancellationToken);
        var profileUuid = activeUuid ?? await FindEthernetProfileAsync(interfaceName, cancellationToken);

        var useDhcp = true;
        var addressCidr = string.Empty;
        var gateway = string.Empty;
        var dnsAddresses = string.Empty;

        if (profileUuid is not null)
        {
            var method = await GetConnectionValueAsync("ipv4.method", profileUuid, cancellationToken);
            useDhcp = !string.Equals(method, "manual", StringComparison.OrdinalIgnoreCase);
            addressCidr = FirstValue(await GetConnectionValueAsync("ipv4.addresses", profileUuid, cancellationToken));
            gateway = FirstValue(await GetConnectionValueAsync("ipv4.gateway", profileUuid, cancellationToken));
            dnsAddresses = JoinValues(await GetConnectionValueAsync("ipv4.dns", profileUuid, cancellationToken));
        }

        var currentAddress = activeUuid is null
            ? string.Empty
            : FirstValue(await GetDeviceValueAsync("IP4.ADDRESS", interfaceName, cancellationToken));
        var currentGateway = activeUuid is null
            ? string.Empty
            : FirstValue(await GetDeviceValueAsync("IP4.GATEWAY", interfaceName, cancellationToken));
        var currentDns = activeUuid is null
            ? string.Empty
            : JoinValues(await GetDeviceValueAsync("IP4.DNS", interfaceName, cancellationToken));

        return new EthernetIpv4Settings(
            useDhcp,
            addressCidr,
            gateway,
            dnsAddresses,
            currentAddress,
            currentGateway,
            currentDns);
    }

    public async Task ApplyEthernetIpv4SettingsAsync(
        string interfaceName,
        EthernetIpv4Settings settings,
        CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        EnsureValidInterfaceName(interfaceName);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.UseDhcp
            && !UbuntuIpv4SettingsValidator.TryValidateStatic(
                settings.AddressCidr,
                settings.Gateway,
                settings.DnsAddresses,
                out var validationError))
        {
            throw new ArgumentException(validationError, nameof(settings));
        }

        var profileUuid = await GetActiveConnectionUuidAsync(interfaceName, cancellationToken)
            ?? await FindEthernetProfileAsync(interfaceName, cancellationToken);
        var profileWasCreated = profileUuid is null;
        var previousSettings = profileWasCreated
            ? new EthernetIpv4Settings(true, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty)
            : await GetEthernetIpv4SettingsAsync(interfaceName, cancellationToken);

        if (profileUuid is null)
        {
            var profileName = $"TanTienQR Ethernet {interfaceName}";
            await RunNmcliAsync(
                ["connection", "add", "type", "ethernet", "ifname", interfaceName,
                    "con-name", profileName, "connection.autoconnect", "yes"],
                ShortCommandTimeout,
                cancellationToken);
            profileUuid = await GetConnectionUuidByNameAsync(profileName, cancellationToken);
        }

        try
        {
            await SetEthernetProfileSettingsAsync(profileUuid, settings, cancellationToken);
            await RunNmcliAsync(
                ["--wait", "45", "connection", "up", "uuid", profileUuid, "ifname", interfaceName],
                ConnectionTimeout,
                cancellationToken);
        }
        catch (Exception applyException)
        {
            try
            {
                if (profileWasCreated)
                {
                    await RunNmcliAsync(
                        ["connection", "delete", "uuid", profileUuid],
                        ShortCommandTimeout,
                        CancellationToken.None);
                }
                else
                {
                    await SetEthernetProfileSettingsAsync(profileUuid, previousSettings, CancellationToken.None);
                    await RunNmcliAsync(
                        ["--wait", "45", "connection", "up", "uuid", profileUuid, "ifname", interfaceName],
                        ConnectionTimeout,
                        CancellationToken.None);
                }
            }
            catch (Exception rollbackException)
            {
                throw new InvalidOperationException(
                    $"Không áp dụng được cấu hình IPv4 và không thể tự khôi phục mạng. Hãy kiểm tra lại cổng {interfaceName} trong Ubuntu.",
                    new AggregateException(applyException, rollbackException));
            }

            throw new InvalidOperationException(
                profileWasCreated
                    ? $"Không áp dụng được cấu hình IPv4; cấu hình Ethernet mới đã được gỡ trên {interfaceName}."
                    : $"Không áp dụng được cấu hình IPv4; cấu hình trước đó đã được khôi phục trên {interfaceName}.",
                applyException);
        }
    }

    private async Task SetEthernetProfileSettingsAsync(
        string profileUuid,
        EthernetIpv4Settings settings,
        CancellationToken cancellationToken)
    {
        var modifyArguments = new List<string> { "connection", "modify", "uuid", profileUuid };
        if (settings.UseDhcp)
        {
            modifyArguments.AddRange([
                "ipv4.method", "auto",
                "ipv4.addresses", "",
                "ipv4.gateway", "",
                "ipv4.dns", "",
            ]);
        }
        else
        {
            var dns = string.Join(",", UbuntuIpv4SettingsValidator.ParseDnsAddresses(settings.DnsAddresses));
            modifyArguments.AddRange([
                "ipv4.method", "manual",
                "ipv4.addresses", settings.AddressCidr.Trim(),
                "ipv4.gateway", settings.Gateway.Trim(),
                "ipv4.dns", dns,
            ]);
        }

        await RunNmcliAsync(modifyArguments, ShortCommandTimeout, cancellationToken);
    }

    private async Task<string?> FindWifiProfileAsync(
        string ssid,
        string interfaceName,
        CancellationToken cancellationToken)
    {
        var output = await RunNmcliAsync(
            ["--terse", "--escape", "yes", "--fields", "UUID,TYPE", "connection", "show"],
            ShortCommandTimeout,
            cancellationToken);

        foreach (var fields in ReadTerseRecords(output)
                     .Where(fields => fields.Count >= 2 && fields[1].Contains("wireless", StringComparison.OrdinalIgnoreCase)))
        {
            var profileSsid = await GetConnectionValueAsync("802-11-wireless.ssid", fields[0], cancellationToken);
            if (!string.Equals(profileSsid, ssid, StringComparison.Ordinal))
                continue;

            var profileInterface = await GetConnectionValueAsync("connection.interface-name", fields[0], cancellationToken);
            if (string.IsNullOrWhiteSpace(profileInterface) || profileInterface == "--"
                || string.Equals(profileInterface, interfaceName, StringComparison.Ordinal))
            {
                return fields[0];
            }
        }

        return null;
    }

    private async Task<string?> FindEthernetProfileAsync(string interfaceName, CancellationToken cancellationToken)
    {
        var output = await RunNmcliAsync(
            ["--terse", "--escape", "yes", "--fields", "UUID,TYPE", "connection", "show"],
            ShortCommandTimeout,
            cancellationToken);

        foreach (var fields in ReadTerseRecords(output)
                     .Where(fields => fields.Count >= 2 && fields[1].Contains("ethernet", StringComparison.OrdinalIgnoreCase)))
        {
            var profileInterface = await GetConnectionValueAsync("connection.interface-name", fields[0], cancellationToken);
            if (string.Equals(profileInterface, interfaceName, StringComparison.Ordinal))
                return fields[0];
        }

        return null;
    }

    private async Task<string> GetConnectionUuidByNameAsync(string connectionName, CancellationToken cancellationToken)
    {
        var uuid = await RunNmcliAsync(
            ["--get-values", "connection.uuid", "connection", "show", "id", connectionName],
            ShortCommandTimeout,
            cancellationToken);
        return FirstValue(uuid);
    }

    private async Task<string?> GetActiveConnectionUuidAsync(string interfaceName, CancellationToken cancellationToken)
    {
        var output = await GetDeviceValueAsync("GENERAL.CON-UUID", interfaceName, cancellationToken);
        var uuid = FirstValue(output);
        return string.IsNullOrWhiteSpace(uuid) || uuid == "--" ? null : uuid;
    }

    private Task<string> GetConnectionValueAsync(
        string field,
        string uuid,
        CancellationToken cancellationToken) => RunNmcliAsync(
            ["--get-values", field, "connection", "show", "uuid", uuid],
            ShortCommandTimeout,
            cancellationToken);

    private Task<string> GetDeviceValueAsync(
        string field,
        string interfaceName,
        CancellationToken cancellationToken) => RunNmcliAsync(
            ["--get-values", field, "device", "show", interfaceName],
            ShortCommandTimeout,
            cancellationToken);

    private static string? GetKeyManagement(string security)
    {
        if (string.IsNullOrWhiteSpace(security) || security == "--")
            return null;

        if (security.Contains("802.1X", StringComparison.OrdinalIgnoreCase)
            || security.Contains("WEP", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return security.Contains("WPA3", StringComparison.OrdinalIgnoreCase)
            && !security.Contains("WPA2", StringComparison.OrdinalIgnoreCase)
                ? "sae"
                : security.Contains("WPA", StringComparison.OrdinalIgnoreCase)
                    ? "wpa-psk"
                    : null;
    }

    private static string? GetPasswordProperty(string security) =>
        security.Contains("802.1X", StringComparison.OrdinalIgnoreCase)
            ? "802-1x.password"
            : security.Contains("WEP", StringComparison.OrdinalIgnoreCase)
                ? "802-11-wireless-security.wep-key0"
                : security.Contains("WPA", StringComparison.OrdinalIgnoreCase)
                    ? "802-11-wireless-security.psk"
                    : null;

    private async Task<string> RunNmcliAsync(
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "nmcli",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["LANG"] = "C";
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException("Không khởi chạy được NetworkManager (nmcli).");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new InvalidOperationException(
                "Không tìm thấy nmcli. Hãy kiểm tra NetworkManager đã được cài đặt và đang hoạt động.",
                exception);
        }

        var standardOutputTask = process.StandardOutput.ReadToEndAsync();
        var standardErrorTask = process.StandardError.ReadToEndAsync();
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await process.WaitForExitAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Process exited between the check and Kill.
            }

            if (cancellationToken.IsCancellationRequested)
                throw;

            throw new TimeoutException("NetworkManager không phản hồi trước thời hạn; chưa xác nhận được trạng thái mạng.");
        }

        var standardOutput = await standardOutputTask;
        var standardError = await standardErrorTask;
        if (process.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardError;
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(detail)
                    ? "NetworkManager từ chối thao tác mạng. Hãy kiểm tra trạng thái thiết bị và quyền NetworkManager."
                    : detail.Trim());
        }

        return standardOutput.TrimEnd('\r', '\n');
    }

    private static async Task<(string Directory, string File)> CreatePrivatePasswordFileAsync(
        string property,
        string password,
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("Wi-Fi credentials are supported only on Linux.");

        if (property.Contains('\n') || property.Contains('\r')
            || password.Contains('\n') || password.Contains('\r'))
        {
            throw new ArgumentException("Wi-Fi credentials must not contain newlines.");
        }

        var directory = Path.Combine(Path.GetTempPath(), $"tantienqr-network-{Guid.NewGuid():N}");
        Directory.CreateDirectory(
            directory,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var filePath = Path.Combine(directory, "passwd-file");
        try
        {
            await File.WriteAllTextAsync(
                filePath,
                $"{property}:{password}\n",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                cancellationToken);
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return (directory, filePath);
        }
        catch
        {
            TryDeletePrivateDirectory(directory);
            throw;
        }
    }

    private static void TryDeletePrivateDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup; do not hide the NetworkManager result.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup; do not hide the NetworkManager result.
        }
    }

    private static string CreateWifiProfileName(string ssid)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ssid)))[..16];
        return $"TanTienQR Wi-Fi {hash}";
    }

    private static string FirstValue(string value) => value
        .Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .FirstOrDefault() ?? string.Empty;

    private static string JoinValues(string value) => string.Join(", ", value
        .Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase));

    private static IEnumerable<IReadOnlyList<string>> ReadTerseRecords(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => SplitTerseFields(line.TrimEnd('\r')));

    private static IReadOnlyList<string> SplitTerseFields(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (character == '\\' && index + 1 < line.Length
                && line[index + 1] is ':' or '\\')
            {
                field.Append(line[++index]);
            }
            else if (character == ':')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(character);
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    private static bool IsSupportedInterfaceType(string type) =>
        type.Equals("wifi", StringComparison.OrdinalIgnoreCase)
        || type.Equals("ethernet", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidInterfaceName(string interfaceName) =>
        interfaceName.Length is > 0 and <= 15
        && interfaceName.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');

    private static void EnsureValidInterfaceName(string interfaceName)
    {
        if (!IsValidInterfaceName(interfaceName))
            throw new ArgumentException("Tên cổng mạng không hợp lệ.", nameof(interfaceName));
    }

    private static bool IsValidBssid(string bssid) =>
        bssid.Length == 17
        && bssid.Where(character => character == ':').Count() == 5
        && bssid.All(character => char.IsAsciiHexDigit(character) || character == ':');

    private void EnsureSupported()
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Quản lý mạng qua NetworkManager chỉ hỗ trợ trên Linux.");
    }
}

public static class UbuntuIpv4SettingsValidator
{
    public static bool TryValidateStatic(
        string addressCidr,
        string gateway,
        string dnsAddresses,
        out string error)
    {
        var parts = addressCidr.Trim().Split('/', StringSplitOptions.TrimEntries);
        if (parts.Length != 2
            || !TryParseIpv4(parts[0], out _)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var prefixLength)
            || prefixLength is < 1 or > 32)
        {
            error = "Địa chỉ IPv4 phải có dạng 192.168.1.20/24 (prefix từ 1 đến 32).";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(gateway) && !TryParseIpv4(gateway.Trim(), out _))
        {
            error = "Gateway phải là địa chỉ IPv4 hợp lệ hoặc để trống.";
            return false;
        }

        foreach (var dnsAddress in ParseDnsAddresses(dnsAddresses))
        {
            if (!TryParseIpv4(dnsAddress, out _))
            {
                error = $"DNS '{dnsAddress}' không phải địa chỉ IPv4 hợp lệ.";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    public static IReadOnlyList<string> ParseDnsAddresses(string dnsAddresses) => dnsAddresses
        .Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool TryParseIpv4(string value, out IPAddress address)
    {
        var octets = value.Split('.', StringSplitOptions.None);
        if (octets.Length == 4
            && octets.All(octet => octet.Length is > 0 and <= 3
                && octet.All(char.IsAsciiDigit)
                && byte.TryParse(octet, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            && IPAddress.TryParse(value, out var parsed)
            && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            address = parsed;
            return true;
        }

        address = IPAddress.Any;
        return false;
    }
}
