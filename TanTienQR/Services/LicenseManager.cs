using ClassLibraryMT.DeviceStatus;
using ClassLibraryMT.Licensing;
using Microsoft.Extensions.Logging;

namespace TanTienQR.Services;

/// <summary>
/// Quản lý vòng đời license của TanTienQR: đọc, nhập (import) và hủy (revoke).
///
/// License hợp lệ là điều kiện để app chuyển sang trạng thái Ready — nếu không,
/// <see cref="AppStateManager"/> sẽ đặt app ở trạng thái Error và D16 luôn bằng 0.
/// </summary>
internal sealed class LicenseManager
{
    /// <summary>Tên sản phẩm mà license phải khớp.</summary>
    public const string ProductName = "TanTienQR";

    private readonly ILogger<LicenseManager> _logger;
    private readonly string _path;

    public LicenseManager(ILogger<LicenseManager> logger) : this(logger, LicensePath) { }

    internal LicenseManager(ILogger<LicenseManager> logger, string path)
    {
        _logger = logger;
        _path = path;
    }

    /// <summary>Đường dẫn file license trong thư mục ứng dụng.</summary>
    public static string LicensePath => Path.Combine(AppContext.BaseDirectory, "license.lic");

    /// <summary>Kết quả kiểm tra license hiện tại.</summary>
    public LicenseCheck Current { get; private set; } =
        new(false, "Chua kiem tra license.", null);

    /// <summary>Mã máy (HWID) để người dùng gửi cho nhà cung cấp cấp license.</summary>
    public string Hwid => HardwareId.GetGrouped();

    /// <summary>Kiểm tra license trong thư mục ứng dụng và cập nhật trạng thái app.</summary>
    public void Load() => Apply(LicenseValidator.Validate(_path, ProductName));

    private void Apply(LicenseCheck check)
    {
        Current = check;
        AppStateManager.SetLicenseValid(Current.Ok);

        if (Current.Ok)
        {
            _logger.LogInformation(
                "License hop le: khach hang={Customer}, het han={Expiry}, con {Days} ngay",
                Current.Payload!.Customer, Current.Payload.ExpiresUtc, Current.DaysLeft);
        }
        else
        {
            _logger.LogWarning("License khong hop le: {Message}", Current.Message);
        }
    }

    public LicenseCheck Import(string sourcePath) => Import(temp => File.Copy(sourcePath, temp));

    public LicenseCheck Import(byte[] contents) => Import(temp => File.WriteAllBytes(temp, contents));

    // Kiểm tra chính bản sẽ được cài. Nếu thất bại, giữ nguyên file và trạng thái đang chạy.
    private LicenseCheck Import(Action<string> writeCandidate)
    {
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        LicenseCheck check;
        try
        {
            writeCandidate(temp);
            check = LicenseValidator.Validate(temp, ProductName);
            if (!check.Ok)
                return check;

            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Khong the nhap file license.");
            return new LicenseCheck(false, "Không thể đọc hoặc lưu file license. Kiểm tra quyền truy cập thư mục ứng dụng.", null);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Khong the xoa file license tam.");
            }
        }

        Apply(check);
        return check;
    }

    /// <summary>
    /// Hủy license: xoá file license khỏi thư mục ứng dụng.
    /// </summary>
    public bool Revoke()
    {
        try
        {
            if (File.Exists(_path))
                File.Delete(_path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Khong the xoa file license.");
            Current = new LicenseCheck(false, "Khong the xoa file license: " + ex.Message, null);
            AppStateManager.SetLicenseValid(false);
            return false;
        }

        _logger.LogInformation("Da huy license.");
        Load();
        return true;
    }
}
