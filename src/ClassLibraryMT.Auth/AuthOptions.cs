using System.IO;

namespace ClassLibraryMT.Auth;

/// <summary>
/// Cấu hình xác thực (section <c>Auth</c> trong appsettings.json).
/// </summary>
public sealed class AuthOptions
{
    private readonly object _runtimePolicyGate = new();
    private AuthRuntimePolicy? _runtimePolicy;
    /// <summary>
    /// Đường dẫn file database tài khoản.
    ///
    /// Nếu là đường dẫn tương đối thì được hiểu là tương đối so với thư mục
    /// ứng dụng (<see cref="AppContext.BaseDirectory"/>). Mặc định
    /// <c>logs/users.db</c>.
    /// </summary>
    public string DbPath { get; set; } = "logs/users.db";

    /// <summary>
    /// Số lần đăng nhập sai liên tiếp trước khi khoá tài khoản.
    /// Mặc định <c>5</c>.
    /// </summary>
    public int MaxFailedAttempts { get; set; } = 5;

    /// <summary>
    /// Thời gian khoá tài khoản (phút) sau khi đạt ngưỡng đăng nhập sai.
    /// Mặc định <c>5</c>.
    /// </summary>
    public int LockoutMinutes { get; set; } = 5;

    /// <summary>
    /// Số vòng lặp PBKDF2 khi băm mật khẩu.
    /// Mặc định <c>210000</c>.
    /// </summary>
    public int Pbkdf2Iterations { get; set; } = 210_000;

    /// <summary>Captures mutable authentication policy as one coherent value.</summary>
    public AuthRuntimePolicy GetRuntimePolicy()
    {
        lock (_runtimePolicyGate)
            return _runtimePolicy ??= new(MaxFailedAttempts, LockoutMinutes, Pbkdf2Iterations);
    }

    /// <summary>Publishes a validated policy for subsequent account operations.</summary>
    public void ApplyRuntimePolicy(AuthRuntimePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.MaxFailedAttempts is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(policy));
        if (policy.LockoutMinutes is < 1 or > 10080) throw new ArgumentOutOfRangeException(nameof(policy));
        if (policy.Pbkdf2Iterations is < 10000 or > 10000000) throw new ArgumentOutOfRangeException(nameof(policy));
        lock (_runtimePolicyGate)
        {
            _runtimePolicy = policy;
            MaxFailedAttempts = policy.MaxFailedAttempts;
            LockoutMinutes = policy.LockoutMinutes;
            Pbkdf2Iterations = policy.Pbkdf2Iterations;
        }
    }

    /// <summary>
    /// Tên đăng nhập của tài khoản quản trị được tạo sẵn ở lần chạy đầu tiên.
    /// Mặc định <c>admin</c>.
    /// </summary>
    public string SeedAdminUser { get; set; } = "admin";

    /// <summary>
    /// Mật khẩu ban đầu của tài khoản quản trị được tạo sẵn.
    ///
    /// Tài khoản này luôn được đánh dấu bắt buộc đổi mật khẩu, nên mật khẩu
    /// mặc định chỉ dùng được cho tới lần đăng nhập đầu tiên.
    /// Mặc định <c>admin</c>.
    /// </summary>
    public string SeedAdminPassword { get; set; } = "admin";

    /// <summary>
    /// Đường dẫn file database đã phân giải thành đường dẫn tuyệt đối.
    /// </summary>
    public string ResolveFullPath()
    {
        if (string.IsNullOrWhiteSpace(DbPath))
        {
            return System.IO.Path.Combine(AppContext.BaseDirectory, "logs", "users.db");
        }

        return System.IO.Path.IsPathRooted(DbPath)
            ? DbPath
            : System.IO.Path.GetFullPath(
                System.IO.Path.Combine(AppContext.BaseDirectory, DbPath));
    }
}

/// <summary>A coherent snapshot of account policy settings.</summary>
public sealed record AuthRuntimePolicy(int MaxFailedAttempts, int LockoutMinutes, int Pbkdf2Iterations);
