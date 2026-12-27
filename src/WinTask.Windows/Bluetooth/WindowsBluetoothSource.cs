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
    private readonly long _staleAfterMs;
    private readonly long _unavailableAfterMs;
    private readonly CancellationTokenSource _disposeCts = new();
    private BluetoothMetrics _lastSuccess = BluetoothMetrics.Unavailable;
    private BluetoothMetrics _staleSuccess = BluetoothMetrics.Unavailable;
    private BluetoothMetrics _degradedSuccess = BluetoothMetrics.Unavailable;
    private BluetoothMetrics _unavailableFailure = BluetoothMetrics.Unavailable;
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
    private CancellationTokenSource? _refreshCts;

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
        _ttlMs = PositiveMs(ttlValue, 1);
        _staleAfterMs = Math.Max(_ttlMs, PositiveMs(staleValue, _ttlMs));
        _unavailableAfterMs = Math.Max(_staleAfterMs, PositiveMs(unavailableValue, _staleAfterMs));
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
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<Result<BluetoothMetrics>>(cancellationToken);
        }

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
            bool stale = ageMs >= _staleAfterMs;
            bool active = Volatile.Read(ref _active) == 1;
            shouldRefresh = active && expired && now >= _nextRefreshAllowedTimestamp;
            metrics = usable
                ? (_lastError is not null ? _degradedSuccess : stale ? _staleSuccess : _lastSuccess)
                : _unavailableFailure;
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
        if (!active)
        {
            CancellationTokenSource? refresh;
            lock (_gate)
            {
                refresh = _refreshCts;
            }

            TryCancel(refresh);
            return;
        }

        if (previous == 0)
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
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_disposed || (!force && now < _nextRefreshAllowedTimestamp))
            {
                Interlocked.Exchange(ref _inFlight, 0);
                return;
            }

            cts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
            _refreshCts = cts;
        }

        _ = RefreshAsync(cts);
    }

    private async Task RefreshAsync(CancellationTokenSource cts)
    {
        CancellationToken token = cts.Token;
        try
        {
            Result<BluetoothMetrics> result;
            try
            {
                result = await CollectOnWorkerAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result = Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "bluetooth");
            }

            if (token.IsCancellationRequested)
            {
                return;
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
                    _lastSuccess = result.Value with { IsStale = false, ErrorCode = null };
                    _staleSuccess = result.Value with { IsStale = true, ErrorCode = null };
                    _degradedSuccess = _lastSuccess;
                    _unavailableFailure = BluetoothMetrics.Unavailable;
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
                    string error = result.Error?.Code ?? "failed";
                    Volatile.Write(ref _lastError, error);
                    if (_hasSuccess)
                    {
                        _degradedSuccess = _lastSuccess with { IsStale = true, ErrorCode = error };
                    }
                    else
                    {
                        _unavailableFailure = BluetoothMetrics.Unavailable with { ErrorCode = error };
                    }

                    Interlocked.Increment(ref _failureCount);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_refreshCts, cts))
                {
                    _refreshCts = null;
                }
            }

            cts.Dispose();
            Interlocked.Exchange(ref _inFlight, 0);
        }
    }

    private async Task<Result<BluetoothMetrics>> CollectOnWorkerAsync(CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<Result<BluetoothMetrics>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await DedicatedAsync.RunAsync(
            WorkDomain.Management,
            () => StartCollect(cancellationToken, completion),
            cancellationToken).ConfigureAwait(false);
        return await completion.Task.ConfigureAwait(false);
    }

    private void StartCollect(CancellationToken cancellationToken, TaskCompletionSource<Result<BluetoothMetrics>> completion)
    {
        try
        {
            ValueTask<Result<BluetoothMetrics>> pending = _collector.CollectAsync(cancellationToken);
            if (pending.IsCompletedSuccessfully)
            {
                completion.TrySetResult(pending.Result);
            }
            else
            {
                _ = CompleteCollectAsync(pending, completion);
            }
        }
        catch (OperationCanceledException)
        {
            completion.TrySetCanceled();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            completion.TrySetException(ex);
        }
    }

    private static async Task CompleteCollectAsync(
        ValueTask<Result<BluetoothMetrics>> pending,
        TaskCompletionSource<Result<BluetoothMetrics>> completion)
    {
        try
        {
            completion.TrySetResult(await pending.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            completion.TrySetCanceled();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            completion.TrySetException(ex);
        }
    }

    private static long PositiveMs(TimeSpan value, long fallback)
    {
        double ms = value.TotalMilliseconds;
        return double.IsFinite(ms) && ms > 0 ? (long)Math.Ceiling(ms) : fallback;
    }

    private static void TryCancel(CancellationTokenSource? source)
    {
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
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
