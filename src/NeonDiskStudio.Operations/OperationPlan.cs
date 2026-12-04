using System.Text;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.Operations;

public enum ScriptTool { DiskPart, PowerShell }

/// <summary>How the engine decides whether a step succeeded.</summary>
public enum StepCheck
{
    /// <summary>Exit code 0 (PowerShell steps run with ErrorActionPreference=Stop, so any error or <c>throw</c> is non-zero).</summary>
    ExitCode,

    /// <summary>Exit code 0, no DiskPart error marker, and an English success marker
    /// (see <see cref="DiskOperationEngine.DiskPartSucceeded(Storage.Windows.ProcessRunResult)"/>).</summary>
    DiskPartOutput,

    /// <summary>
    /// Exit code 0 and no DiskPart error marker. Used when the next step is a
    /// PowerShell post-condition check: DiskPart prose is localized, so the
    /// positive confirmation comes from the locale-independent re-query instead
    /// of from English words like “succeeded”.
    /// </summary>
    DiskPartNoErrors,
}

/// <summary>One script the engine runs, exactly as shown in the preview.</summary>
/// <param name="Script">The full script file content (PowerShell steps include their preamble).</param>
/// <param name="SuccessMarker">For <see cref="StepCheck.DiskPartOutput"/>: a required marker instead of “succeed/success”.</param>
public sealed record OperationStep(
    ScriptTool Tool,
    string Purpose,
    string Script,
    TimeSpan Timeout,
    StepCheck Check,
    string FailureMessage,
    string? SuccessMarker = null);

/// <summary>The exact, ordered scripts an operation runs. Built by <see cref="OperationPlanner"/>.</summary>
public sealed record OperationPlan(PendingOperation Operation, IReadOnlyList<OperationStep> Steps, string SuccessMessage)
{
    /// <summary>Human-readable script listing, identical to what the engine executes.</summary>
    public string Render()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < Steps.Count; i++)
        {
            var step = Steps[i];
            if (i > 0) sb.AppendLine();
            var tool = step.Tool == ScriptTool.DiskPart ? "DiskPart script (diskpart /s)" : "PowerShell script";
            // DiskPart has no comment syntax; REM is accepted in scripts but keep the header outside both languages.
            sb.AppendLine($"── Step {i + 1} of {Steps.Count}: {step.Purpose} — {tool}");
            sb.AppendLine(step.Script.TrimEnd());
        }
        return sb.ToString();
    }
}

/// <summary>
/// Builds the plan for a <see cref="PendingOperation"/>. Platform-neutral and
/// side-effect free, so the same plan can be previewed anywhere (GUI, CLI,
/// tests) and executed by <see cref="DiskOperationEngine"/> on Windows.
/// Every value interpolated into a script has passed
/// <see cref="SafetyPolicy.ValidateParameters"/>; free text goes through
/// <see cref="PsQuote"/>.
/// </summary>
public static class OperationPlanner
{
    /// <summary>
    /// First lines of every PowerShell step: stop on any error (so failures give a
    /// non-zero exit code) and emit UTF-8, because Windows PowerShell 5.1 writes
    /// redirected output in the OEM code page and would garble non-ASCII text.
    /// </summary>
    public const string PowerShellPreamble =
        "$ErrorActionPreference = 'Stop'\n$ProgressPreference = 'SilentlyContinue'\n" +
        "[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)";

    /// <summary>
    /// For steps whose real work runs inside Windows' storage service (wiping every
    /// sector, full format, resize): killing the script would not stop that work,
    /// so a deadline would only misreport an operation that is still running.
    /// </summary>
    public static readonly TimeSpan NoTimeLimit = Timeout.InfiniteTimeSpan;

    /// <summary>Refreshes the storage provider's cache before a post-condition check.</summary>
    private const string Refresh = "Update-HostStorageCache -ErrorAction SilentlyContinue\n";

    private static readonly TimeSpan DefaultPowerShellTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DefaultDiskPartTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Quotes a value as a PowerShell single-quoted literal. PowerShell treats
    /// the typographic quotes ‘ ’ ‚ ‛ as single quotes too, so all of them are
    /// doubled — otherwise a label like <c>Bob’s</c> could terminate the string.
    /// </summary>
    public static string PsQuote(string value)
    {
        var sb = new StringBuilder(value.Length + 2).Append('\'');
        foreach (var c in value)
        {
            if (c is '\'' or '\u2018' or '\u2019' or '\u201A' or '\u201B') sb.Append(c);
            sb.Append(c);
        }
        return sb.Append('\'').ToString();
    }

