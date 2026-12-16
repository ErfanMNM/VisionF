using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using ClassLibraryMT.Auth;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Po;
using ClassLibraryMT.Scans;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TanTienQR.Services;
using TanTienQR.ViewModels;

internal static class Program
{
    private static int _checks;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(6);
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "VisionF-RuntimePolicy-" + Guid.NewGuid().ToString("N"));

    public static int Main()
    {
        Directory.CreateDirectory(Root);
        AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
        try
        {
            // Giữ UI dispatcher ở luồng Main; consumer DB/worker chạy nền.
            Pump(AuthAsync());
            Pump(LoggingAsync());
            Pump(ScansAsync());
            History();
            Console.WriteLine($"RuntimePolicyTests: {_checks} assertions đạt; sandbox={Root}");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        _checks++; Console.WriteLine("[OK] " + label);
    }

    private static void Pump(Task task)
    {
        var deadline = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
            if (deadline.Elapsed > Deadline * 4) throw new TimeoutException("Test không hoàn tất đúng hạn.");
        }
        task.GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > Deadline) throw new TimeoutException("Consumer chưa nhận policy mới.");
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private static async Task AuthAsync()
    {
        var path = Path.Combine(Root, "users.db");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:DbPath"] = path, ["Auth:MaxFailedAttempts"] = "5",
            ["Auth:LockoutMinutes"] = "1", ["Auth:Pbkdf2Iterations"] = "10000",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration); services.AddLogging(); services.AddAuth(configuration);
        await using var provider = services.BuildServiceProvider();
        var users = provider.GetRequiredService<IUserService>();
        var options = provider.GetRequiredService<IOptions<AuthOptions>>().Value;
        Check((await users.CreateAsync("first-user", "First", "before123", UserRole.Operator)).Ok, "Auth tạo tài khoản bằng consumer thật");
        Check((await Scalar(path, "SELECT PasswordHash FROM Users WHERE Username='first-user';"))!.ToString()!.StartsWith("PBKDF2-SHA256$10000$"), "Hash ban đầu giữ policy 10000");
        options.ApplyRuntimePolicy(new(2, 7, 12000));
        Check((await users.CreateAsync("new-user", "New", "after123", UserRole.Operator)).Ok, "Cùng UserService nhận policy tạo mật khẩu mới");
        Check((await Scalar(path, "SELECT PasswordHash FROM Users WHERE Username='new-user';"))!.ToString()!.StartsWith("PBKDF2-SHA256$12000$"), "Pbkdf2Iterations mới thực sự được dùng khi ghi DB");
        Check((await users.AuthenticateAsync("first-user", "before123")).Ok, "Mật khẩu có hash cũ vẫn đăng nhập được");
        await users.AuthenticateAsync("first-user", "wrong1");
        var locked = await users.AuthenticateAsync("first-user", "wrong2");
        var account = (await users.GetByUsernameAsync("first-user"))!;
        Check(!locked.Ok && account.FailedAttempts == 2 && account.LockedUntilUtc > DateTime.UtcNow.AddMinutes(6), "Ngưỡng sai 2 lần và lockout 7 phút áp dụng trong cùng service");
        Check((await users.ResetPasswordAsync(account.Id, "reset123")).Ok, "ResetPassword tiếp tục dùng consumer cũ");
        Check((await Scalar(path, "SELECT PasswordHash FROM Users WHERE Username='first-user';"))!.ToString()!.StartsWith("PBKDF2-SHA256$12000$"), "ResetPassword ghi hash theo policy mới");
        options.ApplyRuntimePolicy(new(5, 1, 10000));
        Check((await users.SetPasswordAsync(account.Id, "reset123", "restored123")).Ok, "Rollback policy cho cùng UserService thành công");
        Check((await Scalar(path, "SELECT PasswordHash FROM Users WHERE Username='first-user';"))!.ToString()!.StartsWith("PBKDF2-SHA256$10000$"), "SetPassword dùng lại Pbkdf2Iterations đã rollback");
    }

    private static async Task LoggingAsync()
    {
        var path = Path.Combine(Root, "logs.db");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:Sqlite:Path"] = path, ["Logging:Sqlite:MinLevel"] = "Error",
            ["Logging:Sqlite:BatchSize"] = "1000", ["Logging:Sqlite:FlushIntervalMs"] = "60000",
            ["Logging:Sqlite:RetentionDays"] = "0", ["Logging:Sqlite:PruneIntervalMs"] = "31536000000",
        }).Build();
        var services = new ServiceCollection(); services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(); services.AddSqliteLogging(configuration);
        await using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<SqliteLoggingOptions>>().Value;
        var writer = provider.GetRequiredService<SqliteLogWriter>();
        var loggerProvider = provider.GetServices<ILoggerProvider>().OfType<SqliteLoggerProvider>().Single();
        var logger = loggerProvider.CreateLogger("existing-logger");
        var actions = provider.GetRequiredService<IUserActionLogger>();
        Check(!logger.IsEnabled(LogLevel.Warning), "Logger có sẵn giữ threshold ban đầu");
        Check(options.PruneIntervalMs == 31_536_000_000L, "Logging bind PruneIntervalMs dài hơn int không mất giá trị");
        writer.Enqueue(new AppLogEntry { TimestampUtc = DateTime.UtcNow, Level = "Warning", Message = "pending-batch" });
        await Task.Delay(75).ConfigureAwait(false);
        Check(writer.WrittenCount == 0, "Logging giữ batch đang chờ theo policy ban đầu");
        options.ApplyRuntimePolicy(new(LogLevel.Warning, 0, false, 1, 60000, 31_536_000_000L));
        await Eventually(() => writer.WrittenCount == 1).ConfigureAwait(false);
        Check(logger.IsEnabled(LogLevel.Warning), "Logger có sẵn nhận MinLevel mới từ event policy");
        Check(writer.WrittenCount == 1, "Giảm BatchSize đánh thức writer và flush batch đang chờ");
        actions.Log("disabled-action");
        await writer.FlushAsync().WaitAsync(Deadline).ConfigureAwait(false);
        Check(Convert.ToInt64(await Scalar(path, "SELECT COUNT(*) FROM UserActions;")) == 0, "EnableUserActions=false chặn consumer thật");
        options.ApplyRuntimePolicy(new(LogLevel.Warning, 0, true, 1000, 60000, 31_536_000_000L));
        logger.LogWarning("interval-pending");
        await Task.Delay(60).ConfigureAwait(false);
        options.ApplyRuntimePolicy(new(LogLevel.Warning, 0, true, 1000, 25, 31_536_000_000L));
        await Eventually(() => writer.WrittenCount == 2).ConfigureAwait(false);
        Check(writer.WrittenCount == 2, "Giảm FlushIntervalMs tác động writer đang đợi");
        actions.Log("enabled-action");
        writer.Enqueue(new AppLogEntry { TimestampUtc = DateTime.UtcNow.AddDays(-30), Level = "Warning", Message = "stale" });
        await writer.FlushAsync().WaitAsync(Deadline).ConfigureAwait(false);
        Check(Convert.ToInt64(await Scalar(path, "SELECT COUNT(*) FROM UserActions;")) == 1, "Bật lại UserActions hoạt động trong cùng logger");
        options.ApplyRuntimePolicy(new(LogLevel.Error, 7, true, 1000, 25, 1));
        await Eventually(() => Convert.ToInt64(Scalar(path, "SELECT COUNT(*) FROM AppLogs WHERE Message='stale';").GetAwaiter().GetResult()) == 0).ConfigureAwait(false);
        Check(Convert.ToInt64(await Scalar(path, "SELECT COUNT(*) FROM AppLogs;")) == 2, "RetentionDays và PruneIntervalMs mới dọn đúng record cũ trên worker hiện có");
        Check(!logger.IsEnabled(LogLevel.Warning), "Rollback threshold chặn Warning trên cùng logger");
        await writer.VerifyHealthyAsync().WaitAsync(Deadline).ConfigureAwait(false);
    }

    private static async Task ScansAsync()
    {
        var options = new ScanStoreOptions { BatchSize = 100, FlushIntervalMs = 60000, QueueCapacity = 16, PruneIntervalMs = 31_536_000_000L };
        var store = new RecordingScanStore();
        var poStore = new PoStore(Path.Combine(Root, "po"));
        var po = new ProductionOrderService(new NoNetworkPoClient(), poStore, new PoHistoryStore(poStore.DbRoot), new PoCodeCache());
        using var worker = new ScanPersistenceWorker(store, poStore, po, new ScanIntakeGate(), Options.Create(options), NullLogger<ScanPersistenceWorker>.Instance);
        await worker.StartAsync(CancellationToken.None).ConfigureAwait(false);
        worker.TryReserve()!.Publish(new ScanRecordEntity { ReceivedUtc = DateTime.UtcNow, CodeContent = "pending", Status = ScanStatuses.Fail });
        await Task.Delay(70).ConfigureAwait(false);
        Check(store.PersistCount == 0, "Scan worker giữ pending batch theo policy ban đầu");
        options.ApplyRuntimePolicy(new(1, 60000, 0, 31_536_000_000L));
        await Eventually(() => store.PersistCount == 1).ConfigureAwait(false);
        Check(store.PersistCount == 1, "Giảm Scan BatchSize flush reservation đang chờ trong cùng worker");
        options.ApplyRuntimePolicy(new(100, 60000, 0, 31_536_000_000L));
        worker.TryReserve()!.Publish(new ScanRecordEntity { ReceivedUtc = DateTime.UtcNow, CodeContent = "timed", Status = ScanStatuses.Fail });
        await Task.Delay(50).ConfigureAwait(false);
        options.ApplyRuntimePolicy(new(100, 20, 3, 1));
        await Eventually(() => store.PersistCount == 2 && store.PruneCutoffs.Count > 0).ConfigureAwait(false);
        Check(store.PersistCount == 2, "FlushIntervalMs mới đánh thức Scan worker không restart");
        Check(Math.Abs((DateTime.UtcNow.AddDays(-3) - store.PruneCutoffs.Last()).TotalSeconds) < 5, "RetentionDays/PruneIntervalMs mới đi tới Scan persistence store");
        options.ApplyRuntimePolicy(new(100, 20, 0, 31_536_000_000L));
        var previous = store.PruneCutoffs.Count;
        await Task.Delay(75).ConfigureAwait(false);
        Check(store.PruneCutoffs.Count == previous && worker.RuntimePolicy.PruneIntervalMs == 31_536_000_000L, "Rollback retention dừng prune, giữ nguyên long interval");
        await worker.StopAsync(CancellationToken.None).WaitAsync(Deadline).ConfigureAwait(false);
    }

    private static void History()
    {
        var options = new LoggingHistoryOptions { Enabled = true, PageSize = 2 };
        var query = new RecordingHistoryQuery();
        using var vm = new HistoryViewModel(query, new NoActionLog(), Options.Create(options));
        Pump(vm.LoadAsync());
        Check(vm.Items.Count == 2 && query.LastPageSize == 2, "HistoryViewModel ban đầu dùng PageSize bound");
        var changes = 0; vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.IsHistoryEnabled)) changes++; };
        options.ApplyRuntimePolicy(new(false, 3));
        Dispatcher.UIThread.RunJobs();
        var previous = query.Calls; Pump(vm.LoadAsync());
        Check(!vm.IsHistoryEnabled && vm.Items.Count == 0 && query.Calls == previous, "Tắt History trên cùng VM ẩn dữ liệu và chặn query");
        options.ApplyRuntimePolicy(new(true, 3));
        Dispatcher.UIThread.RunJobs();
        Check(vm.IsHistoryEnabled && vm.Items.Count == 3 && query.LastPageSize == 3, "Bật History và PageSize mới reload cùng VM");
        query.BlockNext = true; var stale = vm.LoadAsync();
        options.ApplyRuntimePolicy(new(false, 3));
        query.Release(); Pump(stale);
        Check(vm.Items.Count == 0 && !vm.IsHistoryEnabled, "Query cũ hoàn tất sau disable không ghi đè trạng thái mới");
        Check(changes == 3, "History thông báo IsHistoryEnabled mỗi lần policy đổi");
    }

    private static async Task<object?> Scalar(string path, string sql)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        await db.OpenAsync().ConfigureAwait(false); await using var command = db.CreateCommand(); command.CommandText = sql;
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private sealed class RecordingScanStore : IScanPersistenceStore
    {
        private int _persistCount;
        public int PersistCount => Volatile.Read(ref _persistCount);
        public ConcurrentQueue<DateTime> PruneCutoffs { get; } = new();
        public Task PersistBatchAsync(IReadOnlyList<ScanPersistenceEnvelope> batch, CancellationToken ct = default) { Interlocked.Add(ref _persistCount, batch.Count); return Task.CompletedTask; }
        public Task<IReadOnlyList<ScanPersistenceEnvelope>> GetPendingAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ScanPersistenceEnvelope>>([]);
        public Task CompleteAsync(IReadOnlyList<string> eventIds, CancellationToken ct = default) => Task.CompletedTask;
        public Task VerifyHealthyAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<int> PruneAsync(DateTime cutoff, CancellationToken ct = default) { PruneCutoffs.Enqueue(cutoff); return Task.FromResult(0); }
    }

    private sealed class RecordingHistoryQuery : ILogQueryService
    {
        public int Calls; public int LastPageSize; public bool BlockNext; private TaskCompletionSource? _release;
        public void Release() => _release!.SetResult();
        public async Task<PagedResult<UserActionEntry>> GetUserActionsAsync(UserActionFilter? filter = null, int page = 1, int pageSize = 200, CancellationToken cancellationToken = default)
        {
            Calls++; LastPageSize = pageSize;
            if (BlockNext) { BlockNext = false; _release = new(TaskCreationOptions.RunContinuationsAsynchronously); await _release.Task; }
            return new() { Page = 1, PageSize = pageSize, TotalCount = pageSize, Items = Enumerable.Range(0, pageSize).Select(i => new UserActionEntry { Action = "test-" + i, TimestampUtc = DateTime.UtcNow }).ToArray() };
        }
        public Task<PagedResult<AppLogEntry>> GetAppLogsAsync(AppLogFilter? filter = null, int page = 1, int pageSize = 200, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Dictionary<string, long>> GetUserActionCountsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class NoActionLog : IUserActionLogger
    {
        public void Log(string action, string? target = null, string? detail = null, string? result = null) { }
        public Task LogAsync(string action, string? target = null, string? detail = null, string? result = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoNetworkPoClient : IPoClient
    {
        public Task<IReadOnlyList<ProductionOrder>> GetOrdersAsync(bool includeCompleted = false, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<PoCode>> GetCodesAsync(string orderNo, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ProductionOrder?> CreateOrderAsync(string orderNo, int orderQty, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
