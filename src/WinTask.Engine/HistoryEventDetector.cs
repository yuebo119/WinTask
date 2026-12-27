using System;
using System.Collections.Generic;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>Central thresholds for history events (0.3-010). Kept in one place for deterministic tests.</summary>
public static class HistoryEventThresholds
{
    public const double CpuHighPercent = 85;
    public const double CpuCriticalPercent = 95;
    public const long CpuHighDurationMs = 5_000;
    public const double MemoryUsedHighPercent = 90;
    public const double MemoryAvailableLowRatio = 0.08;
    public const long MemoryDurationMs = 10_000;
    public const double DiskSlowLatencyMs = 25;
    public const double DiskBusyPercent = 80;
    public const long DiskDurationMs = 5_000;
    public const double GpuHighPercent = 90;
    public const long GpuDurationMs = 10_000;
    public const long NoDataGapMs = 30_000;
    public const long CooldownMs = 120_000;
}

/// <summary>
/// Converts a stream of system frames into debounced events. Conditions must hold for a
/// configured duration; jitter and repeated alerts within the cooldown are suppressed.
/// </summary>
public sealed class HistoryEventDetector
{
    private readonly Lock _gate = new();
    private ConditionState _cpu;
    private ConditionState _memory;
    private ConditionState _disk;
    private ConditionState _gpu;
    private long _lastFrameTimestampMs;
    private long _noDataCooldownUntilMs;

    public List<HistoryEvent>? Observe(HistoryFramePoint frame, HistoryProcessSample? topProcess, long timestampUnixMs)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (_gate)
        {
            // Duplicate/replayed timestamps must not advance debounce windows or emit duplicate events.
            if (_lastFrameTimestampMs > 0 && timestampUnixMs <= _lastFrameTimestampMs)
            {
                return null;
            }

            List<HistoryEvent>? events = null;
            long ts = timestampUnixMs;

            bool cpuHigh = frame.CpuPercent is { } cpu && cpu >= HistoryEventThresholds.CpuHighPercent;
            if (Update(ref _cpu, cpuHigh, ts, frame.CpuPercent ?? 0, HistoryEventThresholds.CpuHighDurationMs))
            {
                double peak = _cpu.Peak;
                HistoryEventSeverity severity = peak >= HistoryEventThresholds.CpuCriticalPercent
                    ? HistoryEventSeverity.Critical
                    : HistoryEventSeverity.Warning;
                (events ??= []).Add(new HistoryEvent(
                    ts,
                    HistoryEventKind.CpuHigh,
                    severity,
                    severity == HistoryEventSeverity.Critical ? "CPU 持续接近满载" : "CPU 持续偏高",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"CPU 连续 {(HistoryEventThresholds.CpuHighDurationMs / 1000)} 秒高于 {HistoryEventThresholds.CpuHighPercent:0}%，峰值 {peak:0.0}%"),
                    peak,
                    topProcess?.Key,
                    topProcess?.Name));
            }

            bool memoryPressure = frame.MemoryUsedPercent is { } used && used >= HistoryEventThresholds.MemoryUsedHighPercent
                || (frame.MemoryAvailableBytes is { } avail && frame.MemoryTotalBytes is { } total && total > 0
                    && avail / (double)total <= HistoryEventThresholds.MemoryAvailableLowRatio);
            double memoryValue = frame.MemoryUsedPercent ?? 0;
            if (Update(ref _memory, memoryPressure, ts, memoryValue, HistoryEventThresholds.MemoryDurationMs))
            {
                double peak = _memory.Peak;
                (events ??= []).Add(new HistoryEvent(
                    ts,
                    HistoryEventKind.MemoryPressure,
                    peak >= 95 ? HistoryEventSeverity.Critical : HistoryEventSeverity.Warning,
                    "内存压力持续偏高",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"内存使用率持续 {(HistoryEventThresholds.MemoryDurationMs / 1000)} 秒高于 {HistoryEventThresholds.MemoryUsedHighPercent:0}%，峰值 {peak:0.0}%"),
                    peak,
                    topProcess?.Key,
                    topProcess?.Name));
            }

            bool diskSlow = frame.DiskLatencyMs is { } latency && latency >= HistoryEventThresholds.DiskSlowLatencyMs
                && (frame.DiskActivityPercent is null || frame.DiskActivityPercent >= HistoryEventThresholds.DiskBusyPercent);
            double diskValue = frame.DiskLatencyMs ?? 0;
            if (Update(ref _disk, diskSlow, ts, diskValue, HistoryEventThresholds.DiskDurationMs))
            {
                double peak = _disk.Peak;
                (events ??= []).Add(new HistoryEvent(
                    ts,
                    HistoryEventKind.DiskSlow,
                    peak >= 50 ? HistoryEventSeverity.Critical : HistoryEventSeverity.Warning,
                    "磁盘响应变慢",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"磁盘平均响应连续 {(HistoryEventThresholds.DiskDurationMs / 1000)} 秒高于 {HistoryEventThresholds.DiskSlowLatencyMs:0} ms，峰值 {peak:0.0} ms"),
                    peak,
                    topProcess?.Key,
                    topProcess?.Name));
            }

            bool gpuHigh = frame.GpuPercent is { } gpu && gpu >= HistoryEventThresholds.GpuHighPercent;
            if (Update(ref _gpu, gpuHigh, ts, frame.GpuPercent ?? 0, HistoryEventThresholds.GpuDurationMs))
            {
                double peak = _gpu.Peak;
                (events ??= []).Add(new HistoryEvent(
                    ts,
                    HistoryEventKind.GpuHigh,
                    HistoryEventSeverity.Warning,
                    "GPU 持续高负载",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"GPU 连续 {(HistoryEventThresholds.GpuDurationMs / 1000)} 秒高于 {HistoryEventThresholds.GpuHighPercent:0}%，峰值 {peak:0.0}%"),
                    peak,
                    topProcess?.Key,
                    topProcess?.Name));
            }

            if (_lastFrameTimestampMs > 0 && ts - _lastFrameTimestampMs > HistoryEventThresholds.NoDataGapMs && ts >= _noDataCooldownUntilMs)
            {
                long gapMs = ts - _lastFrameTimestampMs;
                (events ??= []).Add(new HistoryEvent(
                    ts,
                    HistoryEventKind.NoData,
                    HistoryEventSeverity.Info,
                    "历史采样出现空档",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"距上一次采样已过去 {gapMs / 1000} 秒，期间数据留空")));
                _noDataCooldownUntilMs = ts + HistoryEventThresholds.CooldownMs;
            }

            if (ts > _lastFrameTimestampMs)
            {
                _lastFrameTimestampMs = ts;
            }

            return events;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _cpu = default;
            _memory = default;
            _disk = default;
            _gpu = default;
            _lastFrameTimestampMs = 0;
            _noDataCooldownUntilMs = 0;
        }
    }

    private static bool Update(ref ConditionState state, bool condition, long ts, double value, long durationMs)
    {
        if (!condition)
        {
            state.StartedAtMs = 0;
            return false;
        }

        if (state.StartedAtMs == 0)
        {
            state.StartedAtMs = ts;
            state.Peak = value;
            return false;
        }

        if (value > state.Peak)
        {
            state.Peak = value;
        }

        if (ts - state.StartedAtMs < durationMs || ts < state.CooldownUntilMs)
        {
            return false;
        }

        state.StartedAtMs = 0;
        state.CooldownUntilMs = ts + HistoryEventThresholds.CooldownMs;
        return true;
    }

    private struct ConditionState
    {
        public long StartedAtMs;
        public long CooldownUntilMs;
        public double Peak;
    }
}
