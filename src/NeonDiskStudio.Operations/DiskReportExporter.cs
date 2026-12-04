using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NeonDiskStudio.Core.Formatting;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.Operations;

public static class DiskReportExporter
{
    /// <summary>Report formats offered by the GUI and the CLI.</summary>
    public static readonly IReadOnlyList<string> Formats = ["txt", "csv", "json"];

    public static string Export(IReadOnlyList<PhysicalDisk> disks, string format) => format.ToLowerInvariant() switch
    {
        "txt" => ToTxt(disks),
        "csv" => ToCsv(disks),
        "json" => ToJson(disks),
        _ => throw new ArgumentException($"Unknown report format “{format}”. Use one of: {string.Join(", ", Formats)}.", nameof(format)),
    };

    /// <summary>“120 GB of 466 GB used (26 %)”, or empty when the OS did not report usage.</summary>
    public static string DescribeUsage(PartitionInfo p) =>
        p.HasUsage
            ? $"{SafetyPolicy.FormatBytes(p.VolumeUsedBytes!.Value)} of {SafetyPolicy.FormatBytes(p.VolumeSizeBytes!.Value)} used ({p.VolumeUsedPercent:0} %)"
            : "";

    /// <summary>Drive letter (Windows) or mount point (Linux), else “--”.</summary>
    public static string Location(PartitionInfo p) =>
        p.DriveLetter is { } l ? l + ":" : p.MountPoint.Length > 0 ? p.MountPoint : "--";

