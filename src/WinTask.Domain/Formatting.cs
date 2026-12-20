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

        return percent.Value.ToString("0.0", provider ?? CultureInfo.CurrentCulture) + "%";
    }

    public static string FormatPercentHeader(double? percent, IFormatProvider? provider = null) =>
        percent is null ? NotAvailable : Math.Round(percent.Value, 0, MidpointRounding.AwayFromZero).ToString("0", provider ?? CultureInfo.CurrentCulture) + "%";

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

        string format = unit == 0 ? "0" : "0.0";
        return value.ToString(format, provider ?? CultureInfo.CurrentCulture) + " " + s_byteUnits[unit];
    }

    /// <summary>Process memory: MB with 1 decimal below 1024 MB, otherwise GB with 2 decimals.</summary>
    public static string FormatProcessMemory(double? bytes, IFormatProvider? provider = null)
    {
        if (bytes is null)
        {
            return NotAvailable;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        double mb = bytes.Value / (1024d * 1024d);
        if (mb < 1024d)
        {
            return mb.ToString("0.0", fmt) + " MB";
        }

        return (mb / 1024d).ToString("0.00", fmt) + " GB";
    }

    /// <summary>Process memory: MB with 1 decimal below 1024 MB, otherwise GB with 2 decimals.</summary>
    public static string FormatProcessMemory(long? bytes, IFormatProvider? provider = null)
    {
        if (bytes is null)
        {
            return NotAvailable;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        double mb = bytes.Value / (1024d * 1024d);
        if (mb < 1024d)
        {
            return mb.ToString("0.0", fmt) + " MB";
        }

        return (mb / 1024d).ToString("0.00", fmt) + " GB";
    }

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

        string format = unit == 0 ? "0" : "0.0";
        return value.ToString(format, provider ?? CultureInfo.CurrentCulture) + " " + s_rateUnits[unit];
    }

    public static string FormatNetworkRate(double? mbps, IFormatProvider? provider = null)
    {
        if (mbps is null)
        {
            return NotAvailable;
        }

        IFormatProvider fmt = provider ?? CultureInfo.CurrentCulture;
        double value = mbps.Value;
        return value < 1d
            ? (value * 1000d).ToString("0.0", fmt) + " Kbps"
            : value.ToString("0.00", fmt) + " Mbps";
    }

    /// <summary>KB/s derived from Mbps using 1000-base bytes (1 Mbps = 125 KB/s).</summary>
    public static string FormatNetworkKbpsDetailed(double? mbps, IFormatProvider? provider = null)
    {
        if (mbps is null)
        {
            return NotAvailable;
        }

        return (mbps.Value * 125d).ToString("0.0", provider ?? CultureInfo.CurrentCulture) + " KB/s";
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
            ? (megahertz.Value / 1000d).ToString("0.00", fmt) + " GHz"
            : megahertz.Value.ToString("0", fmt) + " MHz";
    }

    public static string FormatTemperature(double? celsius, IFormatProvider? provider = null) =>
        celsius is null ? NotAvailable : celsius.Value.ToString("0", provider ?? CultureInfo.CurrentCulture) + " °C";

    public static string FormatLatencyMs(double? milliseconds, IFormatProvider? provider = null) =>
        milliseconds is null ? NotAvailable : milliseconds.Value.ToString("0.0", provider ?? CultureInfo.CurrentCulture) + " ms";

    public static string FormatCount(double? count, IFormatProvider? provider = null) =>
        count is null ? NotAvailable : count.Value.ToString("0", provider ?? CultureInfo.CurrentCulture);

    public static string FormatWh(double? milliwattHours, IFormatProvider? provider = null) =>
        milliwattHours is null ? NotAvailable : (milliwattHours.Value / 1000d).ToString("0.0", provider ?? CultureInfo.CurrentCulture) + " Wh";

    public static string FormatWatts(double? watts, IFormatProvider? provider = null) =>
        watts is null ? NotAvailable : watts.Value.ToString("0.0", provider ?? CultureInfo.CurrentCulture) + " W";

    public static string FormatBytesWithUnit(long bytes, IFormatProvider? provider = null) =>
        FormatBytes(bytes, provider);
}
