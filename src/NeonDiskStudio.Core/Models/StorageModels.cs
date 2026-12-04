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

    /// <summary>OS device path (e.g. <c>/dev/sda1</c> on Linux); empty when not applicable.</summary>
    public string DevicePath { get; set; } = string.Empty;

    /// <summary>Where the filesystem is mounted (Linux). Windows uses <see cref="DriveLetter"/>.</summary>
    public string MountPoint { get; set; } = string.Empty;

    /// <summary>Filesystem capacity as reported by the OS; null when not mounted or not reported — never estimated.</summary>
    public ulong? VolumeSizeBytes { get; set; }

    /// <summary>Free filesystem space as reported by the OS; null when not mounted or not reported — never estimated.</summary>
    public ulong? VolumeFreeBytes { get; set; }

    public bool HasUsage => VolumeSizeBytes is > 0 && VolumeFreeBytes is not null;

    public ulong? VolumeUsedBytes =>
        HasUsage ? (VolumeSizeBytes!.Value > VolumeFreeBytes!.Value ? VolumeSizeBytes.Value - VolumeFreeBytes.Value : 0) : null;

    public double? VolumeUsedPercent => HasUsage ? VolumeUsedBytes!.Value * 100.0 / VolumeSizeBytes!.Value : null;

    public double SizeGB => SizeBytes / 1073741824.0;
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
    /// <summary>ATA attribute 198 (offline uncorrectable sectors).</summary>
    public ulong? UncorrectableSectors { get; set; }
    /// <summary>NVMe media and data-integrity errors.</summary>
    public ulong? MediaErrors { get; set; }
    /// <summary>NVMe critical-warning bit field (0 = none); null when the device is not NVMe.</summary>
    public int? CriticalWarning { get; set; }
    /// <summary>Percentage of rated endurance used (0 = new, 100 = rated life reached).</summary>
    public int? WearLevelPercent { get; set; }
    public bool? FailurePredicted { get; set; }
    /// <summary>SMART attributes the device reports at/below their failure threshold right now.</summary>
    public List<string> FailingAttributes { get; set; } = new();
    /// <summary>
    /// True when the health query itself failed (tool missing, no permission, timeout) —
    /// as opposed to a device that simply reports nothing. Never a health verdict.
    /// </summary>
    public bool ReadFailed { get; set; }
    /// <summary>Where the readings came from, e.g. “smartctl 7.4”.</summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>Reasons behind a Warning/Critical status, filled by <c>HealthAssessor</c>.</summary>
    public List<string> Findings { get; set; } = new();
    public string RawSource { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
}

public sealed class PhysicalDisk
{
    public int Number { get; set; }
    /// <summary>OS device path: <c>\\.\PHYSICALDRIVE1</c> on Windows, <c>/dev/sda</c> on Linux.</summary>
    public string DevicePath { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    /// <summary>OS identity of the disk (Get-Disk UniqueId on Windows, WWN on Linux); empty when not reported.</summary>
    public string UniqueId { get; set; } = string.Empty;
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
    /// <summary>OS-reported operational state (e.g. “Online”, “running”); empty when not reported.</summary>
    public string OperationalStatus { get; set; } = string.Empty;

    /// <summary>
    /// Stable identity for matching the same physical disk across scans (disk numbers
    /// can change on hot-plug; on Linux they are just list positions).
    /// </summary>
    public string IdentityKey =>
        UniqueId.Length > 0 ? "id:" + UniqueId
        : SerialNumber.Length > 0 ? $"sn:{SerialNumber}|{SizeBytes}"
        : $"dev:{DevicePath}|{Model}|{SizeBytes}";

    /// <summary>True only when the OS reports rotational media (HDD).</summary>
    public bool IsRotational => MediaType.Equals("HDD", StringComparison.OrdinalIgnoreCase);

    public double UsedPercent => SizeBytes == 0 ? 0 : AllocatedBytes * 100.0 / SizeBytes;
    public double SizeGB => SizeBytes / 1073741824.0;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(FriendlyName) ? $"Disk {Number}" : $"Disk {Number} · {FriendlyName}";
}
