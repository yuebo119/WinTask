using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Read-only data adapter used by the MCP server. Only whitelisted fields are exposed.</summary>
public interface IMcpDataSource
{
    ValueTask<IReadOnlyList<McpProcessInfo>> QueryProcessesAsync(int limit, CancellationToken cancellationToken = default);

    ValueTask<McpPerformanceInfo?> QueryPerformanceAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<McpHistoryFrameInfo>> QueryHistoryAsync(long fromUnixMs, long toUnixMs, CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<McpDiagnosisInfo>> QueryDiagnosisAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<McpServiceInfo>> QueryServicesAsync(CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<McpStartupInfo>> QueryStartupAsync(CancellationToken cancellationToken = default);
}

/// <summary>Runtime-backed MCP data source: snapshot rows, system metrics, local history, diagnosis and management summaries.</summary>
public sealed class RuntimeMcpDataSource : IMcpDataSource
{
    private readonly SnapshotStore _snapshots;
    private readonly IHistoryService? _history;
    private readonly IDiagnosisService? _diagnosis;
    private readonly IServiceStore? _services;
    private readonly IStartupStore? _startup;

    public RuntimeMcpDataSource(
        SnapshotStore snapshots,
        IHistoryService? history,
        IDiagnosisService? diagnosis,
        IServiceStore? services = null,
        IStartupStore? startup = null)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        _snapshots = snapshots;
        _history = history;
        _diagnosis = diagnosis;
        _services = services;
        _startup = startup;
    }

    public ValueTask<IReadOnlyList<McpProcessInfo>> QueryProcessesAsync(int limit, CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 200);
        using SnapshotLease? lease = _snapshots.AcquireLatest();
        if (lease is null)
        {
            return ValueTask.FromResult<IReadOnlyList<McpProcessInfo>>(Array.Empty<McpProcessInfo>());
        }

        ProcessSnapshot snapshot = lease.Snapshot;
        ProcessColumns columns = snapshot.Columns;
        var rows = new List<McpProcessInfo>(Math.Min(snapshot.Count, limit));
        for (int i = 0; i < snapshot.Count; i++)
        {
            ProcessRowView row = columns.Row(i);
            if (row.Key.Pid == 0)
            {
                continue;
            }

            rows.Add(new McpProcessInfo(
                row.Pid,
                row.Key.CreationTime100ns,
                row.Name,
                row.CpuPercent,
                row.MemoryBytes.HasValue ? (long)row.MemoryBytes.Value : null,
                row.DiskBytesPerSecond,
                row.NetworkMbps,
                row.GpuPercent));
        }

        rows.Sort(static (a, b) => (b.CpuPercent ?? -1).CompareTo(a.CpuPercent ?? -1));
        if (rows.Count > limit)
        {
            rows.RemoveRange(limit, rows.Count - limit);
        }

        return ValueTask.FromResult<IReadOnlyList<McpProcessInfo>>(rows);
    }

    public ValueTask<McpPerformanceInfo?> QueryPerformanceAsync(CancellationToken cancellationToken = default)
    {
        using SnapshotLease? lease = _snapshots.AcquireLatest();
        if (lease is null)
        {
            return ValueTask.FromResult<McpPerformanceInfo?>(null);
        }

        SystemMetrics system = lease.Snapshot.System;
        return ValueTask.FromResult<McpPerformanceInfo?>(new McpPerformanceInfo(
            system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null,
            system.Memory.UsedPercent,
            system.Memory.AvailableBytes.HasValue ? system.Memory.AvailableBytes.Value : null,
            system.Memory.TotalBytes.HasValue ? system.Memory.TotalBytes.Value : null,
            system.Cpu.ProcessCount,
            system.Cpu.ThreadCount));
    }