    private static OperationStep Ps(string purpose, string body, string failure, TimeSpan? timeout = null) =>
        new(ScriptTool.PowerShell, purpose, PowerShellPreamble + "\n" + body.TrimEnd() + "\n",
            timeout ?? DefaultPowerShellTimeout, StepCheck.ExitCode, failure);

    private static OperationStep DiskPart(string purpose, string body, string failure, TimeSpan? timeout = null,
        string? marker = null, StepCheck check = StepCheck.DiskPartOutput) =>
        new(ScriptTool.DiskPart, purpose, body.TrimEnd() + "\n", timeout ?? DefaultDiskPartTimeout, check, failure, marker);

    /// <summary>Builds the plan, or returns false with the reason the operation is refused.</summary>
    public static bool TryBuild(PendingOperation op, out OperationPlan? plan, out string error)
    {
        plan = null;
        var (valid, reason) = SafetyPolicy.ValidateParameters(op);
        if (!valid)
        {
            error = reason;
            return false;
        }

        var steps = new List<OperationStep>();
        string success;
        var n = op.DiskNumber;
        var p = op.Parameters;

        switch (op.Kind)
        {
            case OperationKind.Rescan:
                // RESCAN prints "finished scanning" rather than a success word: exit code only.
                steps.Add(DiskPart("Re-enumerate storage buses", "rescan", "Rescan failed.",
                    TimeSpan.FromMinutes(2), check: StepCheck.ExitCode));
                success = "Storage rescan completed.";
                break;

            case OperationKind.OnlineDisk:
            case OperationKind.OfflineDisk:
            {
                var offline = op.Kind == OperationKind.OfflineDisk;
                steps.Add(SetDiskFlag(n, "IsOffline", offline,
                    offline ? $"Failed to take Disk {n} offline." : $"Failed to bring Disk {n} online."));
                success = offline ? $"Disk {n} is now offline." : $"Disk {n} is now online.";
                break;
            }

            case OperationKind.SetReadOnly:
            case OperationKind.ClearReadOnly:
            {
                var on = op.Kind == OperationKind.SetReadOnly;
                steps.Add(SetDiskFlag(n, "IsReadOnly", on, $"Failed to change read-only flag on Disk {n}."));
                success = on ? $"Disk {n} is now read-only." : $"Read-only flag cleared on Disk {n}.";
                break;
            }

            case OperationKind.Clean:
            case OperationKind.CleanAll:
            {
                var full = op.Kind == OperationKind.CleanAll;
                var verb = full ? "clean all" : "clean";
                steps.Add(DiskPart(full ? $"Zero every sector of Disk {n}" : $"Remove all partitions from Disk {n}",
                    $"select disk {n}\n{verb}", $"DiskPart {verb} on Disk {n} failed.",
                    full ? NoTimeLimit : TimeSpan.FromMinutes(10), check: StepCheck.DiskPartNoErrors));
                // Get-Disk (not just an empty Get-Partition) so a vanished disk is a failure.
                steps.Add(Ps("Verify: the disk is now uninitialized with no partitions",
                    Refresh +
                    $"$s = \"$((Get-Disk -Number {n}).PartitionStyle)\"\n" +
                    "if ($s -ne 'RAW' -and $s -ne '0') { throw \"Post-check failed: partition style is still $s after clean.\" }\n" +
                    $"if (@(Get-Partition -DiskNumber {n} -ErrorAction SilentlyContinue).Count -ne 0) {{ throw 'Post-check failed: partitions still present after clean.' }}",
                    $"DiskPart reported success but Disk {n} still has a partition table."));
                success = full
                    ? $"Disk {n}: every sector zeroed (CLEAN ALL). All data destroyed."
                    : $"Disk {n} cleaned. Partition table removed.";
                break;
            }

            case OperationKind.ConvertGpt:
            case OperationKind.ConvertMbr:
            {
                var style = op.Kind == OperationKind.ConvertGpt ? "GPT" : "MBR";
                steps.Add(DiskPart($"Convert Disk {n} to {style}", $"select disk {n}\nconvert {style.ToLowerInvariant()}",
                    $"Convert to {style} failed on Disk {n}. The disk must usually be empty (clean) first.", TimeSpan.FromMinutes(10),
                    check: StepCheck.DiskPartNoErrors));
                steps.Add(Ps($"Verify: partition style is {style}", Refresh + StyleCheck(n, style),
                    $"DiskPart reported success but Disk {n} is not {style}."));
                success = $"Disk {n} converted to {style}.";
                break;
            }

            case OperationKind.InitializeDisk:
            {
                var style = p.GetValueOrDefault("style", "GPT");
                steps.Add(Ps($"Initialize Disk {n} as {style} and verify",
                    $"Initialize-Disk -Number {n} -PartitionStyle {style} -PassThru | Out-Null\n" + Refresh + StyleCheck(n, style),
                    $"Initialize Disk {n} as {style} failed."));
                success = $"Disk {n} initialized as {style}.";
                break;
            }

            case OperationKind.CreatePartition:
            {
                var size = p.GetValueOrDefault("size", "");
                var letter = p.GetValueOrDefault("letter", "").ToUpperInvariant();
                var fs = p.GetValueOrDefault("filesystem", "NTFS");
                var label = p.GetValueOrDefault("label", "Volume");
                var sizeArg = size.Length == 0 ? "-UseMaximumSize" : $"-Size {size}";
                var letterArg = letter.Length == 0 ? "-AssignDriveLetter" : $"-DriveLetter {letter}";
                // If formatting fails (e.g. FAT32 over 32 GB, ReFS unsupported) the new, empty
                // partition is removed again so the disk is left as it was.
                steps.Add(Ps($"Create and format a new {fs} partition on Disk {n}",
                    $"$p = New-Partition -DiskNumber {n} {sizeArg} {letterArg}\n" +
                    "try {\n" +
                    $"  $v = $p | Format-Volume -FileSystem {fs} -NewFileSystemLabel {PsQuote(label)} -Confirm:$false\n" +
                    $"  if ($v.FileSystem -ne '{fs}') {{ throw \"Post-check failed: new volume reports filesystem $($v.FileSystem).\" }}\n" +
                    "} catch {\n" +
                    "  $p | Remove-Partition -Confirm:$false -ErrorAction SilentlyContinue\n" +
                    "  throw \"Formatting the new partition failed, so it was removed again: $($_.Exception.Message)\"\n" +
                    "}",
                    $"Create partition on Disk {n} failed.", NoTimeLimit));
                success = $"Partition created on Disk {n} and formatted as {fs}.";
                break;
            }

            case OperationKind.DeletePartition:
                // Verify by offset, not number: MBR logical partitions renumber after a delete.
                steps.Add(Ps($"Delete partition {op.PartitionNumber} on Disk {n} and verify",
                    $"$off = (Get-Partition -DiskNumber {n} -PartitionNumber {op.PartitionNumber}).Offset\n" +
                    $"Remove-Partition -DiskNumber {n} -PartitionNumber {op.PartitionNumber} -Confirm:$false\n" + Refresh +
                    $"if (@(Get-Partition -DiskNumber {n} -ErrorAction SilentlyContinue | Where-Object {{ $_.Offset -eq $off }}).Count -ne 0) {{ throw 'Post-check failed: partition still present.' }}",
                    $"Delete partition {op.PartitionNumber} on Disk {n} failed."));
                success = $"Partition {op.PartitionNumber} on Disk {n} deleted.";
                break;

            case OperationKind.DeleteAllPartitions:
                steps.Add(Ps($"Delete all non-reserved partitions on Disk {n} and verify",
                    $"Get-Partition -DiskNumber {n} | Where-Object {{ $_.Type -ne 'Reserved' }} | Remove-Partition -Confirm:$false\n" + Refresh +
                    $"if (@(Get-Partition -DiskNumber {n} -ErrorAction SilentlyContinue | Where-Object {{ $_.Type -ne 'Reserved' }}).Count -ne 0) {{ throw 'Post-check failed: partitions still present.' }}",
                    $"Delete all partitions on Disk {n} failed."));
                success = $"All partitions on Disk {n} deleted.";
                break;

            case OperationKind.ExtendPartition:
            {
                // Resize-Partition always needs -Size; no size means "grow to the maximum supported size".
                var size = p.GetValueOrDefault("size", "");
                var t = PartitionTarget(op);
                var target = size.Length == 0 ? $"(Get-PartitionSupportedSize {t}).SizeMax" : size;
                steps.Add(Ps("Extend the partition and verify",
                    $"$before = (Get-Partition {t}).Size\n" +
                    $"$target = {target}\n" +
                    "if ($target -le $before) { throw 'No contiguous free space follows this partition; nothing to extend.' }\n" +
                    $"Resize-Partition {t} -Size $target\n" + Refresh +
                    $"if ((Get-Partition {t}).Size -le $before) {{ throw 'Post-check failed: partition did not grow.' }}",
                    "Extend partition failed (no contiguous free space?).", NoTimeLimit));
                success = "Partition extended.";
                break;
            }

            case OperationKind.ShrinkPartition:
            {
                var size = p["size"];
                var t = PartitionTarget(op);
                steps.Add(Ps($"Shrink the partition to {size} and verify",
                    $"$before = (Get-Partition {t}).Size\n" +
                    $"if ({size} -ge $before) {{ throw 'The new size must be smaller than the current size.' }}\n" +
                    $"Resize-Partition {t} -Size {size}\n" + Refresh +
                    $"if ((Get-Partition {t}).Size -ge $before) {{ throw 'Post-check failed: partition did not shrink.' }}",
                    "Shrink partition failed (unmovable files or size too small?).", NoTimeLimit));
                success = $"Partition shrunk to {size}.";
                break;
            }

            case OperationKind.SetActivePartition:
                steps.Add(DiskPart($"Mark partition {op.PartitionNumber} on Disk {n} active",
                    $"select disk {n}\nselect partition {op.PartitionNumber}\nactive",
                    "Set active partition failed (MBR disks only).", check: StepCheck.DiskPartNoErrors));
                steps.Add(Ps("Verify: partition is active",
                    Refresh + $"if (-not (Get-Partition -DiskNumber {n} -PartitionNumber {op.PartitionNumber}).IsActive) {{ throw 'Post-check failed: partition is not active.' }}",
                    $"DiskPart reported success but partition {op.PartitionNumber} is not active."));
                success = $"Partition {op.PartitionNumber} on Disk {n} marked active.";
                break;

            case OperationKind.AssignLetter:
            {
                var letter = p["letter"].ToUpperInvariant();
                var t = $"-DiskNumber {n} -PartitionNumber {op.PartitionNumber}";
                steps.Add(Ps($"Assign {letter}: and verify",
                    $"Set-Partition {t} -NewDriveLetter {letter}\n" + Refresh +
                    $"if (\"$((Get-Partition {t}).DriveLetter)\" -ne '{letter}') {{ throw 'Post-check failed: letter not assigned.' }}",
                    $"Assign drive letter {letter} failed."));
                success = $"Drive letter {letter}: assigned.";
                break;
            }

            case OperationKind.RemoveLetter:
            {
                var letter = p.GetValueOrDefault("letter", "").ToUpperInvariant();
                if (letter.Length == 0)
                {
                    error = "This partition has no drive letter to remove.";
                    return false;
                }
                // Remove-PartitionAccessPath needs the access path itself ("E:\").
                steps.Add(Ps($"Remove {letter}: and verify",
                    $"Get-Partition -DriveLetter {letter} | Remove-PartitionAccessPath -AccessPath '{letter}:\\'\n" + Refresh +
                    $"if (Get-Partition -DriveLetter {letter} -ErrorAction SilentlyContinue) {{ throw 'Post-check failed: letter still assigned.' }}",
                    "Remove drive letter failed."));
                success = $"Drive letter {letter}: removed. Data is preserved.";
                break;
            }

            case OperationKind.FormatVolume:
            {
                var fs = p.GetValueOrDefault("filesystem", "NTFS");
                var label = p.GetValueOrDefault("label", "Volume");
                var quick = p.GetValueOrDefault("quick", "true") == "true";
                var t = VolumeTarget(op);
                steps.Add(Ps($"{(quick ? "Quick" : "Full")} format as {fs} and verify",
                    $"Format-Volume {t} -FileSystem {fs} -NewFileSystemLabel {PsQuote(label)}{(quick ? "" : " -Full")} -Force -Confirm:$false | Out-Null\n" +
                    $"$v = Get-Volume {t}\n" +
                    $"if ($v.FileSystem -ne '{fs}') {{ throw \"Post-check failed: volume reports filesystem $($v.FileSystem).\" }}",
                    $"Format as {fs} failed.", NoTimeLimit));
                success = quick
                    ? $"Volume formatted as {fs} (quick format)."
                    : $"Volume formatted as {fs} (FULL format — every sector rewritten).";
                break;
            }

            case OperationKind.ChangeLabel:
            {
                var label = p.GetValueOrDefault("label", "Volume");
                var t = VolumeTarget(op);
                steps.Add(Ps("Set the volume label and verify",
                    $"Set-Volume {t} -NewFileSystemLabel {PsQuote(label)}\n" +
                    $"if ((Get-Volume {t}).FileSystemLabel -ne {PsQuote(label)}) {{ throw 'Post-check failed: label not applied.' }}",
                    "Change volume label failed."));
                success = $"Volume label set to “{label}”.";
                break;
            }

            default:
                error = $"Unsupported operation: {op.Kind}";
                return false;
        }

        if (IdentityCheck(op) is { } identity)
            steps.Insert(0, identity);
        plan = new OperationPlan(op, steps, success);
        error = "";
        return true;
    }

