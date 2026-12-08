namespace NetSentry.Core.Models;

public sealed record MonitorEngineStatus(
    bool IsRunning,
    bool IsPaused,
    bool IsScanning,
    int IntervalSeconds,
    long ScanCount,
    long AttemptCount,
    int ConsecutiveFailures,
    DateTime? StartedAt,
    DateTime? LastScanAt,
    double LastScanDurationMs,
    string? LastError);

public sealed record BackgroundGuardStatus(
    bool Enabled,
    string Message,
    string? TaskName = null);
