namespace ClassLibraryMT.Logging;

/// <summary>
/// Cấu hình trang Lịch sử thao tác (section <c>Logging:History</c>).
/// </summary>
public sealed class LoggingHistoryOptions
{
    private readonly object _runtimePolicyGate = new();
    private LoggingHistoryRuntimePolicy? _runtimePolicy;
    public event Action? RuntimePolicyChanged;

    public LoggingHistoryRuntimePolicy GetRuntimePolicy()
    {
        lock (_runtimePolicyGate) return _runtimePolicy ??= new(Enabled, PageSize);
    }

    public void ApplyRuntimePolicy(LoggingHistoryRuntimePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.PageSize < 1 || policy.PageSize > 10000) throw new ArgumentOutOfRangeException(nameof(policy));
        lock (_runtimePolicyGate)
        {
            _runtimePolicy = policy;
            Enabled = policy.Enabled; PageSize = policy.PageSize;
        }
        RuntimePolicyChanged?.Invoke();
    }
    /// <summary>
    /// Có hiển thị mục nhà phát triển (trang Lịch sử) hay không.
    /// Mặc định <c>true</c>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Số bản ghi tải mỗi trang.
    /// Mặc định <c>200</c>.
    /// </summary>
    public int PageSize { get; set; } = 200;
}

public sealed record LoggingHistoryRuntimePolicy(bool Enabled, int PageSize);