    /// <summary>
    /// Step 1 whenever the app recorded which disk the user confirmed
    /// (<see cref="SafetyPolicy.RecordTargetIdentity"/>): disk numbers and drive
    /// letters are reassigned on hot-plug, so before anything changes the script
    /// re-checks that disk N still has the confirmed size and device id, and that
    /// a volume addressed by letter still lives on disk N. Throws — and nothing is
    /// changed — otherwise. Plans built without a recorded identity (e.g.
    /// <c>nds plan</c>) have no such step.
    /// </summary>
    private static OperationStep? IdentityCheck(PendingOperation op)
    {
        if (op.Kind == OperationKind.Rescan || op.DiskNumber < 0 ||
            !op.Parameters.TryGetValue(SafetyPolicy.ExpectedDiskSizeKey, out var size))
            return null;
        var n = op.DiskNumber;
        const string again = "Nothing was changed - re-scan and start again.";
        var body = new StringBuilder();
        body.Append($"$d = Get-Disk -Number {n}\n");
        body.Append($"if ($d.Size -ne {size}) {{ throw \"Safety check failed: Disk {n} is no longer the disk you confirmed (now $($d.Size) bytes, expected {size}). {again}\" }}\n");
        if (op.Parameters.TryGetValue(SafetyPolicy.ExpectedDiskIdKey, out var id))
            body.Append($"if ($d.UniqueId -ne {PsQuote(id)}) {{ throw 'Safety check failed: Disk {n} is no longer the disk you confirmed (different device id). {again}' }}\n");
        // The new letter of AssignLetter is not on any disk yet; every other letter must be on disk N.
        var letter = op.Parameters.GetValueOrDefault("letter", "").ToUpperInvariant();
        if (letter.Length > 0 && op.Kind != OperationKind.AssignLetter && op.Kind != OperationKind.CreatePartition)
            body.Append($"if ((Get-Partition -DriveLetter {letter}).DiskNumber -ne {n}) {{ throw 'Safety check failed: {letter}: is no longer on Disk {n}. {again}' }}\n");
        return Ps("Safety check: the target is still the disk you confirmed", body.ToString(),
            $"Disk {n} changed since you confirmed it — nothing was done.", TimeSpan.FromMinutes(2));
    }

