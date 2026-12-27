using System;
using System.Globalization;

namespace WinTask.Domain;

/// <summary>
/// Display formatting shared by UI, exports and tests. N/A is always an em dash and never zero.
/// Sizes use 1024-base units (Windows convention); network rates use 1000-base bps.
/// </summary>
public static class MetricFormatter
{
    public const string NotAvailable = "—";

    private static readonly string[] s_byteUnits = ["B", "KB", "MB", "GB", "TB"];
    private static readonly string[] s_rateUnits = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];

    public static string FormatPercent(double? percent, IFormatProvider? provider = null)
    {
        if (percent is null)
        {
            return NotAvailable;
        }

        return string.Create(provider ?? CultureInfo.CurrentCulture, $"{percent.Value:0.0}%");
    }

    public static string FormatPercentHeader(double? percent, IFormatProvider? provider = null) =>
        percent is null ? NotAvailable : string.Create(provider ?? CultureInfo.CurrentCulture, $"{Math.Round(percent.Value, 0, MidpointRounding.AwayFromZero):0}%");

    /// <summary>
    /// Network header summary: keep one decimal below 10% so small real traffic (for example 2 Mbps on
    /// a 1 Gbps link = 0.2%) is not rounded away to 0%, and mark positive values below 0.05% as &lt;0.1%.
    /// </summary>
    public static string FormatNetworkPercentHeader(double? percent, IFormatProvider? provider = null)
    {
        if (percent is null)
        {
            return NotAvailable;
        }

        double value = Math.Max(0d, percent.Value);
        if (value == 0d)
        {
            return "0%";
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        return value switch
        {
            < 0.05d => "<0.1%",
            < 10d => string.Create(fmt, $"{value:0.0}%"),
            _ => string.Create(fmt, $"{Math.Round(value, 0, MidpointRounding.AwayFromZero):0}%"),
        };
    }

    public static string FormatBytes(long? bytes, IFormatProvider? provider = null) =>
        FormatBytes(bytes is null ? null : (double)bytes.Value, provider);

    public static string FormatBytes(double? bytes, IFormatProvider? provider = null)
    {
        if (bytes is null)
        {
            return NotAvailable;
        }

        double value = bytes.Value;
        if (value < 0)
        {
            value = 0;
        }

        int unit = 0;
        while (value >= 1024d && unit < s_byteUnits.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        // Promote after rounding so 1048575 B shows 1.0 MB instead of 1024.0 KB.
        double rounded = unit == 0 ? Math.Round(value, 0, MidpointRounding.AwayFromZero) : Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (rounded >= 1024d && unit < s_byteUnits.Length - 1)
        {
            value = rounded / 1024d;
            unit++;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        return unit == 0
            ? string.Create(fmt, $"{value:0} {s_byteUnits[0]}")
            : string.Create(fmt, $"{value:0.0} {s_byteUnits[unit]}");
    }

    /// <summary>Process memory: Task Manager style — always MB with 1 decimal and locale grouping (e.g. 1,546.2 MB).</summary>
    public static string FormatProcessMemory(double? bytes, IFormatProvider? provider = null)
    {
        if (bytes is null)
        {
            return NotAvailable;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        double mb = Math.Max(0d, bytes.Value) / (1024d * 1024d);
        return string.Create(fmt, $"{mb:#,##0.0} MB");
    }

    /// <summary>Process memory: Task Manager style — always MB with 1 decimal and locale grouping (e.g. 1,546.2 MB).</summary>
    public static string FormatProcessMemory(long? bytes, IFormatProvider? provider = null)
    {
        if (bytes is null)
        {
            return NotAvailable;
        }

        return FormatProcessMemory((double)bytes.Value, provider);
    }

    /// <summary>
    /// Compact used/total GPU memory pair in one shared unit (e.g. "7/512 MB", "0.0/16.1 GB").
    /// The total selects the unit; GB keeps one decimal, MB/KB round to whole numbers.
    /// </summary>
    public static string FormatMemoryPair(double? usedBytes, double? totalBytes, bool spaced = false, IFormatProvider? provider = null)
    {
        if (totalBytes is null || totalBytes.Value <= 0 || double.IsNaN(totalBytes.Value) || double.IsInfinity(totalBytes.Value))
        {
            return NotAvailable;
        }

        double total = totalBytes.Value;
        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        string separator = spaced ? " / " : "/";
        string usedText;
        string totalText;
        string unit;
        if (total >= 1024d * 1024d * 1024d)
        {
            unit = "GB";
            totalText = string.Create(fmt, $"{total / (1024d * 1024d * 1024d):0.0}");
            usedText = usedBytes is { } u && !double.IsNaN(u) && !double.IsInfinity(u)
                ? string.Create(fmt, $"{Math.Max(0d, u) / (1024d * 1024d * 1024d):0.0}")
                : NotAvailable;
        }
        else if (total >= 1024d * 1024d)
        {
            unit = "MB";
            totalText = string.Create(fmt, $"{total / (1024d * 1024d):0}");
            usedText = usedBytes is { } u && !double.IsNaN(u) && !double.IsInfinity(u)
                ? string.Create(fmt, $"{Math.Max(0d, u) / (1024d * 1024d):0}")
                : NotAvailable;
        }
        else
        {
            unit = "KB";
            totalText = string.Create(fmt, $"{total / 1024d:0}");
            usedText = usedBytes is { } u && !double.IsNaN(u) && !double.IsInfinity(u)
                ? string.Create(fmt, $"{Math.Max(0d, u) / 1024d:0}")
                : NotAvailable;
        }

        return usedText + separator + totalText + " " + unit;
    }

    /// <summary>Task Manager shows an empty compressed store as "0 MB" rather than "0 B".</summary>
    public static string FormatCompressedBytes(double? bytes, IFormatProvider? provider = null) =>
        bytes is null ? NotAvailable : bytes.Value <= 0 ? "0 MB" : FormatBytes(bytes, provider);

    public static string FormatBytesPerSecond(long? bytesPerSecond, IFormatProvider? provider = null) =>
        FormatBytesPerSecond(bytesPerSecond is null ? null : (double)bytesPerSecond.Value, provider);

    public static string FormatBytesPerSecond(double? bytesPerSecond, IFormatProvider? provider = null)
    {
        if (bytesPerSecond is null)
        {
            return NotAvailable;
        }

        double value = Math.Max(0d, bytesPerSecond.Value);
        int unit = 0;
        while (value >= 1024d && unit < s_rateUnits.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        double rounded = unit == 0 ? Math.Round(value, 0, MidpointRounding.AwayFromZero) : Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (rounded >= 1024d && unit < s_rateUnits.Length - 1)
        {
            value = rounded / 1024d;
            unit++;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        return unit == 0
            ? string.Create(fmt, $"{value:0} {s_rateUnits[0]}")
            : string.Create(fmt, $"{value:0.0} {s_rateUnits[unit]}");
    }

    public static string FormatNetworkRate(double? mbps, IFormatProvider? provider = null)
    {
        if (mbps is null)
        {
            return NotAvailable;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        double value = Math.Max(0d, mbps.Value);
        return value < 1d
            ? string.Create(fmt, $"{value * 1000d:0.0} Kbps")
            : string.Create(fmt, $"{value:0.00} Mbps");
    }

    /// <summary>KB/s derived from Mbps using 1000-base bytes (1 Mbps = 125 KB/s).</summary>
    public static string FormatNetworkKbpsDetailed(double? mbps, IFormatProvider? provider = null)
    {
        if (mbps is null)
        {
            return NotAvailable;
        }

        return string.Create(provider ?? CultureInfo.CurrentCulture, $"{Math.Max(0d, mbps.Value) * 125d:0.0} KB/s");
    }

    private static readonly string[] s_networkByteRateUnits = ["B/s", "KB/s", "MB/s", "GB/s", "TB/s"];

    /// <summary>
    /// Intuitive byte rate derived from Mbps using 1000-base network units (1 Mbps = 125 KB/s):
    /// e.g. 0.008 Mbps → "1.0 KB/s", 80 Mbps → "10.0 MB/s". Null stays N/A; 0 is a real rate.
    /// </summary>
    public static string FormatNetworkByteRate(double? mbps, IFormatProvider? provider = null)
    {
        if (mbps is null)
        {
            return NotAvailable;
        }

        double value = Math.Max(0d, mbps.Value) * 125_000d;
        int unit = 0;
        while (value >= 1000d && unit < s_networkByteRateUnits.Length - 1)
        {
            value /= 1000d;
            unit++;
        }

        double rounded = unit == 0 ? Math.Round(value, 0, MidpointRounding.AwayFromZero) : Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (rounded >= 1000d && unit < s_networkByteRateUnits.Length - 1)
        {
            value = rounded / 1000d;
            unit++;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        return unit == 0
            ? string.Create(fmt, $"{value:0} {s_networkByteRateUnits[0]}")
            : string.Create(fmt, $"{value:0.0} {s_networkByteRateUnits[unit]}");
    }

    public static string FormatPowerLevel(ProcessPowerLevel? level) => level switch
    {
        ProcessPowerLevel.VeryLow => "非常低",
        ProcessPowerLevel.Low => "低",
        ProcessPowerLevel.Medium => "中",
        ProcessPowerLevel.High => "高",
        ProcessPowerLevel.VeryHigh => "非常高",
        _ => NotAvailable,
    };

    public static string FormatFrequencyMhz(double? megahertz, IFormatProvider? provider = null)
    {
        if (megahertz is null)
        {
            return NotAvailable;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        return megahertz.Value >= 1000d
            ? string.Create(fmt, $"{megahertz.Value / 1000d:0.00} GHz")
            : string.Create(fmt, $"{megahertz.Value:0} MHz");
    }

    public static string FormatTemperature(double? celsius, IFormatProvider? provider = null) =>
        celsius is null ? NotAvailable : string.Create(provider ?? CultureInfo.CurrentCulture, $"{celsius.Value:0} °C");

    public static string FormatLatencyMs(double? milliseconds, IFormatProvider? provider = null) =>
        milliseconds is null ? NotAvailable : string.Create(provider ?? CultureInfo.CurrentCulture, $"{milliseconds.Value:0.0} ms");

    public static string FormatCount(double? count, IFormatProvider? provider = null) =>
        count is null ? NotAvailable : string.Create(provider ?? CultureInfo.CurrentCulture, $"{count.Value:0}");

    public static string FormatIops(double? operationsPerSecond, IFormatProvider? provider = null) =>
        operationsPerSecond is null
            ? NotAvailable
            : string.Create(provider ?? CultureInfo.CurrentCulture, $"{Math.Max(0d, operationsPerSecond.Value):0.0} /s");

    public static string FormatWh(double? milliwattHours, IFormatProvider? provider = null) =>
        milliwattHours is null ? NotAvailable : string.Create(provider ?? CultureInfo.CurrentCulture, $"{milliwattHours.Value / 1000d:0.0} Wh");

    public static string FormatWatts(double? watts, IFormatProvider? provider = null) =>
        watts is null ? NotAvailable : string.Create(provider ?? CultureInfo.CurrentCulture, $"{watts.Value:0.0} W");

    public static string FormatBytesWithUnit(long bytes, IFormatProvider? provider = null) =>
        FormatBytes(bytes, provider);
}
