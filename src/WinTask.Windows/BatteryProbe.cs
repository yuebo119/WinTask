using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal sealed record BatteryReading(BatteryMetrics Metrics, BatteryHardwareInfo Hardware);

/// <summary>
/// Battery/AC state via GetSystemPowerStatus and Battery Class IOCTLs (tag, information, status).
/// Desktop machines report no battery; missing fields stay Unavailable.
/// </summary>
internal static unsafe class BatteryProbe
{
    private const uint IoctlBatteryQueryTag = 0x294040;
    private const uint IoctlBatteryQueryInformation = 0x294044;
    private const uint IoctlBatteryQueryStatus = 0x294048;
    private const uint BatteryInformationLevel = 0;
    private const uint BatteryEstimatedTimeLevel = 3;
    private const uint BatteryDeviceNameLevel = 4;
    private const uint BatteryManufactureNameLevel = 6;
    private const uint BatterySerialNumberLevel = 7;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private static readonly Guid s_batteryClassGuid = new("72631e54-78a4-11d0-bcf7-00aa00b7b32a");

    /// <summary>Lightweight live status via GetSystemPowerStatus only (no device/setupapi enumeration).</summary>
    public static BatteryMetrics ReadQuick(long nowUnixMs)
    {
        NativeMethods.GetSystemPowerStatus(out SystemPowerStatus power);
        bool? onAc = power.AcLineStatus switch
        {
            0 => false,
            1 => true,
            _ => null,
        };
        bool? charging = (power.BatteryFlag & 0x08) != 0 && power.BatteryFlag != 255
            ? true
            : power.BatteryFlag == 255 ? null : (power.AcLineStatus == 1 ? false : null);

        double? chargePercent = power.BatteryLifePercent <= 100 ? power.BatteryLifePercent : null;
        int? remainingMinutes = power.BatteryLifeTime >= 0 ? (int)(power.BatteryLifeTime / 60) : null;
        bool hasBattery = power.BatteryFlag != 128 && power.BatteryFlag != 255;
        return new BatteryMetrics
        {
            IsPresent = hasBattery,
            OnAcPower = onAc,
            IsCharging = charging,
            ChargePercent = chargePercent is null ? MetricValue<double>.Unavailable(MetricSource.Win32) : MetricValue<double>.Valid(chargePercent.Value, MetricSource.Win32, nowUnixMs),
            EstimatedRemainingMinutes = remainingMinutes is null ? MetricValue<int>.Unavailable(MetricSource.Win32) : MetricValue<int>.Valid(remainingMinutes.Value, MetricSource.Win32, nowUnixMs),
            VoltageVolts = MetricValue<double>.Unavailable(MetricSource.Win32),
            DischargePowerWatts = MetricValue<double>.Unavailable(MetricSource.Win32),
        };
    }