    public async ValueTask<IReadOnlyList<McpHistoryFrameInfo>> QueryHistoryAsync(long fromUnixMs, long toUnixMs, CancellationToken cancellationToken = default)
    {
        if (_history is null)
        {
            return Array.Empty<McpHistoryFrameInfo>();
        }

        Result<IReadOnlyList<HistoryFramePoint>> result = await _history.QueryFramesAsync(
            new HistoryFrameQuery(fromUnixMs, toUnixMs, 500),
            cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<McpHistoryFrameInfo>();
        }

        var frames = new List<McpHistoryFrameInfo>(result.Value.Count);
        for (int i = 0; i < result.Value.Count; i++)
        {
            HistoryFramePoint frame = result.Value[i];
            frames.Add(new McpHistoryFrameInfo(
                frame.TimestampUnixMs,
                frame.CpuPercent,
                frame.MemoryUsedPercent,
                frame.DiskActivityPercent,
                frame.DiskLatencyMs,
                frame.NetworkTotalBytesPerSecond,
                frame.GpuPercent,
                frame.ResolutionMinutes));
        }

        return frames;
    }

    public async ValueTask<IReadOnlyList<McpDiagnosisInfo>> QueryDiagnosisAsync(CancellationToken cancellationToken = default)
    {
        if (_diagnosis is null)
        {
            return Array.Empty<McpDiagnosisInfo>();
        }

        DiagnosisReport report = await _diagnosis.AnalyzeAsync(null, cancellationToken).ConfigureAwait(false);
        var items = new List<McpDiagnosisInfo>(report.Diagnoses.Count);
        for (int i = 0; i < report.Diagnoses.Count; i++)
        {
            Diagnosis d = report.Diagnoses[i];
            items.Add(new McpDiagnosisInfo(d.RuleId, d.Title, d.Summary, d.Severity.ToString(), d.Confidence, d.Status.ToString()));
        }

        return items;
    }

    public async ValueTask<IReadOnlyList<McpServiceInfo>> QueryServicesAsync(CancellationToken cancellationToken = default)
    {
        if (_services is null)
        {
            return Array.Empty<McpServiceInfo>();
        }

        Result<IReadOnlyList<ServiceInfo>> result = await _services.QueryAllAsync(cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<McpServiceInfo>();
        }

        var items = new List<McpServiceInfo>(result.Value.Count);
        for (int i = 0; i < result.Value.Count; i++)
        {
            ServiceInfo service = result.Value[i];
            items.Add(new McpServiceInfo(
                service.Name,
                service.DisplayName,
                service.Status.ToString(),
                service.StartType.ToString(),
                service.DelayedAutoStart,
                service.Pid,
                ManagementProtection.IsProtectedService(service)));
        }

        return items;
    }

    public async ValueTask<IReadOnlyList<McpStartupInfo>> QueryStartupAsync(CancellationToken cancellationToken = default)
    {
        if (_startup is null)
        {
            return Array.Empty<McpStartupInfo>();
        }

        Result<IReadOnlyList<StartupItem>> result = await _startup.QueryAsync(cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return Array.Empty<McpStartupInfo>();
        }

        var items = new List<McpStartupInfo>(result.Value.Count);
        for (int i = 0; i < result.Value.Count; i++)
        {
            StartupItem item = result.Value[i];
            items.Add(new McpStartupInfo(
                item.Name,
                item.Publisher,
                item.IsEnabled,
                item.Location.ToString(),
                item.RequiresAdmin,
                item.IsInvalid));
        }

        return items;
    }
}

/// <summary>
/// Minimal read-only MCP JSON-RPC handler over newline-delimited messages. Rejects unknown
/// methods/tools, oversized requests and timeouts explicitly; no write tools are exposed.
/// </summary>
public sealed class McpProtocol
{
    public const int MaxRequestBytes = 64 * 1024;
    public const int DefaultTimeoutMs = 5_000;

    private static readonly string[] s_tools = ["list_processes", "get_performance", "query_history", "get_diagnosis", "list_services", "list_startup"];

    private readonly int _timeoutMs;

    public McpProtocol(int timeoutMs = DefaultTimeoutMs)
    {
        _timeoutMs = Math.Clamp(timeoutMs, 10, 30_000);
    }

    public IReadOnlyList<string> ToolNames => s_tools;

