using System.Net;
using System.Text;
using System.Text.Json;
using ClassLibraryMT.Licensing;

const string hwid = "0123456789ABCDEF0123456789ABCDEF";
var passed = 0;
void Check(string label, bool value)
{
    if (!value) throw new InvalidOperationException(label);
    Console.WriteLine("[OK] " + label);
    passed++;
}

var handler = new PortalHandler();
using var http = new HttpClient(handler);
var client = new LicensePortalClient(http);
var result = await client.SubmitAsync("https://license.example.test/", "0123-4567-89ab-cdef-0123-4567-89ab-cdef", "Công ty thử", "test@example.test", "Cấp mới");
using var sent = JsonDocument.Parse(handler.Body!);
Check("Gửi đúng endpoint công khai bằng POST", handler.Method == HttpMethod.Post
    && handler.Uri!.AbsoluteUri == "https://license.example.test/api/license-requests");
Check("Gửi HWID chuẩn hoá và đúng sản phẩm", sent.RootElement.GetProperty("hwid").GetString() == hwid
    && sent.RootElement.GetProperty("product").GetString() == "TanTienQR");
Check("Giữ thông tin tiếng Việt", sent.RootElement.GetProperty("customer").GetString() == "Công ty thử");
Check("Không mang cookie hoặc tài khoản quản trị", !handler.HadCredentials);
Check("Đọc đúng yêu cầu đang chờ", result.Ok && result.RequestId == "test-request" && result.Status == "pending");

foreach (var badUrl in new[] { "", "file:///C:/test", "http://public.example.test", "https://user:password@example.test", "https://example.test/?token=secret" })
{
    try { LicensePortalClient.ResolveEndpoint(badUrl); throw new Exception("URL sai chưa bị chặn"); }
    catch (ArgumentException) { passed++; }
}
Check("Cho phép localhost để kiểm thử", LicensePortalClient.ResolveEndpoint("http://127.0.0.1:8787").Port == 8787);
var count = handler.Calls;
try { await client.SubmitAsync("https://license.example.test", "bad-hwid"); throw new Exception("HWID sai chưa bị chặn"); }
catch (ArgumentException) { Check("Không gọi mạng khi HWID sai", handler.Calls == count); }

handler.Status = HttpStatusCode.BadRequest;
handler.Response = "{\"error\":\"Sản phẩm đã tắt.\"}";
try { await client.SubmitAsync("https://license.example.test", hwid); throw new Exception("Lỗi server chưa được báo"); }
catch (InvalidOperationException ex) { Check("Báo lỗi nghiệp vụ từ portal", ex.Message == "Sản phẩm đã tắt."); }
handler.Status = HttpStatusCode.OK;
handler.Response = "<html>wrong host</html>";
try { await client.SubmitAsync("https://license.example.test", hwid); throw new Exception("HTML không được coi là thành công"); }
catch (InvalidOperationException ex) { Check("URL sai không báo gửi thành công", ex.Message.Contains("không hợp lệ")); }
handler.Response = "{\"ok\":true}";
try { await client.SubmitAsync("https://license.example.test", hwid); throw new Exception("Response thiếu id chưa bị chặn"); }
catch (InvalidOperationException ex) { Check("Chỉ báo thành công khi có xác nhận đã lưu", ex.Message.Contains("chưa xác nhận")); }
handler.ThrowTimeout = true;
try { await client.SubmitAsync("https://license.example.test", hwid); throw new Exception("Timeout chưa được báo"); }
catch (InvalidOperationException ex) { Check("Timeout có thông báo thử lại", ex.Message.Contains("thời gian chờ")); }

const string downloadEndpoint = "https://license.example.test/files/result.lic";
const string downloadToken = "offline-test-token";
const string downloadUrl = downloadEndpoint + "?token=" + downloadToken + "&part=a%2Bb%26c&part=last";
byte[] opaqueBytes = [0x00, 0xff, 0x80, 0x0d, 0x0a];
var downloadHandler = new PortalHandler();
using var downloadHttp = new HttpClient(downloadHandler);
var downloader = new LicensePortalClient(downloadHttp);

static HttpResponseMessage DownloadResponse(HttpContent content) => new(HttpStatusCode.OK) { Content = content };

downloadHandler.Respond = _ => DownloadResponse(new ByteArrayContent(opaqueBytes));
var downloaded = await downloader.DownloadAsync(downloadUrl);
Check("Tải qua một GET HTTPS trực tiếp và giữ nguyên query", downloadHandler.Calls == 1
    && downloadHandler.Method == HttpMethod.Get && downloadHandler.Uri?.AbsoluteUri == downloadUrl);
Check("Request tải không mang thông tin xác thực", !downloadHandler.HadCredentials);
Check("Trả nguyên byte mà không xác thực nội dung license", downloaded.SequenceEqual(opaqueBytes));

foreach (var (reason, badUrl) in new[]
{
    ("HTTP", "http://license.example.test/result.lic"),
    ("HTTP localhost", "http://127.0.0.1/result.lic"),
    ("file URI", "file:///C:/result.lic"),
    ("URL tương đối", "files/result.lic"),
    ("userinfo", "https://user:password@license.example.test/result.lic"),
    ("fragment", downloadUrl + "#fragment"),
})
{
    var calls = downloadHandler.Calls;
    try { await downloader.DownloadAsync(badUrl); throw new Exception($"URL tải sai ({reason}) chưa bị chặn"); }
    catch (ArgumentException) { Check($"Chặn URL tải sai trước request ({reason})", downloadHandler.Calls == calls); }
}

