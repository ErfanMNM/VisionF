using ClassLibraryMT.Licensing;
using ClassLibraryMT.Logging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TanTienQR.ViewModels;

internal partial class MainViewModel
{
    private readonly LicensePortalClient _licensePortal;

    [ObservableProperty]
    public partial string LicenseDownloadUrl { get; set; } = "";

    [ObservableProperty]
    public partial string LicenseImportMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLicenseImportError { get; set; }

    [RelayCommand]
    private async Task DownloadLicenseAsync()
    {
        IsLicenseImportError = false;
        LicenseImportMessage = "Đang tải license…";
        var ct = _cts.Token;
        byte[] contents;
        try
        {
            contents = await _licensePortal.DownloadAsync(LicenseDownloadUrl, ct);
            ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            IsLicenseImportError = true;
            LicenseImportMessage = ex is ArgumentException or InvalidOperationException
                ? ex.Message : "Không tải được license. Hãy kiểm tra link và thử lại.";
            _actionLog.Log("License.Download", "License", "Không tải được license", UserActionResults.Failed);
            return;
        }

        var result = _license.Import(contents);
        ShowLicenseImportResult(result);
        _actionLog.Log("License.Download", "License", "Nhập license từ link",
            result.Ok ? UserActionResults.Success : UserActionResults.Failed);
    }

    private void ShowLicenseImportResult(LicenseCheck result)
    {
        IsLicenseImportError = !result.Ok;
        if (!result.Ok)
        {
            LicenseImportMessage = "Không thể kích hoạt: " + result.Message;
            return;
        }

        RefreshLicenseInfo();
        LicenseDownloadUrl = "";
        LicenseImportMessage = "Đã kích hoạt license cho máy này.";
    }

    [ObservableProperty]
    public partial string LicensePortalUrl { get; set; } = "";

    [ObservableProperty]
    public partial string LicenseRequestCustomer { get; set; } = "";

    [ObservableProperty]
    public partial string LicenseRequestContact { get; set; } = "";

    [ObservableProperty]
    public partial string LicenseRequestNote { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLicenseRequestMessage))]
    public partial string LicenseRequestMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLicenseRequestError { get; set; }

    public bool HasLicenseRequestMessage => !string.IsNullOrEmpty(LicenseRequestMessage);

    /// <summary>Người dùng chủ động gửi HWID của máy này, kể cả khi chưa có license.</summary>
    [RelayCommand]
    private async Task RequestLicenseAsync()
    {
        LicenseRequestMessage = "Đang gửi yêu cầu cấp license...";
        IsLicenseRequestError = false;
        try
        {
            var result = await _licensePortal.SubmitAsync(
                LicensePortalUrl, _license.Hwid, LicenseRequestCustomer,
                LicenseRequestContact, LicenseRequestNote, _cts.Token);
            LicenseRequestMessage = $"Đã gửi yêu cầu {result.RequestId}. Đang chờ nhà cung cấp cấp license.";
            _actionLog.Log("License.Request", "License",
                $"Gửi yêu cầu cấp license: {result.RequestId}", UserActionResults.Success);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Ứng dụng đang đóng.
        }
        catch (Exception ex)
        {
            IsLicenseRequestError = true;
            LicenseRequestMessage = ex.Message;
            _actionLog.Log("License.Request", "License", "Không gửi được yêu cầu cấp license", UserActionResults.Failed);
        }
    }
}