    /// <summary>Handles one request line; returns null for notifications (no id).</summary>
    public async Task<string?> HandleLineAsync(string line, IMcpDataSource data, CancellationToken cancellationToken = default)
    {
        if (line is null)
        {
            return null;
        }

        if (Encoding.UTF8.GetByteCount(line) > MaxRequestBytes)
        {
            return ErrorResponse("null", -32600, "request too large");
        }

        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        string idToken = "null";
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return ErrorResponse("null", -32600, "invalid request");
            }

            string? method = root.TryGetProperty("method", out JsonElement methodElement) && methodElement.ValueKind == JsonValueKind.String
                ? methodElement.GetString()
                : null;
            bool hasId = root.TryGetProperty("id", out JsonElement idElement);
            idToken = hasId ? idElement.GetRawText() : "null";
            if (string.IsNullOrEmpty(method))
            {
                return hasId ? ErrorResponse(idToken, -32600, "missing method") : null;
            }

            if (method == "notifications/initialized" || method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                return null;
            }

            if (!hasId)
            {
                return null;
            }

            if (string.Equals(method, "initialize", StringComparison.Ordinal))
            {
                string result = "{\"protocolVersion\":\"2024-11-05\",\"capabilities\":{\"tools\":{}},\"serverInfo\":{\"name\":\"WinTask\",\"version\":" + Quote(AppRuntime.DefaultVersion) + "}}";
                return SuccessResponse(idToken, result);
            }

            if (string.Equals(method, "ping", StringComparison.Ordinal))
            {
                return SuccessResponse(idToken, "{}");
            }

