namespace ClassLibraryMT.Scans;

/// <summary>
/// Cấu hình lưu bản ghi quét mã vào SQLite (section <c>Scans</c>).
/// </summary>
public sealed class ScanStoreOptions
{
    private readonly object _runtimePolicyGate = new();
    private ScanStoreRuntimePolicy? _runtimePolicy;
    public event Action? RuntimePolicyChanged;

    /// <summary>Returns a coherent snapshot of live batching and retention policy.</summary>
    public ScanStoreRuntimePolicy GetRuntimePolicy()
    {
        lock (_runtimePolicyGate)
            return _runtimePolicy ??= new(BatchSize, FlushIntervalMs, RetentionDays, PruneIntervalMs);
    }

    /// <summary>Atomically publishes validated policy and wakes the persistence worker.</summary>
    public void ApplyRuntimePolicy(ScanStoreRuntimePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.BatchSize < 1 || policy.FlushIntervalMs < 1 || policy.RetentionDays < 0 || policy.PruneIntervalMs < 1)
            throw new ArgumentOutOfRangeException(nameof(policy));
        lock (_runtimePolicyGate)
        {
            _runtimePolicy = policy;
            BatchSize = policy.BatchSize; FlushIntervalMs = policy.FlushIntervalMs;
            RetentionDays = policy.RetentionDays; PruneIntervalMs = policy.PruneIntervalMs;
        }
        RuntimePolicyChanged?.Invoke();
    }
    /// <summary>
    /// Đường dẫn file database.
    ///
    /// Nếu là đường dẫn tương đối thì được hiểu là tương đối so với thư mục
    /// ứng dụng (<see cref="AppContext.BaseDirectory"/>). Mặc định
    /// <c>logs/scans.db</c>.
    /// </summary>
    public string Path { get; set; } = "logs/scans.db";

    /// <summary>
    /// Số bản ghi tối đa gom được trước khi ghi xuống database.
    /// Mặc định <c>100</c>.
    /// </summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>
    /// Chu kỳ (ms) flush batch xuống database khi chưa đủ <see cref="BatchSize"/>.
    /// Mặc định <c>100</c>.
    /// </summary>
    public int FlushIntervalMs { get; set; } = 100;

    /// <summary>
    /// Sức chứa tối đa của hàng đợi ghi. Khi đầy, producer chờ worker ghi
    /// xuống SQLite thay vì bỏ bản ghi.
    /// </summary>
    public int QueueCapacity { get; set; } = 20_000;

    /// <summary>
    /// Số ngày giữ lại bản ghi. <c>0</c> nghĩa là giữ vĩnh viễn.
    /// Mặc định <c>0</c> (giữ vĩnh viễn — dữ liệu sản xuất cần đầy đủ).
    /// </summary>
    public int RetentionDays { get; set; }

    /// <summary>
    /// Chu kỳ (ms) chạy prune theo retention. Mặc định <c>3600000</c> (1 giờ).
    /// </summary>
    public long PruneIntervalMs { get; set; } = 3_600_000;

    /// <summary>Đường dẫn file database đã phân giải thành đường dẫn tuyệt đối.</summary>
    public string ResolveFullPath()
    {
        if (string.IsNullOrWhiteSpace(Path))
            return System.IO.Path.Combine(AppContext.BaseDirectory, "logs", "scans.db");

        return System.IO.Path.IsPathRooted(Path)
            ? Path
            : System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, Path));
    }
}

/// <summary>Immutable snapshot used by the running scan persistence worker.</summary>
public sealed record ScanStoreRuntimePolicy(int BatchSize, int FlushIntervalMs, int RetentionDays, long PruneIntervalMs);