    public static string ToTxt(IReadOnlyList<PhysicalDisk> disks)
    {
        var sb = new StringBuilder();
        sb.AppendLine("NEON DISK STUDIO — Disk report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('=', 64));
        foreach (var d in disks)
        {
            sb.AppendLine($"Disk {d.Number}: {d.FriendlyName}");
            if (d.DevicePath.Length > 0) sb.AppendLine($"  Device:       {d.DevicePath}");
            sb.AppendLine($"  Model:        {d.Model}");
            sb.AppendLine($"  Manufacturer: {d.Manufacturer}");
            sb.AppendLine($"  Serial:       {(string.IsNullOrWhiteSpace(d.SerialNumber) ? "n/a" : d.SerialNumber)}");
            sb.AppendLine($"  Firmware:     {d.FirmwareVersion}");
            sb.AppendLine($"  Size:         {SafetyPolicy.FormatBytes(d.SizeBytes)} ({d.SizeBytes} bytes)");
            sb.AppendLine($"  Allocated:    {SafetyPolicy.FormatBytes(d.AllocatedBytes)}");
            sb.AppendLine($"  Unallocated:  {SafetyPolicy.FormatBytes(d.UnallocatedBytes)}");
            sb.AppendLine($"  Sectors:      {d.SectorSize} B logical / {d.PhysicalSectorSize} B physical");
            sb.AppendLine($"  Style:        {d.PartitionStyle}   Bus: {d.BusType}   Media: {(d.MediaType.Length > 0 ? d.MediaType : "n/a")}");
            sb.AppendLine($"  Status:       {(d.IsOnline ? "Online" : "Offline")}   Read-only: {(d.IsReadOnly ? "yes" : "no")}   System: {(d.IsSystem ? "yes" : "no")}   Boot: {(d.IsBoot ? "yes" : "no")}");
            sb.AppendLine($"  Partitions ({d.Partitions.Count}):");
            foreach (var p in d.Partitions)
            {
                var usage = DescribeUsage(p);
                sb.AppendLine($"    #{p.Number} {p.FileSystem,-6} {Location(p),-4} {SafetyPolicy.FormatBytes(p.SizeBytes),12}  {p.Label}" +
                              (usage.Length > 0 ? $"  [{usage}]" : ""));
            }
            var s = d.Smart;
            if (s.Status is HealthStatus.Healthy or HealthStatus.Warning or HealthStatus.Critical)
            {
                sb.AppendLine($"  Health: {s.Status}  Temp: {(s.TemperatureCelsius?.ToString() ?? "n/a")} °C  " +
                              $"POH: {(s.PowerOnHours?.ToString() ?? "n/a")}  Wear: {(s.WearLevelPercent?.ToString() ?? "n/a")} %");
                foreach (var f in s.Findings) sb.AppendLine($"    ! {f}");
            }
            else if (s.Status == HealthStatus.Unknown)
                sb.AppendLine("  Health: not queried (open the Health page or run `nds health`).");
            else
                sb.AppendLine("  Health: not reported by this device.");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string ToCsv(IReadOnlyList<PhysicalDisk> disks)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Level,Disk,Partition,Model,Serial,SizeBytes,FileSystem,Letter,Label,Bus,Style,Online,ReadOnly,MountPoint,VolumeSizeBytes,VolumeFreeBytes,Health");
        foreach (var d in disks)
        {
            sb.AppendLine($"disk,{d.Number},,{Csv.Field(d.Model)},{Csv.Field(d.SerialNumber)},{d.SizeBytes},,,,{d.BusType},{d.PartitionStyle},{d.IsOnline},{d.IsReadOnly},,,,{d.Smart.Status}");
            foreach (var p in d.Partitions)
                sb.AppendLine($"partition,{d.Number},{p.Number},,,{p.SizeBytes},{Csv.Field(p.FileSystem)},{p.DriveLetter},{Csv.Field(p.Label)},,,,," +
                              $"{Csv.Field(p.MountPoint)},{p.VolumeSizeBytes},{p.VolumeFreeBytes},");
        }
        return sb.ToString();
    }

    // Relaxed escaping keeps non-ASCII labels readable (the report is never embedded in HTML).
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Machine-readable report (schemaVersion 1). Values the OS did not report are
    /// <c>null</c>, never estimated. Field names are stable for scripting.
    /// </summary>
    public static string ToJson(IReadOnlyList<PhysicalDisk> disks)
    {
        var report = new
        {
            schemaVersion = 1,
            generator = "Neon Disk Studio",
            generatedAt = DateTimeOffset.Now,
            disks = disks.Select(d => new
            {
                number = d.Number,
                devicePath = d.DevicePath,
                friendlyName = d.FriendlyName,
                model = d.Model,
                manufacturer = d.Manufacturer,
                serialNumber = d.SerialNumber,
                firmwareVersion = d.FirmwareVersion,
                sizeBytes = d.SizeBytes,
                allocatedBytes = d.AllocatedBytes,
                unallocatedBytes = d.UnallocatedBytes,
                partitionStyle = d.PartitionStyle.ToString(),
                busType = d.BusType.ToString(),
                mediaType = d.MediaType,
                operationalStatus = d.OperationalStatus,
                isOnline = d.IsOnline,
                isReadOnly = d.IsReadOnly,
                isSystem = d.IsSystem,
                isBoot = d.IsBoot,
                isRemovable = d.IsRemovable,
                logicalSectorSize = d.SectorSize,
                physicalSectorSize = d.PhysicalSectorSize,
                partitions = d.Partitions.Select(p => new
                {
                    number = p.Number,
                    type = p.Type,
                    fileSystem = p.FileSystem,
                    label = p.Label,
                    driveLetter = p.DriveLetter?.ToString(),
                    mountPoint = p.MountPoint,
                    devicePath = p.DevicePath,
                    sizeBytes = p.SizeBytes,
                    offsetBytes = p.OffsetBytes,
                    volumeSizeBytes = p.VolumeSizeBytes,
                    volumeFreeBytes = p.VolumeFreeBytes,
                    volumeUsedBytes = p.VolumeUsedBytes,
                    isActive = p.IsActive,
                    isBoot = p.IsBoot,
                    isSystem = p.IsSystem,
                    isHidden = p.IsHidden,
                }),
                health = new
                {
                    status = d.Smart.Status.ToString(),
                    source = d.Smart.Source,
                    failurePredicted = d.Smart.FailurePredicted,
                    temperatureCelsius = d.Smart.TemperatureCelsius,
                    powerOnHours = d.Smart.PowerOnHours,
                    powerCycleCount = d.Smart.PowerCycleCount,
                    wearLevelPercent = d.Smart.WearLevelPercent,
                    reallocatedSectors = d.Smart.ReallocatedSectors,
                    pendingSectors = d.Smart.PendingSectors,
                    uncorrectableSectors = d.Smart.UncorrectableSectors,
                    mediaErrors = d.Smart.MediaErrors,
                    findings = d.Smart.Findings,
                    note = d.Smart.Note,
                },
            }),
        };
        return JsonSerializer.Serialize(report, JsonOptions);
    }
}
