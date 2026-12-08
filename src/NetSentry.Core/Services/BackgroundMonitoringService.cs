using System.Diagnostics;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Owns the monitoring loop on a dedicated background thread so UI hiding,
/// minimize-to-tray or a busy dispatcher cannot stop or delay collection.
/// </summary>
public sealed class BackgroundMonitoringService : IDisposable
{
    private readonly NetworkMonitorService _monitor;
    private readonly object _sync = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private CancellationTokenSource? _cts;
    private Thread? _thread;
    private volatile bool _paused;
    private volatile bool _forceScan;
    private volatile bool _scanning;
    private volatile bool _running;
    private int _intervalSeconds = 3;
    private long _scanCount;
    private long _attemptCount;
    private int _consecutiveFailures;
    private DateTime? _startedAt;
    private DateTime? _lastScanAt;
    private double _lastScanDurationMs;
    private string? _lastError;
    private MonitoringSnapshot? _latestSnapshot;
    private bool _disposed;

    public BackgroundMonitoringService(NetworkMonitorService monitor)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
    }

    public event Action<MonitoringSnapshot>? SnapshotAvailable;
    public event Action<MonitorEngineStatus>? StatusChanged;
    public event Action<Exception>? ScanFailed;

    public bool IsRunning => _running;
    public bool IsPaused => _paused;
    public int IntervalSeconds => Volatile.Read(ref _intervalSeconds);
    public MonitoringSnapshot? LatestSnapshot => Volatile.Read(ref _latestSnapshot);

    public void Start()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_thread is { IsAlive: true })
            {
                return;
            }

            _cts = new CancellationTokenSource();
            _startedAt = DateTime.Now;
            _running = true;
            _thread = new Thread(() => RunLoop(_cts.Token))
            {
                IsBackground = true,
                Name = "NetSentry.MonitorEngine"
            };
            _thread.Start();
        }

        PublishStatus();
    }

    public void SetPaused(bool paused)
    {
        ThrowIfDisposed();
        if (_paused == paused)
        {
            return;
        }

        _paused = paused;
        if (!paused)
        {
            Signal();
        }

        PublishStatus();
    }

    public void SetInterval(int seconds)
    {
        var value = Math.Clamp(seconds, 2, 60);
        if (_intervalSeconds == value)
        {
            return;
        }

        _intervalSeconds = value;
        Signal();
        PublishStatus();
    }

    /// <summary>
    /// Ask for an immediate scan. A manual scan also works while monitoring is
    /// paused, so the refresh button still gives a fresh snapshot.
    /// </summary>
    public void RequestScan()
    {
        ThrowIfDisposed();
        _forceScan = true;
        Signal();
    }

    public void SetPublicEgress(PublicEgressInfo? egress)
    {
        _monitor.SetPublicEgress(egress);
        RequestScan();
    }

    public MonitorEngineStatus GetStatus()
    {
        lock (_sync)
        {
            return new MonitorEngineStatus(
                _running,
                _paused,
                _scanning,
                _intervalSeconds,
                _scanCount,
                _attemptCount,
                _consecutiveFailures,
                _startedAt,
                _lastScanAt,
                _lastScanDurationMs,
                _lastError);
        }
    }

    private void RunLoop(CancellationToken token)
    {
        PublishStatus();

        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_paused && !_forceScan)
                {
                    _wake.Wait(token);
                    continue;
                }

                _forceScan = false;
                ScanOnce();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                AppPaths.LogError("MonitorEngine.Loop", ex);
            }

            try
            {
                var interval = TimeSpan.FromSeconds(IntervalSeconds);
                _wake.Wait(interval, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
        }

        lock (_sync)
        {
            _running = false;
            _scanning = false;
        }

        PublishStatus();
    }

    private void ScanOnce()
    {
        lock (_sync)
        {
            _scanning = true;
            _attemptCount++;
        }

        PublishStatus();
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var snapshot = _monitor.Collect();
            stopwatch.Stop();
            Volatile.Write(ref _latestSnapshot, snapshot);

            lock (_sync)
            {
                _scanning = false;
                _scanCount++;
                _consecutiveFailures = 0;
                _lastScanAt = snapshot.Timestamp;
                _lastScanDurationMs = stopwatch.Elapsed.TotalMilliseconds;
                _lastError = null;
            }

            PublishStatus();
            try
            {
                SnapshotAvailable?.Invoke(snapshot);
            }
            catch (Exception ex)
            {
                AppPaths.LogError("MonitorEngine.SnapshotHandler", ex);
            }
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            lock (_sync)
            {
                _scanning = false;
                _consecutiveFailures++;
                _lastScanDurationMs = stopwatch.Elapsed.TotalMilliseconds;
                _lastError = ex.Message;
            }

            AppPaths.LogError("MonitorEngine.Scan", ex);
            PublishStatus();
            try
            {
                ScanFailed?.Invoke(ex);
            }
            catch (Exception eventException)
            {
                AppPaths.LogError("MonitorEngine.FailureHandler", eventException);
            }
        }
    }

    private void Signal()
    {
        try
        {
            if (_wake.CurrentCount == 0)
            {
                _wake.Release();
            }
        }
        catch (SemaphoreFullException)
        {
            // A wake-up is already pending.
        }
    }

    private void PublishStatus()
    {
        var status = GetStatus();
        try
        {
            StatusChanged?.Invoke(status);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("MonitorEngine.StatusHandler", ex);
        }
    }

    public void Stop()
    {
        Thread? thread;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            thread = _thread;
            cts = _cts;
            _thread = null;
            _cts = null;
        }

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            Signal();
            thread?.Join(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            AppPaths.LogError("MonitorEngine.Stop", ex);
        }
        finally
        {
            cts.Dispose();
            _running = false;
            PublishStatus();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _wake.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(BackgroundMonitoringService));
        }
    }
}
