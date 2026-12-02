using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.Operations;

/// <summary>
/// Builds validated, previewable pending operations. Nothing here touches a
/// disk — it only constructs the PendingOperation with severity, typed-confirm
/// requirements and human-readable consequences.
/// </summary>
public static class OperationBuilder
{
    public static PendingOperation Rescan() => new()
    {
        Kind = OperationKind.Rescan,
        Title = "Rescan storage devices",
        Description = "Ask Windows to re-enumerate all storage buses (DiskPart RESCAN). Safe, read-only.",
        DiskNumber = -1,
        Severity = OperationSeverity.Informational,
    };

    public static PendingOperation OnlineDisk(PhysicalDisk d) => DiskOp(d, OperationKind.OnlineDisk,
        $"Bring Disk {d.Number} online", $"Disk {d.Number} ({d.Model}) will be brought online and made accessible.");

    public static PendingOperation OfflineDisk(PhysicalDisk d) => DiskOp(d, OperationKind.OfflineDisk,
        $"Take Disk {d.Number} offline", $"Disk {d.Number} ({d.Model}) will be taken offline. Volumes become inaccessible until it is brought back online.");

    public static PendingOperation SetReadOnly(PhysicalDisk d, bool on) => DiskOp(d,
        on ? OperationKind.SetReadOnly : OperationKind.ClearReadOnly,
        on ? $"Set Disk {d.Number} read-only" : $"Clear read-only on Disk {d.Number}",
        on ? "Writes to the disk will be blocked." : "Writes to the disk will be allowed.");

    public static PendingOperation Clean(PhysicalDisk d, bool full) => DiskOp(d,
        full ? OperationKind.CleanAll : OperationKind.Clean,
        full ? $"CLEAN ALL Disk {d.Number} — zero every sector" : $"Clean Disk {d.Number}",
        SafetyPolicy.DescribeConsequences(new PendingOperation { Kind = full ? OperationKind.CleanAll : OperationKind.Clean, DiskNumber = d.Number }, d));

    public static PendingOperation Convert(PhysicalDisk d, bool toGpt) => DiskOp(d,
        toGpt ? OperationKind.ConvertGpt : OperationKind.ConvertMbr,
        toGpt ? $"Convert Disk {d.Number} to GPT" : $"Convert Disk {d.Number} to MBR",
        SafetyPolicy.DescribeConsequences(new PendingOperation { Kind = toGpt ? OperationKind.ConvertGpt : OperationKind.ConvertMbr, DiskNumber = d.Number }, d));

    public static PendingOperation DeletePartition(PhysicalDisk d, PartitionInfo p) => new()
    {
        Kind = OperationKind.DeletePartition,
        Title = $"Delete partition {p.Number} on Disk {d.Number}",
        Description = SafetyPolicy.DescribeConsequences(new PendingOperation { Kind = OperationKind.DeletePartition, DiskNumber = d.Number, PartitionNumber = p.Number }, d),
        DiskNumber = d.Number,
        PartitionNumber = p.Number,
        Severity = OperationSeverity.Destructive,
        RequiresTypedConfirmation = true,
    };

    public static PendingOperation Format(char letter, string fs, string label, bool quick) => new()
    {
        Kind = OperationKind.FormatVolume,
        Title = $"{(quick ? "Quick" : "Full")} format {letter}: as {fs}",
        Description = quick
            ? $"Volume {letter}: will be quick-formatted as {fs} with label “{label}”. File tables are reset; data is unrecoverable by normal means."
            : $"Volume {letter}: will be FULLY formatted as {fs} with label “{label}”. Every sector is rewritten — slow but thorough. All data destroyed.",
        DiskNumber = -1,
        Severity = OperationSeverity.Destructive,
        RequiresTypedConfirmation = true,
        Parameters = new() { ["letter"] = letter.ToString(), ["filesystem"] = fs, ["label"] = label, ["quick"] = quick ? "true" : "false" },
    };

    private static PendingOperation DiskOp(PhysicalDisk d, OperationKind kind, string title, string desc) => new()
    {
        Kind = kind,
        Title = title,
        Description = desc,
        DiskNumber = d.Number,
        Severity = SafetyPolicy.Classify(kind),
        RequiresTypedConfirmation = SafetyPolicy.RequiresTypedConfirmation(kind),
    };
}