async Task CheckDownloadFailure(string label, Func<CancellationToken, HttpResponseMessage> respond)
{
    downloadHandler.Respond = respond;
    var calls = downloadHandler.Calls;
    try { await downloader.DownloadAsync(downloadUrl); throw new Exception(label + ": chưa báo lỗi"); }
    catch (InvalidOperationException ex)
    {
        var error = ex.ToString();
        Check(label, downloadHandler.Calls == calls + 1
            && !error.Contains(downloadEndpoint, StringComparison.OrdinalIgnoreCase)
            && !error.Contains(downloadToken, StringComparison.Ordinal));
    }
}

foreach (var status in new[] { HttpStatusCode.PartialContent, HttpStatusCode.Found, HttpStatusCode.BadRequest })
{
    await CheckDownloadFailure($"Từ chối HTTP {(int)status} và không lộ URL/token", _ =>
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(downloadUrl),
            ReasonPhrase = downloadUrl,
        };
        if (status == HttpStatusCode.Found) response.Headers.Location = new Uri(downloadUrl);
        return response;
    });
}
await CheckDownloadFailure("Từ chối text/html và không lộ URL/token", _ =>
    DownloadResponse(new StringContent($"<html>{downloadUrl}</html>", Encoding.UTF8, "text/html")));
await CheckDownloadFailure("Từ chối body rỗng và không lộ URL/token", _ =>
    DownloadResponse(new ByteArrayContent([])));

const int maxDownloadBytes = 64 * 1024;
var maxBody = new byte[maxDownloadBytes];
downloadHandler.Respond = _ => DownloadResponse(new ByteArrayContent(maxBody));
Check("Chấp nhận body đúng 64 KiB", (await downloader.DownloadAsync(downloadUrl)).SequenceEqual(maxBody));
var oversized = new byte[maxDownloadBytes + 1];
await CheckDownloadFailure("Từ chối body quá 64 KiB và không lộ URL/token", _ =>
    DownloadResponse(new ByteArrayContent(oversized)));
await CheckDownloadFailure("Từ chối body quá 64 KiB không có Content-Length và không lộ URL/token", _ =>
    DownloadResponse(new StreamContent(new NonSeekableDownloadStream(oversized))));
await CheckDownloadFailure("Timeout tải báo lỗi và không lộ URL/token", _ =>
    throw new TaskCanceledException(downloadUrl, new TimeoutException()));

using var callerCancellation = new CancellationTokenSource();
var requestCanceled = false;
downloadHandler.Respond = ct =>
{
    callerCancellation.Cancel();
    requestCanceled = ct.IsCancellationRequested;
    ct.ThrowIfCancellationRequested();
    return DownloadResponse(new ByteArrayContent(opaqueBytes));
};
try { await downloader.DownloadAsync(downloadUrl, callerCancellation.Token); throw new Exception("Caller hủy tải chưa được báo"); }
catch (OperationCanceledException) { Check("Caller hủy request tải thì nhận OperationCanceledException", requestCanceled); }

if (args.Length == 2 && args[0] == "--live")
{
    using var liveHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
    var liveClient = new LicensePortalClient(liveHttp);
    var first = await liveClient.SubmitAsync(args[1], hwid, "Kiểm thử từ TanTienQR", "test@example.test", "Yêu cầu từ .NET client");
    var second = await liveClient.SubmitAsync(args[1], hwid, "Kiểm thử từ TanTienQR");
    Check("Client .NET gửi yêu cầu thật lên Worker/D1 local", first.Ok && first.RequestId.Length > 0);
    Check("Gửi lại cùng HWID trả cùng yêu cầu đang chờ", first.RequestId == second.RequestId);
}
Console.WriteLine($"Kết quả: {passed} kiểm tra qua.");

sealed class PortalHandler : HttpMessageHandler
{
    public HttpStatusCode Status = HttpStatusCode.OK;
    public string Response = "{\"ok\":true,\"requestId\":\"test-request\",\"status\":\"pending\"}";
    public string? Body;
    public Uri? Uri;
    public HttpMethod? Method;
    public bool HadCredentials;
    public bool ThrowTimeout;
    public int Calls;
    public Func<CancellationToken, HttpResponseMessage>? Respond;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        if (ThrowTimeout) throw new TaskCanceledException();
        Uri = request.RequestUri;
        Method = request.Method;
        HadCredentials = request.Headers.Authorization is not null || request.Headers.Contains("Cookie")
            || request.Headers.Contains("Proxy-Authorization");
        if (Respond is not null) return Respond(ct);
        Body = await request.Content!.ReadAsStringAsync(ct);
        return new HttpResponseMessage(Status) { Content = new StringContent(Response, Encoding.UTF8, "application/json") };
    }
}

sealed class NonSeekableDownloadStream(byte[] bytes) : MemoryStream(bytes)
{
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
}