    public static BatteryReading Read(long nowUnixMs)
    {
        NativeMethods.GetSystemPowerStatus(out SystemPowerStatus power);
        bool? onAc = power.AcLineStatus switch
        {
            0 => false,
            1 => true,
            _ => null,
        };
        bool? charging = (power.BatteryFlag & 0x08) != 0 && power.BatteryFlag != 255
            ? true
            : power.BatteryFlag == 255 ? null : (power.AcLineStatus == 1 ? false : null);

        double? chargePercent = power.BatteryLifePercent <= 100 ? power.BatteryLifePercent : null;
        int? remainingMinutes = power.BatteryLifeTime >= 0 ? (int)(power.BatteryLifeTime / 60) : null;

        // BatteryFlag 128 means the firmware reports no system battery: skip SetupAPI class
        // enumeration (which would load setupapi/drvstore modules for nothing) on desktops.
        BatteryDevice? device = power.BatteryFlag == 128 ? null : ReadFirstBattery();
        if (device is null)
        {
            bool hasBattery = power.BatteryFlag != 128 && power.BatteryFlag != 255;
            if (!hasBattery)
            {
                var noBatteryMetrics = new BatteryMetrics
                {
                    IsPresent = false,
                    OnAcPower = onAc,
                    ChargePercent = MetricValue<double>.Unavailable(MetricSource.Win32),
                    VoltageVolts = MetricValue<double>.Unavailable(MetricSource.Win32),
                    DischargePowerWatts = MetricValue<double>.Unavailable(MetricSource.Win32),
                };
                return new BatteryReading(noBatteryMetrics, new BatteryHardwareInfo { IsPresent = false, UnavailableReason = "未检测到电池" });
            }

            var systemOnly = new BatteryMetrics
            {
                IsPresent = true,
                OnAcPower = onAc,
                IsCharging = charging,
                ChargePercent = chargePercent is null ? MetricValue<double>.Unavailable(MetricSource.Win32) : MetricValue<double>.Valid(chargePercent.Value, MetricSource.Win32, nowUnixMs),
                VoltageVolts = MetricValue<double>.Unavailable(MetricSource.Win32),
                DischargePowerWatts = MetricValue<double>.Unavailable(MetricSource.Win32),
                EstimatedRemainingMinutes = remainingMinutes is null ? MetricValue<int>.Unavailable(MetricSource.Win32) : MetricValue<int>.Valid(remainingMinutes.Value, MetricSource.Win32, nowUnixMs),
            };
            return new BatteryReading(systemOnly, new BatteryHardwareInfo
            {
                IsPresent = true,
                OnAcPower = onAc,
                IsCharging = charging,
                ChargePercent = chargePercent,
                EstimatedRemainingMinutes = remainingMinutes,
                UnavailableReason = "电池 IOCTL 不可用",
            });
        }

        double? statusCapacityPercent = null;
        if (device.DesignCapacityMwh is > 0 && device.FullChargeCapacityMwh is > 0 && device.CurrentCapacityMwh is not null)
        {
            statusCapacityPercent = Math.Clamp(device.CurrentCapacityMwh.Value / device.FullChargeCapacityMwh.Value * 100d, 0d, 100d);
        }

        double? finalPercent = chargePercent ?? statusCapacityPercent;
        MetricValue<double> health = device.DesignCapacityMwh is > 0 && device.FullChargeCapacityMwh is > 0
            ? MetricValue<double>.Valid(Math.Clamp(device.FullChargeCapacityMwh.Value / device.DesignCapacityMwh.Value * 100d, 0d, 200d), MetricSource.Win32, nowUnixMs)
            : MetricValue<double>.Unavailable(MetricSource.Win32);

        var metrics = new BatteryMetrics
        {
            IsPresent = true,
            OnAcPower = onAc,
            IsCharging = charging,
            ChargePercent = ToMetric(finalPercent, nowUnixMs),
            VoltageVolts = ToMetric(device.VoltageVolts, nowUnixMs),
            DischargePowerWatts = ToMetric(device.DischargePowerWatts, nowUnixMs),
            DesignCapacityMwh = ToMetric(device.DesignCapacityMwh is null ? null : (double)device.DesignCapacityMwh.Value, nowUnixMs),
            FullChargeCapacityMwh = ToMetric(device.FullChargeCapacityMwh is null ? null : (double)device.FullChargeCapacityMwh.Value, nowUnixMs),
            CurrentCapacityMwh = ToMetric(device.CurrentCapacityMwh is null ? null : (double)device.CurrentCapacityMwh.Value, nowUnixMs),
            HealthPercent = health,
            CycleCount = device.CycleCount is null ? MetricValue<int>.Unavailable(MetricSource.Win32) : MetricValue<int>.Valid(device.CycleCount.Value, MetricSource.Win32, nowUnixMs),
            EstimatedRemainingMinutes = device.EstimatedRemainingMinutes is null ? MetricValue<int>.Unavailable(MetricSource.Win32) : MetricValue<int>.Valid(device.EstimatedRemainingMinutes.Value, MetricSource.Win32, nowUnixMs),
            Chemistry = device.Chemistry,
            Manufacturer = device.Manufacturer,
            Model = device.Model,
            SerialNumber = device.SerialNumber,
            DevicePath = device.DevicePath,
        };

        var hardware = new BatteryHardwareInfo
        {
            IsPresent = true,
            Manufacturer = device.Manufacturer,
            Model = device.Model,
            SerialNumber = device.SerialNumber,
            Chemistry = device.Chemistry,
            DevicePath = device.DevicePath,
            DesignCapacityMwh = device.DesignCapacityMwh,
            FullChargeCapacityMwh = device.FullChargeCapacityMwh,
            CurrentCapacityMwh = device.CurrentCapacityMwh,
            HealthPercent = health.HasValue ? health.Value : null,
            CycleCount = device.CycleCount,
            VoltageVolts = device.VoltageVolts,
            DischargePowerWatts = device.DischargePowerWatts,
            EstimatedRemainingMinutes = device.EstimatedRemainingMinutes,
            OnAcPower = onAc,
            IsCharging = charging,
            ChargePercent = finalPercent,
        };

        return new BatteryReading(metrics, hardware);
    }

