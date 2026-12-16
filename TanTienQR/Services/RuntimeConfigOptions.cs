using ClassLibraryMT.Auth;
using ClassLibraryMT.Checkee;
using ClassLibraryMT.Logging;
using ClassLibraryMT.Scans;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Threading;
using System.Threading.Tasks;

namespace TanTienQR.Services;

/// <summary>
/// Updates the mutable option instances shared by the long-lived runtime services.
/// Services that own sockets, database paths, or bounded queues still require their
/// corresponding reconfiguration operation before the save transaction commits.
/// </summary>
internal sealed class RuntimeConfigOptions(
    IOptions<WebOptions> web,
    IOptions<SqliteLoggingOptions> logging,
    IOptions<LoggingHistoryOptions> history,
    IOptions<AuthOptions> auth,
    IOptions<ScanStoreOptions> scans,
    CheckeeSendWorker checkeeWorker,
    HandheldScannerService handheldScanner)
{
    /// <summary>Dispatches the policies with live consumers inside this process.</summary>
    public async Task ApplyLiveAsync(AppConfigSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var minLevel = Enum.Parse<LogLevel>(snapshot.Logging.Sqlite.MinLevel, ignoreCase: true);
        var scannerMode = snapshot.Scanner.Mode switch
        {
            "Serial" => HandheldMode.Serial,
            "TcpServer" => HandheldMode.TcpServer,
            "TcpClient" => HandheldMode.TcpClient,
            _ => throw new InvalidOperationException(
                $"Scanner:Mode '{snapshot.Scanner.Mode}' is unsupported. Expected Serial, TcpServer, or TcpClient."),
        };

        await checkeeWorker.ApplyRuntimePolicyAsync(new CheckeeRuntimePolicy(
            snapshot.Checkee.SendIntervalMs, snapshot.Checkee.BatchSize, snapshot.Checkee.SerialType),
            snapshot.Checkee.Enabled, cancellationToken).ConfigureAwait(false);

        // MainViewModel reads these options after the save transaction commits.
        web.Value.Url = snapshot.Web.Url;
        web.Value.Enabled = snapshot.Web.Enabled;

        // AuthStore captures DbPath at construction; only policy changes live.
        auth.Value.ApplyRuntimePolicy(new AuthRuntimePolicy(snapshot.Auth.MaxFailedAttempts,
            snapshot.Auth.LockoutMinutes, snapshot.Auth.Pbkdf2Iterations));

        history.Value.ApplyRuntimePolicy(new LoggingHistoryRuntimePolicy(
            snapshot.Logging.History.Enabled, snapshot.Logging.History.PageSize));

        // Publish housekeeping after other policies and after persistence.
        logging.Value.ApplyRuntimePolicy(new SqliteLoggingRuntimePolicy(minLevel,
            snapshot.Logging.Sqlite.RetentionDays, snapshot.Logging.Sqlite.EnableUserActions,
            snapshot.Logging.Sqlite.BatchSize, snapshot.Logging.Sqlite.FlushIntervalMs,
            snapshot.Logging.Sqlite.PruneIntervalMs));

        scans.Value.ApplyRuntimePolicy(new ScanStoreRuntimePolicy(snapshot.Scans.BatchSize,
            snapshot.Scans.FlushIntervalMs, snapshot.Scans.RetentionDays,
            snapshot.Scans.PruneIntervalMs));

        // Scanner settings become the snapshot used by the next active tab visit.
        // This is last because it is the only policy that may close/reopen a live
        // transport; a later failure must not strand a partially applied session.
        await handheldScanner.ApplyConfigurationAsync(new HandheldOptions
        {
            Enabled = snapshot.Scanner.Enabled,
            Mode = scannerMode,
            TcpHost = snapshot.Scanner.TcpHost,
            TcpPort = snapshot.Scanner.TcpPort,
            ComPort = snapshot.Scanner.ComPort,
            BaudRate = snapshot.Scanner.BaudRate,
        }, cancellationToken).ConfigureAwait(false);
    }
}
