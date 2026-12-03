using ClassLibraryMT.Auth;
using ClassLibraryMT.Checkee;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Scans;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TanTienQR.Services;

/// <summary>
/// Updates the mutable option instances shared by the long-lived runtime services.
/// Services that own sockets, database paths, or bounded queues still require their
/// corresponding reconfiguration operation before the save transaction commits.
/// </summary>
internal sealed class RuntimeConfigOptions(
    IOptions<WebOptions> web,
    IOptions<CheckeeOptions> checkee,
    IOptions<SqliteLoggingOptions> logging,
    IOptions<LoggingHistoryOptions> history,
    IOptions<AuthOptions> auth,
    IOptions<ScanStoreOptions> scans,
    IOptions<LicensePortalOptions> licensePortal,
    SqliteLoggerProvider sqliteLogger)
{
    /// <summary>Updates only settings whose live consumers read these shared objects on each operation.</summary>
    public void ApplyLive(AppConfigSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        // Web and license URL are copied into MainViewModel and refreshed by its
        // DeviceConfigurationApplied handler after persistence succeeds.
        web.Value.Url = snapshot.Web.Url;
        web.Value.Enabled = snapshot.Web.Enabled;
        licensePortal.Value.BaseUrl = snapshot.LicensePortal.BaseUrl;

        // These policies are read from the shared options instance by future
        // login/password operations. Database and seed fields remain restart-bound.
        auth.Value.MaxFailedAttempts = snapshot.Auth.MaxFailedAttempts;
        auth.Value.LockoutMinutes = snapshot.Auth.LockoutMinutes;
        auth.Value.Pbkdf2Iterations = snapshot.Auth.Pbkdf2Iterations;

        // Checkee transport base address, credentials and timeout are captured
        // by the client; only the worker's cycle settings are live here.
        checkee.Value.SendIntervalMs = snapshot.Checkee.SendIntervalMs;
        checkee.Value.BatchSize = snapshot.Checkee.BatchSize;
        checkee.Value.SerialType = snapshot.Checkee.SerialType;

        logging.Value.MinLevel = Enum.Parse<LogLevel>(snapshot.Logging.Sqlite.MinLevel, ignoreCase: true);
        logging.Value.RetentionDays = snapshot.Logging.Sqlite.RetentionDays;
        logging.Value.EnableUserActions = snapshot.Logging.Sqlite.EnableUserActions;
        logging.Value.BatchSize = snapshot.Logging.Sqlite.BatchSize;
        logging.Value.FlushIntervalMs = snapshot.Logging.Sqlite.FlushIntervalMs;
        logging.Value.PruneIntervalMs = (int)Math.Clamp(snapshot.Logging.Sqlite.PruneIntervalMs, 1L, int.MaxValue);
        sqliteLogger.ApplyMinLevel(logging.Value.MinLevel);

        history.Value.Enabled = snapshot.Logging.History.Enabled;
        history.Value.PageSize = snapshot.Logging.History.PageSize;

        scans.Value.BatchSize = snapshot.Scans.BatchSize;
        scans.Value.FlushIntervalMs = snapshot.Scans.FlushIntervalMs;
        scans.Value.RetentionDays = snapshot.Scans.RetentionDays;
        scans.Value.PruneIntervalMs = (int)Math.Clamp(snapshot.Scans.PruneIntervalMs, 1L, int.MaxValue);
    }
}