            if (string.Equals(method, "tools/list", StringComparison.Ordinal))
            {
                string result = "{\"tools\":["
                    + "{\"name\":\"list_processes\",\"description\":\"Read-only process snapshot (PID/name/CPU/memory/disk/network/GPU; no command line/account/path)\",\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"type\":\"object\",\"properties\":{\"limit\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":200}}}}"
                    + ",{\"name\":\"get_performance\",\"description\":\"Read-only system CPU/memory summary\",\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"type\":\"object\",\"properties\":{}}}"
                    + ",{\"name\":\"query_history\",\"description\":\"Read-only local history frames (last hour by default, range up to 30 days)\",\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"type\":\"object\",\"properties\":{\"range\":{\"type\":\"string\",\"enum\":[\"1h\",\"24h\",\"7d\"]},\"fromUnixMs\":{\"type\":\"integer\"},\"toUnixMs\":{\"type\":\"integer\"}}}}"
                    + ",{\"name\":\"get_diagnosis\",\"description\":\"Read-only local Why Slow diagnosis summary\",\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"type\":\"object\",\"properties\":{}}}"
                    + ",{\"name\":\"list_services\",\"description\":\"Read-only Windows service summary (name/display/status/start type/PID/protected; no account/image path)\",\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"type\":\"object\",\"properties\":{}}}"
                    + ",{\"name\":\"list_startup\",\"description\":\"Read-only startup entries (name/publisher/enabled/location/flags; no command line or paths)\",\"annotations\":{\"readOnlyHint\":true},\"inputSchema\":{\"type\":\"object\",\"properties\":{}}}"
                    + "]}";
                return SuccessResponse(idToken, result);
            }

            if (string.Equals(method, "tools/call", StringComparison.Ordinal))
            {
                if (!root.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object
                    || !parameters.TryGetProperty("name", out JsonElement nameElement) || nameElement.ValueKind != JsonValueKind.String)
                {
                    return ErrorResponse(idToken, -32602, "invalid params");
                }

                string toolName = nameElement.GetString()!;
                if (Array.IndexOf(s_tools, toolName) < 0)
                {
                    return ErrorResponse(idToken, -32601, "tool not allowed: " + toolName);
                }

                JsonElement arguments = parameters.TryGetProperty("arguments", out JsonElement args) && args.ValueKind == JsonValueKind.Object
                    ? args
                    : default;
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(_timeoutMs);
                Task<string> callTask = CallToolAsync(toolName, arguments, data, timeoutCts.Token);
                try
                {
                    // WaitAsync enforces the protocol deadline even when a data source blocks and
                    // ignores cooperative cancellation.
                    string text = await callTask.WaitAsync(TimeSpan.FromMilliseconds(_timeoutMs), cancellationToken).ConfigureAwait(false);
                    return SuccessResponse(idToken, "{\"content\":[{\"type\":\"text\",\"text\":" + Quote(text) + "}]}");
                }
                catch (TimeoutException)
                {
                    ObserveFault(callTask);
                    return ErrorResponse(idToken, -32000, "tool call timed out");
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    ObserveFault(callTask);
                    return ErrorResponse(idToken, -32000, "tool call timed out");
                }
                catch (WorkQueueFullException)
                {
                    ObserveFault(callTask);
                    return ErrorResponse(idToken, -32003, "busy: work queue full");
                }
                catch (ArgumentException ex)
                {
                    ObserveFault(callTask);
                    return ErrorResponse(idToken, -32602, ex.Message);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    ObserveFault(callTask);
                    return ErrorResponse(idToken, -32603, "internal error");
                }
            }

            return ErrorResponse(idToken, -32601, "method not allowed: " + method);
        }
        catch (JsonException)
        {
            return ErrorResponse(idToken, -32700, "parse error");
        }
    }

    private static async Task<string> CallToolAsync(string toolName, JsonElement arguments, IMcpDataSource data, CancellationToken cancellationToken)
    {
        switch (toolName)
        {
            case "list_processes":
                {
                    int limit = 50;
                    if (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("limit", out JsonElement limitElement))
                    {
                        if (limitElement.ValueKind != JsonValueKind.Number || !limitElement.TryGetInt32(out limit) || limit is < 1 or > 200)
                        {
                            throw new ArgumentException("limit must be an integer between 1 and 200");
                        }
                    }

                    IReadOnlyList<McpProcessInfo> processes = await data.QueryProcessesAsync(limit, cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new List<McpProcessInfo>(processes), DomainJsonContext.Default.ListMcpProcessInfo);
                }

            case "get_performance":
                {
                    McpPerformanceInfo? performance = await data.QueryPerformanceAsync(cancellationToken).ConfigureAwait(false);
                    return performance is null ? "null" : JsonSerializer.Serialize(performance, DomainJsonContext.Default.McpPerformanceInfo);
                }

            case "query_history":
                {
                    long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    long from = now - 3_600_000L;
                    long to = now + 1000;
                    if (arguments.ValueKind == JsonValueKind.Object)
                    {
                        if (arguments.TryGetProperty("range", out JsonElement rangeElement) && rangeElement.ValueKind == JsonValueKind.String)
                        {
                            string? range = rangeElement.GetString();
                            from = range switch
                            {
                                "1h" => now - 3_600_000L,
                                "24h" => now - 86_400_000L,
                                "7d" => now - (7 * 86_400_000L),
                                _ => throw new ArgumentException("range must be one of 1h, 24h, 7d"),
                            };
                        }

                        if (arguments.TryGetProperty("fromUnixMs", out JsonElement fromElement) && fromElement.ValueKind == JsonValueKind.Number)
                        {
                            if (!fromElement.TryGetInt64(out from))
                            {
                                throw new ArgumentException("fromUnixMs must be an integer");
                            }
                        }

                        if (arguments.TryGetProperty("toUnixMs", out JsonElement toElement) && toElement.ValueKind == JsonValueKind.Number)
                        {
                            if (!toElement.TryGetInt64(out to) || to <= 0)
                            {
                                throw new ArgumentException("toUnixMs must be a positive integer");
                            }
                        }
                    }

                    if (from <= 0 || to <= from)
                    {
                        throw new ArgumentException("invalid history range");
                    }

                    if (to - from > 30L * 86_400_000L)
                    {
                        throw new ArgumentException("history range exceeds 30 days");
                    }

                    to = Math.Min(to, now + 1000);
                    IReadOnlyList<McpHistoryFrameInfo> frames = await data.QueryHistoryAsync(from, to, cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new List<McpHistoryFrameInfo>(frames), DomainJsonContext.Default.ListMcpHistoryFrameInfo);
                }

            case "get_diagnosis":
                {
                    IReadOnlyList<McpDiagnosisInfo> diagnoses = await data.QueryDiagnosisAsync(cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new List<McpDiagnosisInfo>(diagnoses), DomainJsonContext.Default.ListMcpDiagnosisInfo);
                }

            case "list_services":
                {
                    IReadOnlyList<McpServiceInfo> services = await data.QueryServicesAsync(cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new List<McpServiceInfo>(services), DomainJsonContext.Default.ListMcpServiceInfo);
                }

            case "list_startup":
                {
                    IReadOnlyList<McpStartupInfo> startup = await data.QueryStartupAsync(cancellationToken).ConfigureAwait(false);
                    return JsonSerializer.Serialize(new List<McpStartupInfo>(startup), DomainJsonContext.Default.ListMcpStartupInfo);
                }

            default:
                throw new ArgumentException("tool not allowed");
        }
    }

    private static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal) + "\"";

    private static void ObserveFault(Task task)
    {
        if (task.IsCompleted)
        {
            _ = task.Exception;
            return;
        }

        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static string SuccessResponse(string idToken, string resultJson) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + idToken + ",\"result\":" + resultJson + "}";

    private static string ErrorResponse(string idToken, int code, string message) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + idToken + ",\"error\":{\"code\":" + code.ToString(CultureInfo.InvariantCulture) + ",\"message\":" + Quote(message) + "}}";
}

