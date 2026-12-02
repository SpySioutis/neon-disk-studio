namespace NeonDiskStudio.Core.Models;

public enum OperationKind
{
    None,
    Rescan,
    OnlineDisk,
    OfflineDisk,
    SetReadOnly,
    ClearReadOnly,
    Clean,
    CleanAll,
    ConvertMbr,
    ConvertGpt,
    InitializeDisk,
    CreatePartition,
    DeletePartition,
    DeleteAllPartitions,
    ExtendPartition,
    ShrinkPartition,
    SetActivePartition,
    AssignLetter,
    RemoveLetter,
    FormatVolume,
    ChangeLabel,
    SetVolumeAttributes
}

public enum OperationSeverity
{
    Informational,
    Reversible,
    Destructive,
    Catastrophic
}

public sealed class PendingOperation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public OperationKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int DiskNumber { get; set; } = -1;
    public int? PartitionNumber { get; set; }
    public string? VolumeId { get; set; }
    public OperationSeverity Severity { get; set; } = OperationSeverity.Reversible;
    public bool RequiresTypedConfirmation { get; set; }
    public Dictionary<string, string> Parameters { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class OperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string StandardOutput { get; set; } = string.Empty;
    public string StandardError { get; set; } = string.Empty;
    public int ExitCode { get; set; }
    public TimeSpan Duration { get; set; }
    public PendingOperation? Operation { get; set; }

    public static OperationResult Ok(string message, PendingOperation? op = null) =>
        new() { Success = true, Message = message, Operation = op };

    public static OperationResult Fail(string message, string stdErr = "", int exitCode = -1, PendingOperation? op = null) =>
        new() { Success = false, Message = message, StandardError = stdErr, ExitCode = exitCode, Operation = op };
}

public sealed class ActivityEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Category { get; set; } = "info";
    public string Message { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public bool Success { get; set; } = true;
}
