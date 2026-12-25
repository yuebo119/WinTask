using System;
using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct MemoryStatusEx
{
    public uint Length;
    public uint MemoryLoad;
    public ulong TotalPhys;
    public ulong AvailPhys;
    public ulong TotalPageFile;
    public ulong AvailPageFile;
    public ulong TotalVirtual;
    public ulong AvailVirtual;
    public ulong AvailExtendedVirtual;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PerformanceInformation
{
    public uint Cb;
    public nuint CommitTotal;
    public nuint CommitLimit;
    public nuint CommitPeak;
    public nuint PhysicalTotal;
    public nuint PhysicalAvailable;
    public nuint SystemCache;
    public nuint KernelTotal;
    public nuint KernelPaged;
    public nuint KernelNonpaged;
    public uint PageSize;
    public uint ReservedPadding;
    public nuint HandleCount;
    public nuint ProcessCount;
    public nuint ThreadCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ProcessorPowerInformation
{
    public uint Number;
    public uint MaxMhz;
    public uint CurrentMhz;
    public uint MhzLimit;
    public uint MaxIdleState;
    public uint CurrentIdleState;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SystemInfo
{
    public ushort ProcessorArchitecture;
    public ushort Reserved;
    public uint PageSize;
    public nint MinimumApplicationAddress;
    public nint MaximumApplicationAddress;
    public nuint ActiveProcessorMask;
    public uint NumberOfProcessors;
    public uint ProcessorType;
    public uint AllocationGranularity;
    public ushort ProcessorLevel;
    public ushort ProcessorRevision;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct OsVersionInfoW
{
    public uint Size;
    public uint MajorVersion;
    public uint MinorVersion;
    public uint BuildNumber;
    public uint PlatformId;
    public fixed ushort ServicePack[128];
}

[StructLayout(LayoutKind.Sequential)]
internal struct UnicodeString
{
    public ushort Length;
    public ushort MaximumLength;
    public nint Buffer;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SystemProcessInformation
{
    public uint NextEntryOffset;
    public uint NumberOfThreads;
    public long WorkingSetPrivateSize;
    public uint HardFaultCount;
    public uint NumberOfThreadsHighWatermark;
    public ulong CycleTime;
    public long CreateTime;
    public long UserTime;
    public long KernelTime;
    public UnicodeString ImageName;
    public int BasePriority;
    public nint UniqueProcessId;
    public nint InheritedFromUniqueProcessId;
    public uint HandleCount;
    public uint SessionId;
    public nuint UniqueProcessKey;
    public nuint PeakVirtualSize;
    public nuint VirtualSize;
    public uint PageFaultCount;
    public nuint PeakWorkingSetSize;
    public nuint WorkingSetSize;
    public nuint QuotaPeakPagedPoolUsage;
    public nuint QuotaPagedPoolUsage;
    public nuint QuotaPeakNonPagedPoolUsage;
    public nuint QuotaNonPagedPoolUsage;
    public nuint PagefileUsage;
    public nuint PeakPagefileUsage;
    public nuint PrivatePageCount;
    public long ReadOperationCount;
    public long WriteOperationCount;
    public long OtherOperationCount;
    public long ReadTransferCount;
    public long WriteTransferCount;
    public long OtherTransferCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SystemThreadInformation
{
    public long KernelTime;
    public long UserTime;
    public long CreateTime;
    public uint WaitTime;
    public uint ReservedPadding;
    public nint StartAddress;
    public ClientId ClientId;
    public int Priority;
    public int BasePriority;
    public uint ContextSwitches;
    public uint ThreadState;
    public uint WaitReason;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ClientId
{
    public nint UniqueProcess;
    public nint UniqueThread;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SystemProcessorPerformanceInformation
{
    public long IdleTime;
    public long KernelTime;
    public long UserTime;
    public long DpcTime;
    public long InterruptTime;
    public uint InterruptCount;
    public uint ReservedPadding;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SystemPowerStatus
{
    public byte AcLineStatus;
    public byte BatteryFlag;
    public byte BatteryLifePercent;
    public byte SystemStatusFlag;
    public int BatteryLifeTime;
    public int BatteryFullLifeTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BatteryQueryInformation
{
    public uint BatteryTag;
    public uint InformationLevel;
    public int AtRate;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BatteryInformation
{
    public uint Capabilities;
    public byte Technology;
    public byte Reserved0;
    public byte Reserved1;
    public byte Reserved2;
    public fixed byte Chemistry[4];
    public uint DesignedCapacity;
    public uint FullChargedCapacity;
    public uint DefaultAlert1;
    public uint DefaultAlert2;
    public uint CriticalBias;
    public uint CycleCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BatteryWaitStatus
{
    public uint BatteryTag;
    public uint Timeout;
    public uint PowerState;
    public uint LowCapacity;
    public uint HighCapacity;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BatteryStatus
{
    public uint PowerState;
    public uint Capacity;
    public uint Voltage;
    public int Rate;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct StartupInfo
{
    public uint Cb;
    public char* Reserved;
    public char* Desktop;
    public char* Title;
    public uint X;
    public uint Y;
    public uint XSize;
    public uint YSize;
    public uint XCountChars;
    public uint YCountChars;
    public uint FillAttribute;
    public uint Flags;
    public ushort ShowWindow;
    public ushort Reserved2;
    public nint ReservedPtr;
    public nint StandardInput;
    public nint StandardOutput;
    public nint StandardError;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ProcessInformation
{
    public nint Process;
    public nint Thread;
    public uint ProcessId;
    public uint ThreadId;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SpDeviceInterfaceData
{
    public uint CbSize;
    public Guid InterfaceClassGuid;
    public uint Flags;
    public nuint Reserved;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PdhFmtCounterValue
{
    public uint CStatus;
    public double DoubleValue;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PdhFmtCounterValueItem
{
    public nint Name;
    public PdhFmtCounterValue Value;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DiskPerformance
{
    public long BytesRead;
    public long BytesWritten;
    public long ReadTime;
    public long WriteTime;
    public long IdleTime;
    public uint ReadCount;
    public uint WriteCount;
    public uint QueueDepth;
    public uint SplitCount;
    public long QueryTime;
    public uint StorageDeviceNumber;
    public fixed char StorageManagerName[8];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct StoragePropertyQuery
{
    public uint PropertyId;
    public uint QueryType;
    public fixed byte AdditionalParameters[1];
}

[StructLayout(LayoutKind.Sequential)]
internal struct StorageProtocolSpecificData
{
    public uint ProtocolType;
    public uint DataType;
    public uint ProtocolDataRequestValue;
    public uint ProtocolDataRequestSubValue;
    public uint ProtocolDataOffset;
    public uint ProtocolDataLength;
    public uint FixedProtocolReturnData;
    public uint ProtocolDataRequestSubValue2;
    public uint ProtocolDataRequestSubValue3;
    public uint ProtocolDataRequestSubValue4;
}

[StructLayout(LayoutKind.Sequential)]
internal struct StorageProtocolSpecificQuery
{
    public StoragePropertyQuery Query;
    public StorageProtocolSpecificData ProtocolData;
}

[StructLayout(LayoutKind.Sequential)]
internal struct StorageProtocolDataDescriptor
{
    public uint Version;
    public uint Size;
    public StorageProtocolSpecificData ProtocolSpecificData;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct StorageDeviceDescriptor
{
    public uint Version;
    public uint Size;
    public byte DeviceType;
    public byte DeviceTypeModifier;
    public byte RemovableMedia;
    public byte CommandQueueing;
    public uint VendorIdOffset;
    public uint ProductIdOffset;
    public uint ProductRevisionOffset;
    public uint SerialNumberOffset;
    public uint BusType;
    public uint RawPropertiesLength;
    public fixed byte RawDeviceProperties[1];
}

[StructLayout(LayoutKind.Sequential)]
internal struct VolumeDiskExtentsHeader
{
    public uint NumberOfDiskExtents;
    public uint Reserved;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DiskExtent
{
    public uint DiskNumber;
    public long StartingOffset;
    public long ExtentLength;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MibIfRow2
{
    public ulong InterfaceLuid;
    public uint InterfaceIndex;
    public Guid InterfaceGuid;
    public fixed char Alias[257];
    public fixed char Description[257];
    public uint PhysicalAddressLength;
    public fixed byte PhysicalAddress[32];
    public fixed byte PermanentPhysicalAddress[32];
    public uint Mtu;
    public uint Type;
    public uint TunnelType;
    public uint MediaType;
    public uint PhysicalMediumType;
    public uint AccessType;
    public uint DirectionType;
    public byte InterfaceAndOperStatusFlags;
    public uint OperStatus;
    public uint AdminStatus;
    public uint MediaConnectState;
    public Guid NetworkGuid;
    public uint ConnectionType;
    public ulong TransmitLinkSpeed;
    public ulong ReceiveLinkSpeed;
    public ulong InOctets;
    public ulong InUcastPkts;
    public ulong InNUcastPkts;
    public ulong InDiscards;
    public ulong InErrors;
    public ulong InUnknownProtos;
    public ulong InUcastOctets;
    public ulong InMulticastOctets;
    public ulong InBroadcastOctets;
    public ulong OutOctets;
    public ulong OutUcastPkts;
    public ulong OutNUcastPkts;
    public ulong OutDiscards;
    public ulong OutErrors;
    public ulong OutUcastOctets;
    public ulong OutMulticastOctets;
    public ulong OutBroadcastOctets;
    public ulong OutQLen;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MibIfTable2Header
{
    public uint NumEntries;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct IpAdapterAddressesHeader
{
    public uint Length;
    public uint IfIndex;
    public nint Next;
    public nint AdapterName;
    public nint FirstUnicastAddress;
    public nint FirstAnycastAddress;
    public nint FirstMulticastAddress;
    public nint FirstDnsServerAddress;
    public nint DnsSuffix;
    public nint Description;
    public nint FriendlyName;
    public fixed byte PhysicalAddress[8];
    public uint PhysicalAddressLength;
    public uint Flags;
    public uint Mtu;
    public uint IfType;
    public uint OperStatus;
}

[StructLayout(LayoutKind.Sequential)]
internal struct IpAdapterUnicastAddressHeader
{
    public uint Length;
    public uint Flags;
    public nint Next;
    public nint Sockaddr;
    public int SockaddrLength;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WintrustFileInfo
{
    public uint CbStruct;
    public char* FilePath;
    public nint FileHandle;
    public nint KnownSubject;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WintrustCatalogInfo
{
    public uint CbStruct;
    public uint CatalogVersion;
    public char* CatalogFilePath;
    public char* MemberTag;
    public char* MemberFilePath;
    public nint MemberFile;
    public byte* CalculatedFileHash;
    public uint CalculatedFileHashLength;
    public nint CatalogContext;
    public nint CatAdmin;
}

[StructLayout(LayoutKind.Explicit)]
internal unsafe struct WintrustUnion
{
    [FieldOffset(0)]
    public WintrustFileInfo* File;

    [FieldOffset(0)]
    public WintrustCatalogInfo* Catalog;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct CatalogInfo
{
    public uint CbStruct;
    public fixed char CatalogFile[260];
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WintrustData
{
    public uint CbStruct;
    public nint PolicyCallbackData;
    public nint SipClientData;
    public uint UiChoice;
    public uint RevocationChecks;
    public uint UnionChoice;
    public WintrustUnion Union;
    public uint StateAction;
    public nint WvtStateData;
    public char* UrlReference;
    public uint ProvFlags;
    public uint UiContext;
    public nint SignatureSettings;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DxgiAdapterDesc1
{
    public fixed char Description[128];
    public uint VendorId;
    public uint DeviceId;
    public uint SubSysId;
    public uint Revision;
    public nuint DedicatedVideoMemory;
    public nuint DedicatedSystemMemory;
    public nuint SharedSystemMemory;
    public uint LuidLowPart;
    public int LuidHighPart;
    public uint Flags;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NvmeHealthInfoLog
{
    public byte CriticalWarning;
    public byte CompositeTemperatureLow;
    public byte CompositeTemperatureHigh;
    public byte AvailableSpare;
    public byte AvailableSpareThreshold;
    public byte PercentageUsed;
    public fixed byte Reserved0[26];
    public fixed byte DataUnitRead[16];
    public fixed byte DataUnitWritten[16];
    public fixed byte HostReadCommands[16];
    public fixed byte HostWriteCommands[16];
    public fixed byte ControllerBusyTime[16];
    public fixed byte PowerCycles[16];
    public fixed byte PowerOnHours[16];
    public fixed byte UnsafeShutdowns[16];
    public fixed byte MediaErrors[16];
    public fixed byte ErrorInfoLogEntries[16];
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal unsafe struct ShFileInfo
{
    public nint Icon;
    public int IconIndex;
    public uint Attributes;
    public fixed char DisplayName[260];
    public fixed char TypeName[80];
}

[StructLayout(LayoutKind.Sequential)]
internal struct IconInfo
{
    public int IsIcon;
    public int XHotspot;
    public int YHotspot;
    public nint MaskBitmap;
    public nint ColorBitmap;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Bitmap
{
    public int Type;
    public int Width;
    public int Height;
    public int WidthBytes;
    public ushort Planes;
    public ushort BitsPixel;
    public nint Bits;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BitmapInfoHeader
{
    public uint Size;
    public int Width;
    public int Height;
    public ushort Planes;
    public ushort BitCount;
    public uint Compression;
    public uint SizeImage;
    public int XPelsPerMeter;
    public int YPelsPerMeter;
    public uint ClrUsed;
    public uint ClrImportant;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BitmapInfo
{
    public BitmapInfoHeader Header;
    public uint Color0;
}

[StructLayout(LayoutKind.Sequential)]
internal struct BitmapInfo1Bpp
{
    public BitmapInfoHeader Header;
    public uint Color0;
    public uint Color1;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3dkmtOpenAdapterFromLuid
{
    public uint LuidLowPart;
    public int LuidHighPart;
    public uint Adapter;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3dkmtQueryAdapterInfo
{
    public uint Adapter;
    public int Type;
    public nint PrivateDriverData;
    public uint PrivateDriverDataSize;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3dkmtAdapterPerfData
{
    public uint PhysicalAdapterIndex;
    public ulong MemoryFrequency;
    public ulong MaxMemoryFrequency;
    public ulong MaxMemoryFrequencyOC;
    public ulong MemoryBandwidth;
    public ulong PcieBandwidth;
    public uint FanRpm;
    public uint Power;
    public uint Temperature;
    public byte PowerStateOverride;
}

[StructLayout(LayoutKind.Sequential)]
internal struct D3dkmtNodePerfData
{
    public uint NodeOrdinal;
    public uint PhysicalAdapterIndex;
    public ulong Frequency;
    public ulong MaxFrequency;
    public ulong MaxFrequencyOC;
    public uint Voltage;
    public uint VoltageMax;
    public uint VoltageMaxOC;
    public ulong MaxTransitionLatency;
}
