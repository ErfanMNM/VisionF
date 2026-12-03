namespace TanTienQR.Services;

/// <summary>Observed preparation stages; binary replacement remains launcher-owned.</summary>
internal enum UpdateInstallStage
{
    AwaitingConfirmation,
    Authorizing,
    PausingIntake,
    PersistingQueue,
    SendingCheckee,
    VerifyingData,
    StoppingServices,
    HandingOff
}

internal sealed record UpdateInstallProgress(
    UpdateInstallStage Stage,
    string Detail,
    long? Completed = null,
    long? Total = null,
    bool CanCancel = true);

internal enum UpdateInstallOutcome
{
    Deferred,
    HandedOff
}

/// <summary>Unlike Progress&lt;T&gt;, the callback also closes the cancellation gate synchronously.</summary>
internal sealed class UpdateProgressReporter<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
