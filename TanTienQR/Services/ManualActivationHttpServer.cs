using System.Net;
using System.Text;
using System.Text.Json;
using ClassLibraryMT.Scans;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TanTienQR.Services;

/// <summary>Always-on dedicated PDA listener; unrelated to desktop tab/scanner lifetime.</summary>
internal sealed class ManualActivationHttpServer : IHostedService, IDisposable
{
    private readonly ManualActivationService _service;
    private readonly IScanRecordQuery _scanQuery;
    private readonly IScanRecordWriter _scanWriter;
    private readonly ManualActivationOptions _options;
    private readonly ILogger<ManualActivationHttpServer> _logger;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots;
    private readonly object _gate = new();
    private readonly HashSet<Task> _requests = [];
    private Task _acceptLoop = Task.CompletedTask;
    private bool _started;
    private int _disposed;
    private volatile bool _running;
    private string _lastError = "";
    public bool IsRunning => _running;
    public bool IsListening => IsRunning;
    public event Action? StateChanged;
    public string LastError => Volatile.Read(ref _lastError);
    public string Endpoint => _options.HttpPrefix;
    public string StatusText => IsRunning ? "PDA HTTP đang nghe: " + Endpoint
        : LastError.Length > 0 ? "PDA HTTP chưa sẵn sàng: " + LastError : "PDA HTTP chưa chạy.";

    private void NotifyState()
    {
        if (StateChanged is not { } changed) return;
        foreach (Action observer in changed.GetInvocationList())
            try { observer(); } catch (Exception ex) { _logger.LogError(ex, "PDA state observer failed."); }
    }

