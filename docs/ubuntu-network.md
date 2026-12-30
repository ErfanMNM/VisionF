# Ubuntu network settings in TanTienQR

The **Mạng Ubuntu** page appears under **Thêm** on Linux for users with the existing `EditConfig` permission. It uses the system NetworkManager `nmcli` client; Windows builds do not show the page.

## Requirements

- Ubuntu with NetworkManager running and `nmcli` available on the process `PATH`.
- A Wi-Fi adapter managed by NetworkManager for scanning and connecting to Wi-Fi.
- The logged-in desktop user must be authorized by NetworkManager/Polkit for network changes. Do not run the whole application as root.

The page lists NetworkManager-managed Wi-Fi and Ethernet devices. Select a Wi-Fi adapter and scan to display nearby broadcast SSIDs, then choose a network and connect. Open and WPA/WPA2/WPA3 personal networks are supported. Enterprise or WEP networks require a suitable profile already configured in NetworkManager.

For Ethernet, choose DHCP or a static IPv4 address in CIDR form (for example, `192.168.1.20/24`). Gateway is optional; DNS accepts comma-, semicolon-, or whitespace-separated IPv4 addresses. The page shows the active address, gateway, and DNS before applying. Applying a connection can briefly interrupt network access. If NetworkManager reports that activation failed, TanTienQR attempts to restore the previous Ethernet profile; check the interface in Ubuntu if NetworkManager also rejects restoration.

Wi-Fi passwords are not added to application settings or logs. When supplied for an activation, the password is passed via a private, short-lived file with user-only access and removed after the attempt. NetworkManager may retain the Wi-Fi credential in its connection profile for automatic reconnection.

## Validation tests

Run the platform-independent IPv4 checks with:

```sh
dotnet run --project tools/UbuntuNetworkTests/UbuntuNetworkTests.csproj -c Release
```

Scanning and applying network settings still need validation on an Ubuntu desktop with NetworkManager and real adapters; the repository's Windows development host and WSL environment do not provide `nmcli`.
