using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>
/// On-demand Bluetooth source state machine (BT-04): active only while the performance page is
/// visible, TTL 2 s cache, single-flight refresh, failure backoff and last-success retention up to
/// UnavailableAfter (10 s). Inactive state performs zero WinRT/Win32 calls; ReadAsync always
/// returns immediately with the cached value or Unavailable and never blocks snapshot publishing.
/// </summary>
public sealed class WindowsBluetoothSource : IBluetoothSource
{
    internal static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan DefaultUnavailableAfter = TimeSpan.FromSeconds(10);
    private const long MaxBackoffMs = 30_000;

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly IBluetoothCollector _collector;
    private readonly long _ttlMs;
    private readonly long _unavailableAfterMs;
    private readonly CancellationTokenSource _disposeCts = new();
    private BluetoothMetrics _lastSuccess = BluetoothMetrics.Unavailable;
    private long _lastSuccessTimestamp;
    private bool _hasSuccess;
    private int _active;
    private int _inFlight;
    private bool _disposed;
    private long _nextRefreshAllowedTimestamp;
    private int _consecutiveFailures;
    private int _refreshCount;
    private int _failureCount;
    private int _successCount;
    private string? _lastError;

    public WindowsBluetoothSource(TimeProvider? timeProvider = null)
        : this(timeProvider ?? TimeProvider.System, new WinRtBluetoothCollector(), DefaultTtl, DefaultStaleAfter, DefaultUnavailableAfter)
    {
    }

    internal WindowsBluetoothSource(
        TimeProvider timeProvider,
        IBluetoothCollector collector,
        TimeSpan? ttl = null,
        TimeSpan? staleAfter = null,
        TimeSpan? unavailableAfter = null)
    {
        _time = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _collector = collector ?? throw new ArgumentNullException(nameof(collector));
        TimeSpan ttlValue = ttl ?? DefaultTtl;
        TimeSpan staleValue = staleAfter ?? DefaultStaleAfter;
        TimeSpan unavailableValue = unavailableAfter ?? DefaultUnavailableAfter;
        _ttlMs = (long)Math.Max(1d, ttlValue.TotalMilliseconds);
        _ = staleValue;
        _unavailableAfterMs = (long)Math.Max(_ttlMs, unavailableValue.TotalMilliseconds);
    }

    public static TimeSpan Ttl => DefaultTtl;

    public static TimeSpan StaleAfter => DefaultStaleAfter;

    public static TimeSpan UnavailableAfter => DefaultUnavailableAfter;

    public int RefreshCount => Volatile.Read(ref _refreshCount);

    public int FailureCount => Volatile.Read(ref _failureCount);

    public int SuccessCount => Volatile.Read(ref _successCount);

    public bool IsRefreshing => Volatile.Read(ref _inFlight) == 1;

    public string? LastError => Volatile.Read(ref _lastError);

    public ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return ValueTask.FromResult(Result<BluetoothMetrics>.Success(BluetoothMetrics.Unavailable));
        }

        long now = _time.GetTimestamp();
        bool shouldRefresh = false;
        BluetoothMetrics metrics;
        lock (_gate)
        {
            double ageMs = _hasSuccess ? _time.GetElapsedTime(_lastSuccessTimestamp, now).TotalMilliseconds : double.MaxValue;
            bool usable = _hasSuccess && ageMs <= _unavailableAfterMs;
            bool expired = !_hasSuccess || ageMs >= _ttlMs;
            bool active = Volatile.Read(ref _active) == 1;
            shouldRefresh = active && expired && now >= _nextRefreshAllowedTimestamp;
            metrics = usable ? _lastSuccess : BluetoothMetrics.Unavailable;
        }

        if (shouldRefresh)
        {
            StartRefresh(force: false);
        }

        return ValueTask.FromResult(Result<BluetoothMetrics>.Success(metrics));
    }

    public void SetActive(bool active)
    {
        if (_disposed)
        {
            return;
        }

        int previous = Interlocked.Exchange(ref _active, active ? 1 : 0);
        if (active && previous == 0)
        {
            // First activation (or re-entry to the performance page) refreshes immediately.
            StartRefresh(force: true);
        }
    }

    private void StartRefresh(bool force)
    {
        if (_disposed)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)
        {
            return;
        }

        long now = _time.GetTimestamp();
        lock (_gate)
        {
            if (_disposed || (!force && now < _nextRefreshAllowedTimestamp))
            {
                Interlocked.Exchange(ref _inFlight, 0);
                return;
            }
        }

        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            Result<BluetoothMetrics> result;
            try
            {
                result = await _collector.CollectAsync(_disposeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result = Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "bluetooth");
            }

            long now = _time.GetTimestamp();
            Interlocked.Increment(ref _refreshCount);
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (result.IsSuccess && result.Value is not null)
                {
                    _lastSuccess = result.Value;
                    _lastSuccessTimestamp = now;
                    _hasSuccess = true;
                    _consecutiveFailures = 0;
                    _nextRefreshAllowedTimestamp = 0;
                    Volatile.Write(ref _lastError, null);
                    Interlocked.Increment(ref _successCount);
                }
                else
                {
                    _consecutiveFailures++;
                    long backoffMs = Math.Min(_ttlMs * (1L << Math.Min(_consecutiveFailures, 5)), MaxBackoffMs);
                    _nextRefreshAllowedTimestamp = now + (long)(backoffMs * ((double)_time.TimestampFrequency / 1000d));
                    Volatile.Write(ref _lastError, result.Error?.Code ?? "failed");
                    Interlocked.Increment(ref _failureCount);
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _inFlight, 0);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _collector.Dispose();
    }
}