    public ManualActivationHttpServer(ManualActivationService service, IScanRecordQuery scanQuery,
        IScanRecordWriter scanWriter, IOptions<ManualActivationOptions> options,
        ILogger<ManualActivationHttpServer> logger)
    {
        _service = service; _scanQuery = scanQuery; _scanWriter = scanWriter; _options = options.Value; _logger = logger;
        _slots = new SemaphoreSlim(Math.Clamp(_options.MaxConcurrentRequests, 1, 256));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_started) return Task.CompletedTask;
            _started = true;
            try
            {
                _listener.Prefixes.Add(_options.HttpPrefix);
                _listener.Start(); _running = true;
                NotifyState();
                _acceptLoop = AcceptAsync();
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _lastError, ex.Message);
                _logger.LogError(ex, "Không mở được PDA HTTP {Prefix}; kiểm tra URL ACL/port.", _options.HttpPrefix);
                NotifyState();
            }
        }
        return Task.CompletedTask;
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var context = await _listener.GetContextAsync().WaitAsync(_stop.Token).ConfigureAwait(false);
                if (!_slots.Wait(0))
                {
                    context.Response.StatusCode = 429; context.Response.Close(); continue;
                }
                var task = HandleAsync(context);
                lock (_gate) _requests.Add(task);
                _ = ObserveAsync(task);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (HttpListenerException) when (_stop.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Volatile.Write(ref _lastError, ex.Message); _logger.LogError(ex, "PDA HTTP listener stopped unexpectedly.");
        }
        finally { _running = false; NotifyState(); }
    }

    private async Task ObserveAsync(Task task)
    {
        try { await task.ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogError(ex, "PDA request failed."); }
        finally { lock (_gate) _requests.Remove(task); _slots.Release(); }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request; var response = context.Response;
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(_options.RequestTimeoutSeconds, 1, 120)));
        try
        {
            var path = ResolvePath(request.Url);
            if (request.HttpMethod == "GET" && path is "/" or "/manual-activation")
            {
                response.ContentType = "text/html; charset=utf-8";
                await WriteAsync(response, Encoding.UTF8.GetBytes(FormHtml), deadline.Token).ConfigureAwait(false);
                return;
            }
            if (request.HttpMethod == "GET" && path == "/code-lookup")
            {
                response.ContentType = "text/html; charset=utf-8";
                await WriteAsync(response, Encoding.UTF8.GetBytes(CodeLookupHtml), deadline.Token).ConfigureAwait(false);
                return;
            }
            if (request.HttpMethod == "GET" && path == "/api/manual-activation/status")
            {
                var recent = await _service.GetRecentAsync(10, deadline.Token).ConfigureAwait(false);
                await WriteJsonAsync(response, writer =>
                {
                    writer.WriteStartArray(); foreach (var result in recent) WriteResult(writer, result); writer.WriteEndArray();
                }, deadline.Token).ConfigureAwait(false);
                return;
            }
            if (request.HttpMethod == "POST" && path == "/api/code-lookup")
            {
                if (!IsSameOrigin(request)) { response.StatusCode = 403; return; }
                var lookupBodyLimit = Math.Clamp(_options.MaxBodyBytes, 256, 1024 * 1024);
                if (request.ContentLength64 > lookupBodyLimit) { response.StatusCode = 413; return; }
                if (!string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
                { response.StatusCode = 415; return; }

                var lookupPayload = await ReadBodyAsync(request.InputStream, lookupBodyLimit, deadline.Token).ConfigureAwait(false);
                using var document = JsonDocument.Parse(lookupPayload);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("codeContent", out var value)
                    || value.ValueKind != JsonValueKind.String) { response.StatusCode = 400; return; }
                var lookupCode = value.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(lookupCode) || lookupCode.Length > Math.Clamp(_options.MaxCodeLength, 1, 65536))
                { response.StatusCode = 400; return; }

                // Match desktop lookup semantics exactly and make a just-finished scan visible.
                await _scanWriter.FlushAsync(deadline.Token).ConfigureAwait(false);
                var result = await _scanQuery.GetAsync(new ScanRecordFilter { CodeContentEquals = lookupCode },
                    page: 1, pageSize: 200, cancellationToken: deadline.Token).ConfigureAwait(false);
                await WriteJsonAsync(response, writer =>
                {
                    writer.WriteStartObject(); writer.WriteString("codeContent", lookupCode);
                    writer.WriteNumber("totalCount", result.TotalCount); writer.WriteStartArray("items");
                    foreach (var row in result.Items) WriteLookupResult(writer, row);
                    writer.WriteEndArray(); writer.WriteEndObject();
                }, deadline.Token).ConfigureAwait(false);
                return;
            }
            if (request.HttpMethod != "POST" || path != "/api/manual-activation")
            { response.StatusCode = 404; return; }
            // Browser callers must originate from this listener. Native PDA clients may omit Origin.
            if (!IsSameOrigin(request)) { response.StatusCode = 403; return; }
            var bodyLimit = Math.Clamp(_options.MaxBodyBytes, 256, 1024 * 1024);
            if (request.ContentLength64 > bodyLimit) { response.StatusCode = 413; return; }
            var payload = await ReadBodyAsync(request.InputStream, bodyLimit, deadline.Token).ConfigureAwait(false);
            string code, source;
            var mediaType = request.ContentType?.Split(';')[0].Trim();
            if (string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            {
                using var document = JsonDocument.Parse(payload);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("codeContent", out var value)
                    || value.ValueKind != JsonValueKind.String) { response.StatusCode = 400; return; }
                code = value.GetString() ?? "";
                source = root.TryGetProperty("source", out var sourceValue) && sourceValue.ValueKind == JsonValueKind.String
                    ? sourceValue.GetString() ?? "PDA" : "PDA";
            }
            else if (string.Equals(mediaType, "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            {
                var fields = Encoding.UTF8.GetString(payload).Split('&').Select(pair => pair.Split('=', 2))
                    .GroupBy(pair => WebUtility.UrlDecode(pair[0]), StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => WebUtility.UrlDecode(group.First().Length > 1 ? group.First()[1] : ""), StringComparer.Ordinal);
                code = fields.GetValueOrDefault("codeContent", ""); source = fields.GetValueOrDefault("source", "PDA");
            }
            else { response.StatusCode = 415; return; }
            var outcome = await _service.SubmitAsync(code, source, deadline.Token).ConfigureAwait(false);
            response.StatusCode = outcome.Status == "Overload" ? 429 : outcome.Status is "Stopped" or "AuditError" ? 503 : 200;
            // Admission is independent of request cancellation. Response may be unwritable if PDA left;
            // the completed result is still in the dedicated audit and scans/outbox remain published.
            await WriteJsonAsync(response, writer => WriteResult(writer, outcome), deadline.Token).ConfigureAwait(false);
        }
        catch (BodyTooLargeException) { response.StatusCode = 413; }
        catch (JsonException) { response.StatusCode = 400; }
        catch (OperationCanceledException) { try { response.StatusCode = 408; } catch (ObjectDisposedException) { } }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PDA HTTP request failed.");
            try { response.StatusCode = 500; } catch (ObjectDisposedException) { }
        }
        finally { try { response.Close(); } catch (Exception ex) { _logger.LogDebug(ex, "PDA connection already closed."); } }
    }

    private bool IsSameOrigin(HttpListenerRequest request)
    {
        // Native PDA clients may omit Origin; browser calls must originate from this listener.
        // A Cloudflare Tunnel terminates TLS before forwarding to HttpListener, so request.Url
        // is usually http://... while the browser Origin is https://<tunnel-host>. Use Cloudflare's
        // visitor scheme header to compare against the public origin. Do not trust generic
        // Forwarded/X-Forwarded-Host values supplied directly to the listener.
        if (request.Headers["Origin"] is not { Length: > 0 } origin) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri) || request.Url is not { } url)
            return false;

        var publicBase = Uri.TryCreate(_options.PublicBaseUrl?.Trim(), UriKind.Absolute, out var configuredBase)
            ? configuredBase : null;
        var scheme = FirstNonEmpty(TryGetCloudflareScheme(request.Headers["CF-Visitor"]),
            request.Headers["X-Forwarded-Proto"], publicBase?.Scheme, url.Scheme);
        var host = FirstNonEmpty(publicBase?.Authority, request.Headers["Host"], url.Authority);
        if (!Uri.TryCreate($"{scheme}://{host}", UriKind.Absolute, out var expected)) return false;

        return string.Equals(originUri.Scheme, expected.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(originUri.Host, expected.Host, StringComparison.OrdinalIgnoreCase)
            && EffectivePort(originUri) == EffectivePort(expected);
    }

    private string ResolvePath(Uri? requestUrl)
    {
        var path = requestUrl?.AbsolutePath ?? "";
        if (!Uri.TryCreate(_options.PublicBaseUrl?.Trim(), UriKind.Absolute, out var publicUri))
            return path;

        var basePath = publicUri.AbsolutePath.TrimEnd('/');
        if (basePath.Length == 0) return path;
        if (string.Equals(path, basePath, StringComparison.Ordinal)) return "/";
        return path.StartsWith(basePath + "/", StringComparison.Ordinal)
            ? path[basePath.Length..]
            : path;
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    private static int EffectivePort(Uri uri) => uri.IsDefaultPort
        ? uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? 443 : 80
        : uri.Port;

    private static string? TryGetCloudflareScheme(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            using var json = JsonDocument.Parse(value);
            return json.RootElement.TryGetProperty("scheme", out var scheme)
                && scheme.ValueKind == JsonValueKind.String ? scheme.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static void WriteLookupResult(Utf8JsonWriter writer, ScanRecordEntity row)
    {
        writer.WriteStartObject(); writer.WriteString("codeContent", row.CodeContent);
        writer.WriteString("receivedUtc", row.ReceivedUtc); writer.WriteString("status", row.Status);
        writer.WriteString("plcResult", row.PlcResult); writer.WriteString("orderNo", row.OrderNo);
        writer.WriteNumber("processingTimeMs", row.ProcessingTimeMs); writer.WriteString("sendStatus", row.SendStatus);
        writer.WriteString("sendMessage", row.SendMessage); writer.WriteEndObject();
    }

    private static async Task<byte[]> ReadBodyAsync(Stream input, int limit, CancellationToken ct)
    {
        using var output = new MemoryStream(); var buffer = new byte[Math.Min(limit + 1, 4096)];
        while (true)
        {
            var count = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (count == 0) break;
            if (output.Length + count > limit) throw new BodyTooLargeException();
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, Action<Utf8JsonWriter> write, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) { write(writer); writer.Flush(); }
        response.ContentType = "application/json; charset=utf-8";
        await WriteAsync(response, buffer.ToArray(), ct).ConfigureAwait(false);
    }

    private static async Task WriteAsync(HttpListenerResponse response, byte[] bytes, CancellationToken ct)
    {
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    private static void WriteResult(Utf8JsonWriter writer, ManualActivationResult result)
    {
        writer.WriteStartObject();
        writer.WriteString("id", result.Id); writer.WriteString("codeContent", result.CodeContent);
        writer.WriteString("source", result.Source); writer.WriteString("status", result.Status);
        writer.WriteString("message", result.Message); writer.WriteString("orderNo", result.OrderNo);
        writer.WriteString("receivedUtc", result.ReceivedUtc); writer.WriteBoolean("success", result.Success);
        writer.WriteBoolean("auditPersisted", result.AuditPersisted); writer.WriteEndObject();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stop.Cancel(); _running = false;
        NotifyState();
        if (_listener.IsListening) _listener.Stop();
        await _acceptLoop.WaitAsync(cancellationToken).ConfigureAwait(false);
        Task[] requests; lock (_gate) requests = _requests.ToArray();
        await Task.WhenAll(requests).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel(); _listener.Close();
        // Requests can still be unwinding after a host shutdown timeout. Their token/semaphore
        // remain valid until normal GC instead of being disposed underneath those continuations.
    }

    private sealed class BodyTooLargeException : Exception { }

    internal const string FormHtml = """
        <!doctype html><html lang="vi"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1"><title>Thêm mã</title>
        <style>body{font:18px system-ui;max-width:38rem;margin:2rem auto;padding:0 1rem;color:#162b3d;background:#f5f7fa}h1{font-size:1.55rem}label{display:block;margin:1rem 0 .5rem}input,button{box-sizing:border-box;width:100%;font:inherit;padding:.8rem;border-radius:.5rem}input{border:1px solid #8498aa}button{margin-top:.8rem;border:0;color:white;background:#146b63}#result{white-space:pre-wrap;overflow-wrap:anywhere}li{margin:1rem 0;overflow-wrap:anywhere}</style>
        </head><body><h1>Thêm mã</h1><p>Quét mã GS1 của PO đang chạy. Enter để gửi.</p>
        <form id="activation" action="api/manual-activation" method="post"><label for="codeContent">Nội dung mã</label>
        <input id="codeContent" name="codeContent" autofocus autocomplete="off" autocapitalize="off" spellcheck="false" required>
        <button id="submit" type="submit">Thêm mã</button></form><p id="result" role="status" aria-live="polite"></p>
        <h2>10 lần gần nhất</h2><ol id="history"></ol>
        <script>const form=document.getElementById('activation'),code=document.getElementById('codeContent'),button=document.getElementById('submit'),result=document.getElementById('result'),history=document.getElementById('history');
        async function recent(){try{const r=await fetch('api/manual-activation/status');if(!r.ok)return;const rows=await r.json();history.replaceChildren();for(const row of rows){const li=document.createElement('li');li.textContent=row.status+' · '+row.codeContent+'\n'+row.message;history.appendChild(li);}}catch{}}
        form.addEventListener('submit',async e=>{e.preventDefault();if(button.disabled)return;button.disabled=true;result.textContent='Đang xử lý…';try{const r=await fetch(form.action,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({codeContent:code.value,source:'PDA'})});const row=await r.json();result.textContent=row.status+' — '+row.message;code.value='';await recent();}catch{result.textContent='Mất kết nối. Kiểm tra 10 lần gần nhất trước khi quét lại.';}finally{button.disabled=false;code.focus();}});recent();window.addEventListener('pageshow',()=>code.focus());</script>
        </body></html>
        """;

    internal const string CodeLookupHtml = """
        <!doctype html><html lang="vi"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1"><title>Tra cứu mã</title>
        <style>
        *{box-sizing:border-box}body{font:18px system-ui;max-width:42rem;margin:1.5rem auto;padding:0 1rem;color:#162b3d;background:#f5f7fa}
        h1{font-size:1.55rem;margin:.4rem 0}p{line-height:1.45}.hint{color:#526577;font-size:.95rem}
        label{display:block;margin:1rem 0 .5rem}input,button{width:100%;font:inherit;padding:.8rem;border-radius:.5rem}
        input{border:1px solid #8498aa;background:white}button{margin-top:.65rem;border:0;color:white;background:#146b63;font-weight:650}
        button:disabled{opacity:.6}#message{white-space:pre-wrap;overflow-wrap:anywhere;min-height:1.5rem}
        .card{background:white;border:1px solid #d4dee6;border-radius:.65rem;padding:.9rem;margin:.75rem 0;overflow-wrap:anywhere}
        .code{font: .95rem ui-monospace,monospace;word-break:break-all}.meta{font-size:.9rem;color:#526577;margin:.35rem 0}
        .empty{color:#526577}a{color:#146b63}
        </style></head><body><h1>Tra cứu mã</h1>
        <p class="hint">Quét hoặc nhập nguyên nội dung mã để xem các lần mã đã chạy qua hệ thống. Enter để tra cứu.</p>
        <form id="lookup"><label for="codeContent">Nội dung mã</label>
        <input id="codeContent" name="codeContent" autofocus autocomplete="off" autocapitalize="off" spellcheck="false" required>
        <button id="submit" type="submit">Tra cứu</button></form>
        <p id="message" role="status" aria-live="polite"></p><section id="results" aria-live="polite"></section>
        <p class="hint"><a href="manual-activation">Mở trang Thêm mã</a></p>
        <script>
        const form=document.getElementById('lookup'),code=document.getElementById('codeContent'),button=document.getElementById('submit'),message=document.getElementById('message'),results=document.getElementById('results');
        function addLine(parent,label,value){const line=document.createElement('p');line.className='meta';line.textContent=label+': '+(value||'—');parent.appendChild(line);}
        form.addEventListener('submit',async e=>{e.preventDefault();if(button.disabled)return;button.disabled=true;message.textContent='Đang tra cứu…';results.replaceChildren();try{
          const r=await fetch('api/code-lookup',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({codeContent:code.value})});
          if(!r.ok)throw new Error(r.status===400?'Mã trống hoặc vượt giới hạn.':'Không truy cập được dữ liệu tra cứu.');
          const data=await r.json();message.textContent=data.totalCount?`Tìm thấy ${data.totalCount} lần quét.`:'Không tìm thấy mã đã quét qua hệ thống.';
          for(const row of data.items){const card=document.createElement('article');card.className='card';const full=document.createElement('div');full.className='code';full.textContent=row.codeContent;card.appendChild(full);
            addLine(card,'Thời gian',new Date(row.receivedUtc).toLocaleString('vi-VN'));
            addLine(card,'Kết quả',row.status);addLine(card,'Gửi PLC',row.plcResult);addLine(card,'Lệnh sản xuất (PO)',row.orderNo);
            addLine(card,'Gửi Checkee',row.sendStatus||'Chưa gửi');if(row.sendMessage)addLine(card,'Chi tiết Checkee',row.sendMessage);
            addLine(card,'Thời gian xử lý',Number(row.processingTimeMs).toLocaleString('vi-VN')+' ms');results.appendChild(card);}
          }catch(err){message.textContent=err.message||'Mất kết nối. Thử lại sau.';}finally{button.disabled=false;code.focus();code.select();}});
        window.addEventListener('pageshow',()=>code.focus());
        </script></body></html>
        """;
}