    private static MetricValue<double> ToMetric(double? value, long nowUnixMs) =>
        value is null ? MetricValue<double>.Unavailable(MetricSource.Win32) : MetricValue<double>.Valid(value.Value, MetricSource.Win32, nowUnixMs);

    private static BatteryDevice? ReadFirstBattery()
    {
        nint deviceInfo = 0;
        fixed (Guid* classGuid = &s_batteryClassGuid)
        {
            deviceInfo = NativeMethods.SetupDiGetClassDevsW(classGuid, null, 0, 0x02 | 0x10);
        }

        if (deviceInfo == 0 || deviceInfo == -1)
        {
            return null;
        }

        try
        {
            for (uint index = 0; index < 16; index++)
            {
                var data = new SpDeviceInterfaceData { CbSize = (uint)sizeof(SpDeviceInterfaceData) };
                Guid classGuid = s_batteryClassGuid;
                if (NativeMethods.SetupDiEnumDeviceInterfaces(deviceInfo, 0, &classGuid, index, ref data) == 0)
                {
                    break;
                }

                if (NativeMethods.SetupDiGetDeviceInterfaceDetailW(deviceInfo, ref data, null, 0, out uint requiredSize, 0) == 0
                    && System.Runtime.InteropServices.Marshal.GetLastWin32Error() != 122)
                {
                    continue;
                }

                if (requiredSize == 0 || requiredSize > 8192)
                {
                    continue;
                }

                byte[] buffer = new byte[requiredSize];
                fixed (byte* ptr = buffer)
                {
                    *(uint*)ptr = (uint)(IntPtr.Size == 8 ? 8 : 6);
                    if (NativeMethods.SetupDiGetDeviceInterfaceDetailW(deviceInfo, ref data, ptr, requiredSize, out _, 0) == 0)
                    {
                        continue;
                    }

                    string devicePath = new string((char*)(ptr + 4));
                    BatteryDevice? device = ReadBatteryDevice(devicePath);
                    if (device is not null)
                    {
                        return device;
                    }
                }
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(deviceInfo);
        }

        return null;
    }

    private static BatteryDevice? ReadBatteryDevice(string devicePath)
    {
        nint handle = NativeMethods.CreateFileW(devicePath, GenericRead | GenericWrite, 3, 0, 3, 0, 0);
        if (handle == 0 || handle == -1)
        {
            handle = NativeMethods.CreateFileW(devicePath, GenericRead, 3, 0, 3, 0, 0);
            if (handle == 0 || handle == -1)
            {
                return null;
            }
        }

        try
        {
            uint tag = QueryTag(handle);
            if (tag == 0)
            {
                return null;
            }

            var device = new BatteryDevice { DevicePath = devicePath };
            byte[] infoBuffer = new byte[64];
            var query = new BatteryQueryInformation { BatteryTag = tag, InformationLevel = BatteryInformationLevel };
            fixed (byte* outPtr = infoBuffer)
            {
                if (NativeMethods.DeviceIoControl(handle, IoctlBatteryQueryInformation, &query, (uint)sizeof(BatteryQueryInformation), outPtr, (uint)infoBuffer.Length, out uint returned, 0) != 0
                    && returned >= 32)
                {
                    var info = (BatteryInformation*)outPtr;
                    if (info->DesignedCapacity > 0)
                    {
                        device.DesignCapacityMwh = info->DesignedCapacity;
                    }

                    if (info->FullChargedCapacity > 0)
                    {
                        device.FullChargeCapacityMwh = info->FullChargedCapacity;
                    }

                    if (info->CycleCount > 0)
                    {
                        device.CycleCount = (int)info->CycleCount;
                    }

                    device.Chemistry = ChemistryName(info->Chemistry[0], info->Chemistry[1], info->Chemistry[2], info->Chemistry[3]);
                }
            }

            device.Manufacturer = QueryString(handle, tag, BatteryManufactureNameLevel);
            device.Model = QueryString(handle, tag, BatteryDeviceNameLevel);
            device.SerialNumber = QueryString(handle, tag, BatterySerialNumberLevel);

            var wait = new BatteryWaitStatus { BatteryTag = tag, Timeout = 0 };
            var status = default(BatteryStatus);
            if (NativeMethods.DeviceIoControl(handle, IoctlBatteryQueryStatus, &wait, (uint)sizeof(BatteryWaitStatus), &status, (uint)sizeof(BatteryStatus), out uint statusReturned, 0) != 0
                && statusReturned >= (uint)sizeof(BatteryStatus))
            {
                if (status.Capacity > 0)
                {
                    device.CurrentCapacityMwh = status.Capacity;
                }

                if (status.Voltage > 0)
                {
                    device.VoltageVolts = status.Voltage / 1000d;
                    if ((status.PowerState & 0x02) != 0 && status.Rate < 0)
                    {
                        // Discharge power estimated as voltage × current derived from the reported rate.
                        double currentAmps = status.Voltage > 0 ? Math.Abs(status.Rate) / (double)status.Voltage : 0;
                        device.DischargePowerWatts = status.Voltage / 1000d * currentAmps;
                    }
                }
            }

            uint remainingSeconds = 0;
            var timeQuery = new BatteryQueryInformation { BatteryTag = tag, InformationLevel = BatteryEstimatedTimeLevel, AtRate = 0 };
            if (NativeMethods.DeviceIoControl(handle, IoctlBatteryQueryInformation, &timeQuery, (uint)sizeof(BatteryQueryInformation), &remainingSeconds, sizeof(uint), out _, 0) != 0
                && remainingSeconds != 0 && remainingSeconds < 0xFFFFFFFF)
            {
                device.EstimatedRemainingMinutes = (int)(remainingSeconds / 60);
            }

            return device;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static uint QueryTag(nint handle)
    {
        uint timeout = 0;
        uint tag = 0;
        return NativeMethods.DeviceIoControl(handle, IoctlBatteryQueryTag, &timeout, sizeof(uint), &tag, sizeof(uint), out _, 0) != 0 ? tag : 0;
    }

    private static string? QueryString(nint handle, uint tag, uint level)
    {
        byte[] buffer = new byte[512];
        var query = new BatteryQueryInformation { BatteryTag = tag, InformationLevel = level };
        fixed (byte* ptr = buffer)
        {
            if (NativeMethods.DeviceIoControl(handle, IoctlBatteryQueryInformation, &query, (uint)sizeof(BatteryQueryInformation), ptr, (uint)buffer.Length, out uint returned, 0) == 0 || returned < 2)
            {
                return null;
            }

            int chars = (int)Math.Min(returned / 2, (uint)(buffer.Length / 2 - 1));
            string text = new string((char*)ptr, 0, chars).TrimEnd('\0').Trim();
            return text.Length == 0 ? null : text;
        }
    }

    private static string? ChemistryName(byte a, byte b, byte c, byte d)
    {
        string code = Encoding.ASCII.GetString([a, b, c, d]).Trim();
        return code switch
        {
            "LION" => "锂离子 (Li-Ion)",
            "LiP" or "LIP" => "锂聚合物 (Li-Po)",
            "NiMH" => "镍氢 (NiMH)",
            "NiCd" => "镍镉 (NiCd)",
            "PbAc" or "PBAC" => "铅酸 (Pb)",
            "" => null,
            _ => code,
        };
    }

    private sealed class BatteryDevice
    {
        public string? DevicePath { get; set; }

        public string? Manufacturer { get; set; }

        public string? Model { get; set; }

        public string? SerialNumber { get; set; }

        public string? Chemistry { get; set; }

        public long? DesignCapacityMwh { get; set; }

        public long? FullChargeCapacityMwh { get; set; }

        public long? CurrentCapacityMwh { get; set; }

        public int? CycleCount { get; set; }

        public double? VoltageVolts { get; set; }

        public double? DischargePowerWatts { get; set; }

        public int? EstimatedRemainingMinutes { get; set; }
    }
}

/// <summary>Battery live metrics port implementation.</summary>
public sealed class BatterySource : IBatterySource
{
    private readonly TimeProvider _timeProvider;

    public BatterySource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ValueTask<Result<BatteryMetrics>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            BatteryMetrics metrics = BatteryProbe.ReadQuick(_timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
            return ValueTask.FromResult(Result<BatteryMetrics>.Success(metrics));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<BatteryMetrics>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "battery"));
        }
    }
}