/// <summary>
/// Same-user named pipe MCP server (default off). Bounded concurrent clients, newline-delimited
/// JSON-RPC, bounded request size, per-call timeout and idle-connection timeout.
/// </summary>
public sealed class McpPipeServer : IAsyncDisposable
{
    private const int DefaultIdleTimeoutMs = 30_000;
    private const int MaxDrainChars = McpProtocol.MaxRequestBytes * 16;

    private readonly string _pipeName;
    private readonly IMcpDataSource _data;
    private readonly McpProtocol _protocol;
    private readonly int _idleTimeoutMs;
    private readonly int _maxConnections;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<Task> _connections = [];
    private Task? _loop;
    private Task? _disposeTask;
    private int _activeConnections;
    private int _disposed;

    public McpPipeServer(
        string pipeName,
        IMcpDataSource data,
        McpProtocol? protocol = null,
        int idleTimeoutMs = DefaultIdleTimeoutMs,
        int maxConnections = 4)
    {
        if (string.IsNullOrWhiteSpace(pipeName))
        {
            throw new ArgumentException("pipe name is required", nameof(pipeName));
        }

        _pipeName = pipeName.Trim();
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _protocol = protocol ?? new McpProtocol();
        _idleTimeoutMs = Math.Clamp(idleTimeoutMs, 50, 600_000);
        _maxConnections = Math.Clamp(maxConnections, 1, 8);
    }

    public string PipeName => _pipeName;

    public int MaxConnections => _maxConnections;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            _loop ??= AcceptLoopAsync();
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            if (Volatile.Read(ref _activeConnections) >= _maxConnections)
            {
                await Task.Delay(20, _cts.Token).ConfigureAwait(false);
                continue;
            }

            NamedPipeServerStream? pipe = null;
            try
            {
                var options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
                pipe = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, _maxConnections, PipeTransmissionMode.Byte, options);
                await pipe.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                Interlocked.Increment(ref _activeConnections);
                NamedPipeServerStream connected = pipe;
                pipe = null;
                Task connection = HandleConnectionSafeAsync(connected);
                lock (_gate)
                {
                    _connections.Add(connection);
                }

