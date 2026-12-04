using System.Text.RegularExpressions;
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
        // Writes a fresh partition table over LBA 0–33 and the disk's end: a disk can
        // look RAW to Windows (Linux filesystem/LVM, damaged table) and still hold data.
        OperationKind.InitializeDisk => OperationSeverity.Destructive,
        OperationKind.ExtendPartition => OperationSeverity.Reversible,
        OperationKind.RemoveLetter => OperationSeverity.Reversible,
        _ => OperationSeverity.Reversible,
    };

    /// <summary>
    /// Every destructive or catastrophic kind (including shrink) needs the typed
    /// phrase. Kept derived from <see cref="Classify"/> so the two can never drift.
    /// </summary>
    public static bool RequiresTypedConfirmation(OperationKind kind) => IsDestructive(kind);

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

        if (IsDestructive(kind) && (disk.IsSystem || disk.IsBoot) && !userAcknowledgedSystemDisk)
            return (false, $"Disk {disk.Number} appears to be the Windows system/boot disk. Destructive actions on it are blocked unless you explicitly acknowledge that in the confirm dialog.");

        return (true, "OK");
    }

    // ---------- Parameter validation ----------
    //
    // Operation parameters are interpolated into PowerShell / DiskPart scripts,
    // so every value must match a strict whitelist before execution. This is
    // the single gate the engine relies on; never bypass it.

    public static readonly IReadOnlyList<string> SupportedFileSystems = ["FAT32", "exFAT", "NTFS", "ReFS"];

    /// <summary>Windows' built-in formatter refuses FAT32 volumes larger than 32 GB.</summary>
    public const ulong Fat32MaxFormatBytes = 32UL * 1024 * 1024 * 1024;

    /// <summary>Bytes in a size literal like <c>500MB</c> or <c>1.5TB</c> (PowerShell semantics: 1KB = 1024).</summary>
    public static bool TryParseSizeBytes(string? size, out ulong bytes)
    {
        bytes = 0;
        if (!IsValidSizeText(size)) return false;
        var unit = char.ToUpperInvariant(size![^2]) switch { 'K' => 1UL << 10, 'M' => 1UL << 20, 'G' => 1UL << 30, _ => 1UL << 40 };
        if (!decimal.TryParse(size[..^2], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var number))
            return false;
        var total = number * unit;
        if (total > ulong.MaxValue) return false;
        bytes = (ulong)total;
        return true;
    }

    // ASCII only: \d would accept other Unicode digits, and IgnoreCase would let the
    // Kelvin sign (U+212A) pass as “K”.
    private static readonly Regex SizeRegex = new(@"^[0-9]{1,9}(\.[0-9]{1,3})?[KkMmGgTt][Bb]\z", RegexOptions.CultureInvariant);
    private static readonly Regex DigitsRegex = new(@"^[0-9]{1,20}\z", RegexOptions.CultureInvariant);
    private static readonly Regex VolumeIdRegex = new(@"^\\\\\?\\Volume\{[0-9A-Fa-f-]{36}\}\\\z", RegexOptions.CultureInvariant);

    /// <summary>A PowerShell size literal such as <c>500MB</c>, <c>50GB</c> or <c>1.5TB</c>.</summary>
    public static bool IsValidSizeText(string? size) =>
        size is not null && SizeRegex.IsMatch(size);

    /// <summary>A single ASCII drive letter A–Z (either case). Checked on the raw character:
    /// upper-casing first would let e.g. “ſ” (U+017F) pass as “S”.</summary>
    public static bool IsValidDriveLetter(string? letter) =>
        letter is { Length: 1 } && letter[0] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z');

    public static bool IsValidFileSystem(string? fs) =>
        fs is not null && SupportedFileSystems.Contains(fs, StringComparer.OrdinalIgnoreCase);

    /// <summary>Volume labels: at most 32 chars, no control characters.</summary>
    public static bool IsValidLabel(string? label) =>
        label is not null && label.Length <= 32 && !label.Any(char.IsControl);

    /// <summary>
    /// Checks every parameter the engine will interpolate into a script. Returns
    /// a human-readable reason on failure. Unknown keys are ignored.
    /// </summary>
    public static (bool Valid, string Reason) ValidateParameters(PendingOperation op)
    {
        var p = op.Parameters;

        bool needsDisk = op.Kind is not (OperationKind.Rescan or OperationKind.FormatVolume or OperationKind.ChangeLabel);
        if (needsDisk && op.DiskNumber < 0)
            return (false, "Invalid or missing disk number.");

        bool needsPartition = op.Kind is OperationKind.DeletePartition or OperationKind.SetActivePartition
            or OperationKind.AssignLetter;
        if (needsPartition && op.PartitionNumber is not > 0)
            return (false, "Invalid or missing partition number.");

        if (p.TryGetValue("letter", out var letter) && !string.IsNullOrEmpty(letter) && !IsValidDriveLetter(letter))
            return (false, $"Invalid drive letter “{letter}”. Use a single letter A–Z.");
        if (p.TryGetValue("size", out var size) && !string.IsNullOrEmpty(size) && !IsValidSizeText(size))
            return (false, $"Invalid size “{size}”. Use a number with a unit, e.g. 500MB, 50GB, 1.5TB.");
        if (p.TryGetValue("filesystem", out var fs) && !IsValidFileSystem(fs))
            return (false, $"Unsupported filesystem “{fs}”. Supported: {string.Join(", ", SupportedFileSystems)}.");
        if (p.TryGetValue("label", out var label) && !IsValidLabel(label))
            return (false, "Invalid volume label (max 32 characters, no control characters).");
        if (p.TryGetValue("style", out var style) && style is not ("GPT" or "MBR"))
            return (false, $"Invalid partition style “{style}”. Use GPT or MBR.");
        if (p.TryGetValue("quick", out var quick) && quick is not ("true" or "false"))
            return (false, "Invalid quick-format flag.");
        if (!string.IsNullOrEmpty(op.VolumeId) && !VolumeIdRegex.IsMatch(op.VolumeId))
            return (false, "Invalid volume id.");
        if (p.TryGetValue(ExpectedDiskSizeKey, out var expectSize) && !DigitsRegex.IsMatch(expectSize))
            return (false, "Invalid recorded disk size.");
        if (p.TryGetValue(ExpectedDiskIdKey, out var expectId) && (expectId.Length > 512 || expectId.Any(char.IsControl)))
            return (false, "Invalid recorded disk id.");

        switch (op.Kind)
        {
            case OperationKind.ShrinkPartition when !IsValidSizeText(p.GetValueOrDefault("size")):
                return (false, "Shrink requires a new size, e.g. 50GB.");
            case OperationKind.AssignLetter when !IsValidDriveLetter(p.GetValueOrDefault("letter")):
                return (false, "Assign letter requires a drive letter A–Z.");
            case OperationKind.ExtendPartition or OperationKind.ShrinkPartition or OperationKind.RemoveLetter
                when op.PartitionNumber is not > 0 && string.IsNullOrEmpty(p.GetValueOrDefault("letter")):
                return (false, "A partition number or drive letter is required.");
            case OperationKind.FormatVolume or OperationKind.ChangeLabel
                when string.IsNullOrEmpty(p.GetValueOrDefault("letter")) && string.IsNullOrEmpty(op.VolumeId):
                return (false, "A drive letter or volume id is required.");
        }

        return (true, "OK");
    }

    // ---------- Target identity ----------
    //
    // Disk numbers and drive letters are reassigned when devices come and go. The
    // identity of the disk the user confirmed is recorded at preview time; the
    // view model re-checks it before executing and the plan re-checks it again
    // in PowerShell right before the first change (see OperationPlanner).

    public const string ExpectedDiskSizeKey = "expectDiskSize";
    public const string ExpectedDiskIdKey = "expectDiskId";

    /// <summary>Records the identity (exact size, OS unique id) of the disk the user is shown.</summary>
    public static void RecordTargetIdentity(PendingOperation op, PhysicalDisk disk)
    {
        op.Parameters[ExpectedDiskSizeKey] = disk.SizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (disk.UniqueId.Length > 0) op.Parameters[ExpectedDiskIdKey] = disk.UniqueId;
        else op.Parameters.Remove(ExpectedDiskIdKey);
    }

    /// <summary>True when no identity was recorded, or <paramref name="disk"/> still matches it.</summary>
    public static bool TargetIdentityMatches(PendingOperation op, PhysicalDisk? disk)
    {
        if (!op.Parameters.TryGetValue(ExpectedDiskSizeKey, out var size)) return true;
        if (disk is null || disk.SizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture) != size) return false;
        return !op.Parameters.TryGetValue(ExpectedDiskIdKey, out var id) || disk.UniqueId == id;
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
            OperationKind.FormatVolume =>
                $"Volume {(op.Parameters.TryGetValue("letter", out var letter) && letter.Length > 0 ? letter + ":" : op.VolumeId)} on {target} will be " +
                $"{(op.Parameters.GetValueOrDefault("quick", "true") == "true" ? "quick-formatted" : "FULLY formatted (every sector rewritten — slow)")} " +
                $"as {op.Parameters.GetValueOrDefault("filesystem", "NTFS")} with label “{op.Parameters.GetValueOrDefault("label", "Volume")}”. " +
                "All data on that volume is destroyed. Close every app and file using it first.",
            OperationKind.ShrinkPartition =>
                $"Partition {(op.PartitionNumber is > 0 ? op.PartitionNumber.ToString() : op.Parameters.GetValueOrDefault("letter", "?") + ":")} on {target} " +
                $"will shrink to {op.Parameters.GetValueOrDefault("size", "?")}. Data is kept, but Windows refuses if unmovable files sit beyond the new end — back up first.",
            OperationKind.DeletePartition => $"Partition {op.PartitionNumber} on {target} will be deleted. Its data becomes inaccessible.",
            OperationKind.DeleteAllPartitions => $"ALL partitions on {target} will be deleted. All data on this disk becomes inaccessible.",
            OperationKind.ConvertMbr => $"{target} will be converted to MBR. On a used disk this requires the disk to be empty; data-bearing disks must be cleaned first.",
            OperationKind.ConvertGpt => $"{target} will be converted to GPT. On a used disk this requires the disk to be empty; data-bearing disks must be cleaned first.",
            OperationKind.InitializeDisk =>
                $"{target} will be initialized with a new {op.Parameters.GetValueOrDefault("style", "GPT")} partition table, overwriting the start and end of the disk. " +
                "Windows shows a disk as uninitialized (RAW) also when it holds data it cannot read — e.g. a Linux filesystem or a damaged partition table. That data becomes inaccessible.",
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