    private static OperationStep SetDiskFlag(int disk, string flag, bool value, string failure)
    {
        var v = value ? "$true" : "$false";
        return Ps($"Set {flag} = {v} on Disk {disk} and verify",
            $"Set-Disk -Number {disk} -{flag} {v}\n" + Refresh +
            $"if ((Get-Disk -Number {disk}).{flag} -ne {v}) {{ throw 'Post-check failed: {flag} is not {v} after Set-Disk.' }}",
            failure);
    }

    /// <summary>
    /// Script fragment that throws unless the disk's partition style is
    /// <paramref name="style"/>. Accepts both the enum name and its numeric
    /// value (MBR = 1, GPT = 2), which differ between PowerShell hosts.
    /// </summary>
    private static string StyleCheck(int disk, string style)
    {
        var num = style == "GPT" ? 2 : 1;
        return $"$s = \"$((Get-Disk -Number {disk}).PartitionStyle)\"\n" +
               $"if ($s -ne '{style}' -and $s -ne '{num}') {{ throw \"Post-check failed: partition style is $s, expected {style}.\" }}";
    }

    /// <summary>Get-Partition / Resize-Partition target arguments.</summary>
    private static string PartitionTarget(PendingOperation op)
    {
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        return string.IsNullOrEmpty(letter)
            ? $"-DiskNumber {op.DiskNumber} -PartitionNumber {op.PartitionNumber}"
            : $"-DriveLetter {letter.ToUpperInvariant()}";
    }

    /// <summary>Get-Volume / Format-Volume / Set-Volume target arguments.</summary>
    private static string VolumeTarget(PendingOperation op)
    {
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        return letter.Length > 0 ? $"-DriveLetter {letter.ToUpperInvariant()}" : $"-Path {PsQuote(op.VolumeId!)}";
    }
}