                _ = connection.ContinueWith(
                    completed =>
                    {
                        lock (_gate)
                        {
                            _connections.Remove(completed);
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            catch (OperationCanceledException)
            {
                if (pipe is not null)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }

                break;
            }
            catch (IOException)
            {
                if (pipe is not null)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }

                await Task.Delay(100, _cts.Token).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                if (pipe is not null)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }

                await Task.Delay(200, _cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (pipe is not null)
                {
                    await pipe.DisposeAsync().ConfigureAwait(false);
                }

                await Task.Delay(100, _cts.Token).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleConnectionSafeAsync(NamedPipeServerStream pipe)
    {
        try
        {
            await HandleConnectionAsync(pipe, _cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Client disconnected, idled out or server shutdown.
        }
        catch (IOException)
        {
            // Broken pipe / abrupt client disconnect.
        }
        catch (ObjectDisposedException)
        {
            // Shutdown raced the underlying stream.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Keep malformed/failed clients isolated from the accept loop.
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), bufferSize: 4096, leaveOpen: true) { AutoFlush = true };
        using var idleCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var buffer = new BufferedCharReader();
        while (!cancellationToken.IsCancellationRequested)
        {
            idleCts.CancelAfter(_idleTimeoutMs);
            (string? line, bool closeAfterResponse) = await ReadBoundedLineAsync(
                reader,
                buffer,
                idleCts,
                _idleTimeoutMs,
                cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            idleCts.CancelAfter(Timeout.Infinite);
            string? response = await _protocol.HandleLineAsync(line, _data, cancellationToken).ConfigureAwait(false);
            if (response is not null)
            {
                await writer.WriteLineAsync(response.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            if (closeAfterResponse)
            {
                break;
            }
        }
    }

    private sealed class BufferedCharReader
    {
        public char[] Buffer { get; } = new char[4096];

        public int Position { get; set; }

        public int Length { get; set; }
    }

    private static async Task<(string? Line, bool Close)> ReadBoundedLineAsync(
        StreamReader reader,
        BufferedCharReader buffered,
        CancellationTokenSource idleCts,
        int idleTimeoutMs,
        CancellationToken shutdownToken)
    {
        var builder = new StringBuilder();
        bool oversized = false;
        int totalChars = 0;
        while (true)
        {
            if (buffered.Position >= buffered.Length)
            {
                try
                {
                    idleCts.CancelAfter(idleTimeoutMs);
                    buffered.Length = await reader.ReadAsync(buffered.Buffer.AsMemory(0, buffered.Buffer.Length), idleCts.Token).ConfigureAwait(false);
                    buffered.Position = 0;
                    if (buffered.Length == 0)
                    {
                        return builder.Length == 0 && !oversized ? (null, false) : (ToLine(builder, oversized), true);
                    }

                    idleCts.CancelAfter(idleTimeoutMs);
                }
                catch (OperationCanceledException) when (!shutdownToken.IsCancellationRequested)
                {
                    // Idle client: close this connection without affecting other clients.
                    return (null, true);
                }
            }

            char c = buffered.Buffer[buffered.Position++];
            totalChars++;
            if (c == '\n')
            {
                return (ToLine(builder, oversized), false);
            }

            if (c == '\r' && buffered.Position < buffered.Length && buffered.Buffer[buffered.Position] == '\n')
            {
                buffered.Position++;
                return (ToLine(builder, oversized), false);
            }

            if (!oversized)
            {
                if (builder.Length >= McpProtocol.MaxRequestBytes || totalChars > MaxDrainChars)
                {
                    oversized = true;
                    builder.Clear();
                }
                else
                {
                    builder.Append(c);
                }
            }
            else if (totalChars > MaxDrainChars)
            {
                // Malicious client streams without a newline; respond once and close.
                return (new string(' ', McpProtocol.MaxRequestBytes + 1), true);
            }
        }
    }

    private static string ToLine(StringBuilder builder, bool oversized)
    {
        if (oversized)
        {
            return new string(' ', McpProtocol.MaxRequestBytes + 1);
        }

        if (builder.Length > 0 && builder[^1] == '\r')
        {
            builder.Length--;
        }

        return builder.ToString();
    }

    public ValueTask DisposeAsync()
    {
        Task dispose;
        lock (_gate)
        {
            _disposeTask ??= DisposeCoreAsync();
            dispose = _disposeTask;
        }

        return new ValueTask(dispose);
    }

    private async Task DisposeCoreAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _cts.Cancel();
        }

        Task? loop;
        Task[] connections;
        lock (_gate)
        {
            loop = _loop;
            connections = [.. _connections];
        }

        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Shutdown must never surface accept-loop races.
            }
        }

        if (connections.Length > 0)
        {
            try
            {
                await Task.WhenAll(connections).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Bounded shutdown: abandoned clients cannot hold exit indefinitely.
            }
        }

        _cts.Dispose();
    }
}
