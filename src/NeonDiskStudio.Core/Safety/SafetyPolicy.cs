using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Core.Safety;

public static class SafetyPolicy
{
    public const string TypedConfirmationPhrase = "ERASE DISK";

    public static OperationSeverity Classify(OperationKind kind) => kind switch
    {
        OperationKind.CleanAll => OperationSeverity.Catastrophic,
        OperationKind.Clean => OperationSeverity.Catastrophic,
        OperationKind.FormatVolume => OperationSeverity.Destructive,
        OperationKind.DeletePartition => OperationSeverity.Destructive,
        OperationKind.DeleteAllPartitions => OperationSeverity.Destructive,
        OperationKind.ConvertMbr => OperationSeverity.Destructive,
        OperationKind.ConvertGpt => OperationSeverity.Destructive,
        OperationKind.ShrinkPartition => OperationSeverity.Destructive,
        OperationKind.ExtendPartition => OperationSeverity.Reversible,
        OperationKind.RemoveLetter => OperationSeverity.Reversible,
        _ => OperationSeverity.Reversible,
    };

    public static bool RequiresTypedConfirmation(OperationKind kind) => kind switch
    {
        OperationKind.Clean => true,
        OperationKind.CleanAll => true,
        OperationKind.FormatVolume => true,
        OperationKind.DeletePartition => true,
        OperationKind.DeleteAllPartitions => true,
        OperationKind.ConvertMbr => true,
        OperationKind.ConvertGpt => true,
        _ => false,
    };

    /// <summary>
    /// Validates that a destructive operation has an explicit target and is not
    /// accidentally aimed at the Windows system disk.
    /// </summary>
    public static (bool Allowed, string Reason) ValidateTarget(PhysicalDisk? disk, OperationKind kind, bool userAcknowledgedSystemDisk = false)
    {
        if (disk is null)
            return (false, "No disk selected. Destructive operations require an explicit disk selection.");

        if (IsDestructive(kind) && disk.Number < 0)
            return (false, "Invalid disk number. Refusing to proceed.");

        if (IsDestructive(kind) && disk.IsSystem && !userAcknowledgedSystemDisk)
            return (false, $"Disk {disk.Number} appears to be the Windows system disk. Ordinary destructive workflows are blocked for the system disk. If you truly intend this, you must use the advanced override and type the confirmation phrase.");

        return (true, "OK");
    }

    public static bool IsDestructive(OperationKind kind) =>
        Classify(kind) is OperationSeverity.Destructive or OperationSeverity.Catastrophic;

    public static string DescribeConsequences(PendingOperation op, PhysicalDisk? disk)
    {
        var target = disk is null
            ? $"Disk {op.DiskNumber}"
            : $"{disk.DisplayName} ({FormatBytes(disk.SizeBytes)}, {disk.BusType}, S/N {(string.IsNullOrWhiteSpace(disk.SerialNumber) ? "n/a" : disk.SerialNumber)})";

        return op.Kind switch
        {
            OperationKind.Clean => $"ALL partition tables and partitions on {target} will be removed. All data on this disk becomes inaccessible. This is equivalent to DiskPart CLEAN.",
            OperationKind.CleanAll => $"EVERY SECTOR of {target} will be zeroed (DiskPart CLEAN ALL). This takes a long time and is IRREVERSIBLE. All data is destroyed.",
            OperationKind.FormatVolume => $"The volume will be formatted with filesystem {op.Parameters.GetValueOrDefault("filesystem", "NTFS")} (quick={op.Parameters.GetValueOrDefault("quick", "true")}). All data on that volume is destroyed.",
            OperationKind.DeletePartition => $"Partition {op.PartitionNumber} on {target} will be deleted. Its data becomes inaccessible.",
            OperationKind.DeleteAllPartitions => $"ALL partitions on {target} will be deleted. All data on this disk becomes inaccessible.",
            OperationKind.ConvertMbr => $"{target} will be converted to MBR. On a used disk this requires the disk to be empty; data-bearing disks must be cleaned first.",
            OperationKind.ConvertGpt => $"{target} will be converted to GPT. On a used disk this requires the disk to be empty; data-bearing disks must be cleaned first.",
            _ => op.Description,
        };
    }

    public static string FormatBytes(ulong bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB", "PB"];
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return $"{v:0.##} {units[i]}";
    }
}
