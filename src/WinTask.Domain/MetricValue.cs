namespace WinTask.Domain;

public enum MetricStatus
{
    Unavailable = 0,
    Available = 1,
    Estimated = 2,
    Stale = 3,
}

/// <summary>A metric reading that keeps missing/stale/estimated semantics explicit.</summary>
public readonly record struct MetricValue<T>(T Value, MetricStatus Status)
    where T : struct
{
    public bool HasValue => Status is MetricStatus.Available or MetricStatus.Estimated or MetricStatus.Stale;

    public static MetricValue<T> Available(T value) => new(value, MetricStatus.Available);

    public static MetricValue<T> Estimated(T value) => new(value, MetricStatus.Estimated);

    public static MetricValue<T> Stale(T value) => new(value, MetricStatus.Stale);

    public static MetricValue<T> Unavailable() => new(default, MetricStatus.Unavailable);
}
