namespace NeonDiskStudio.Core.Models;

public enum PartitionStyle
{
    Unknown,
    MBR,
    GPT,
    RAW
}

public enum BusType
{
    Unknown,
    NVMe,
    SATA,
    USB,
    SAS,
    IDE,
    SD,
    Virtual,
    Fibre,
    RAID
}

public enum HealthStatus
{
    Unknown,
    Healthy,
    Warning,
    Critical,
    Unsupported
}

public sealed class PartitionInfo
{
    public int Number { get; set; }
    public string Type { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public char? DriveLetter { get; set; }
    public ulong SizeBytes { get; set; }
    public ulong OffsetBytes { get; set; }
    public bool IsActive { get; set; }
    public bool IsBoot { get; set; }
    public bool IsSystem { get; set; }
    public bool IsHidden { get; set; }
    public Guid? GptType { get; set; }
    public string GptName { get; set; } = string.Empty;
    public bool IsReadOnly { get; set; }

    public double SizeGB => SizeBytes / 1073741824.0;
}

public sealed class VolumeInfo
{
    public string UniqueId { get; set; } = string.Empty;
    public char? DriveLetter { get; set; }
    public string Label { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public ulong SizeBytes { get; set; }
    public ulong FreeBytes { get; set; }
    public ulong UsedBytes => SizeBytes > FreeBytes ? SizeBytes - FreeBytes : 0;
    public double UsedPercent => SizeBytes == 0 ? 0 : UsedBytes * 100.0 / SizeBytes;
    public int? DiskNumber { get; set; }
    public int? PartitionNumber { get; set; }
    public bool IsMounted => DriveLetter.HasValue;
    public string Health { get; set; } = string.Empty;
}

public sealed class SmartData
{
    public bool IsSupported { get; set; }
    public HealthStatus Status { get; set; } = HealthStatus.Unknown;
    public int? TemperatureCelsius { get; set; }
    public ulong? PowerOnHours { get; set; }
    public ulong? PowerCycleCount { get; set; }
    public ulong? ReallocatedSectors { get; set; }
    public ulong? PendingSectors { get; set; }
    public int? WearLevelPercent { get; set; }
    public int? SsdLifeRemainingPercent { get; set; }
    public bool? FailurePredicted { get; set; }
    public string RawSource { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

public sealed class PhysicalDisk
{
    public int Number { get; set; }
    public string FriendlyName { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Manufacturer { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string FirmwareVersion { get; set; } = string.Empty;
    public ulong SizeBytes { get; set; }
    public ulong AllocatedBytes { get; set; }
    public ulong UnallocatedBytes => SizeBytes > AllocatedBytes ? SizeBytes - AllocatedBytes : 0;
    public int PartitionCount => Partitions.Count;
    public PartitionStyle PartitionStyle { get; set; } = PartitionStyle.Unknown;
    public BusType BusType { get; set; } = BusType.Unknown;
    public string MediaType { get; set; } = string.Empty; // HDD, SSD, SCM, Unspecified
    public bool IsOnline { get; set; }
    public bool IsReadOnly { get; set; }
    public bool IsSystem { get; set; }
    public bool IsBoot { get; set; }
    public bool IsRemovable { get; set; }
    public bool IsClustered { get; set; }
    public int SectorSize { get; set; } = 512;
    public int PhysicalSectorSize { get; set; } = 512;
    public List<PartitionInfo> Partitions { get; set; } = new();
    public SmartData Smart { get; set; } = new();
    public string HealthStatus { get; set; } = string.Empty;

    public double UsedPercent => SizeBytes == 0 ? 0 : AllocatedBytes * 100.0 / SizeBytes;
    public double SizeGB => SizeBytes / 1073741824.0;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(FriendlyName) ? $"Disk {Number}" : $"Disk {Number} · {FriendlyName}";
}
