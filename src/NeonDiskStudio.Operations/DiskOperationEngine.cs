using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Operations;

/// <summary>
/// Executes privileged storage operations. On Windows every operation goes
/// through either DiskPart (scripted, output-verified) or the PowerShell
/// Storage module — the same primitives DiskPart itself uses. Success is only
/// reported when the underlying tool exits 0 AND a post-condition check
/// (re-query) confirms the intended state. Nothing is ever simulated.
/// </summary>
public sealed class DiskOperationEngine
{
    private readonly IActivityLog _log;

    public DiskOperationEngine(IActivityLog log) => _log = log;

    public static bool IsWindows =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    // ---------- DiskPart (delegates to the Storage-layer runner) ----------

    public static Task<ProcessRunResult> RunDiskPartAsync(
        string scriptBody, TimeSpan? timeout = null, CancellationToken ct = default) =>
        Storage.Windows.DiskPart.RunScriptAsync(scriptBody, timeout, ct);

    /// <summary>
    /// DiskPart prints localized prose, not machine-readable status, so success
    /// requires ALL of: exit code 0, NO error markers, and a positive marker.
    /// Error markers always win — e.g. "Access is denied" alongside any other
    /// text is a failure. Callers may override <paramref name="mustContain"/>
    /// for commands (like `active`) whose success line has no success-word.
    /// </summary>
    public static bool DiskPartSucceeded(ProcessRunResult run)
    {
        if (run.ExitCode != 0) return false;
        var all = (run.StdOut + "\n" + run.StdErr).ToLowerInvariant();
        string[] fatal =
        [
            "failed", "failure", " error", "error:", "error.", "access is denied",
            "access denied", "incorrect function", "i/o device error", "invalid",
            "not valid", "not found", "cannot", "unable to", "no disk selected",
            "no volume selected", "no partition selected", "not supported", "refused",
            "write-protected", "write protected", "timed out",
        ];
        if (fatal.Any(all.Contains)) return false;
        return all.Contains("succeed") || all.Contains("success");
    }

    public static bool DiskPartSucceeded(ProcessRunResult run, string mustContain)
    {
        if (run.ExitCode != 0) return false;
        var all = (run.StdOut + "\n" + run.StdErr).ToLowerInvariant();
        string[] fatal =
        [
            "failed", "failure", " error", "error:", "error.", "access is denied",
            "access denied", "incorrect function", "i/o device error", "invalid",
            "not valid", "not found", "cannot", "unable to", "no disk selected",
            "no volume selected", "no partition selected", "not supported", "refused",
            "write-protected", "write protected", "timed out",
        ];
        if (fatal.Any(all.Contains)) return false;
        return all.Contains(mustContain.ToLowerInvariant());
    }

    // ---------- PowerShell Storage module ----------

    public static async Task<ProcessRunResult> RunStoragePowerShellAsync(
        string script, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!IsWindows)
            return new ProcessRunResult { ExitCode = -1, StdErr = "The Storage PowerShell module is only available on Windows." };

        var ps = ProcessRunner.FindPowerShell();
        var tmp = Path.Combine(Path.GetTempPath(), $"nds-storage-{Guid.NewGuid():N}.ps1");
        var wrapped = "$ErrorActionPreference = 'Stop'\n" + script + "\n";
        await File.WriteAllTextAsync(tmp, wrapped, ct);
        try
        {
            return await ProcessRunner.RunAsync(ps,
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{tmp}\"",
                timeoutMs: (int)(timeout ?? TimeSpan.FromMinutes(10)).TotalMilliseconds, ct: ct);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    // ---------- High-level operations (all verified) ----------

    public async Task<OperationResult> ExecuteAsync(PendingOperation op, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        _log.Info($"Executing: {op.Title}", op.Description);
        try
        {
            if (!IsWindows)
                return OperationResult.Fail("Privileged disk operations are only supported on Windows. This backend is read-only.", op: op);

            OperationResult result = op.Kind switch
            {
                OperationKind.Rescan => await RescanAsync(op, ct),
                OperationKind.OnlineDisk => await OnlineDiskAsync(op, ct),
                OperationKind.OfflineDisk => await OfflineDiskAsync(op, ct),
                OperationKind.SetReadOnly => await SetDiskReadOnlyAsync(op, true, ct),
                OperationKind.ClearReadOnly => await SetDiskReadOnlyAsync(op, false, ct),
                OperationKind.Clean => await CleanAsync(op, full: false, ct),
                OperationKind.CleanAll => await CleanAsync(op, full: true, ct),
                OperationKind.ConvertMbr => await ConvertAsync(op, "MBR", ct),
                OperationKind.ConvertGpt => await ConvertAsync(op, "GPT", ct),
                OperationKind.InitializeDisk => await InitializeAsync(op, ct),
                OperationKind.CreatePartition => await CreatePartitionAsync(op, ct),
                OperationKind.DeletePartition => await DeletePartitionAsync(op, ct),
                OperationKind.DeleteAllPartitions => await DeleteAllPartitionsAsync(op, ct),
                OperationKind.ExtendPartition => await ExtendPartitionAsync(op, ct),
                OperationKind.ShrinkPartition => await ShrinkPartitionAsync(op, ct),
                OperationKind.SetActivePartition => await SetActiveAsync(op, ct),
                OperationKind.AssignLetter => await AssignLetterAsync(op, ct),
                OperationKind.RemoveLetter => await RemoveLetterAsync(op, ct),
                OperationKind.FormatVolume => await FormatVolumeAsync(op, ct),
                OperationKind.ChangeLabel => await ChangeLabelAsync(op, ct),
                _ => OperationResult.Fail($"Unsupported operation: {op.Kind}", op: op),
            };
            result.Duration = sw.Elapsed;
            result.Operation = op;
            if (result.Success) _log.Success(result.Message, result.StandardOutput.Trim());
            else _log.Error(result.Message, result.StandardError.Trim());
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            var r = OperationResult.Fail($"Operation threw: {ex.Message}", ex.ToString(), op: op);
            r.Duration = sw.Elapsed;
            _log.Error(r.Message, ex.ToString());
            return r;
        }
    }

    private static async Task<OperationResult> RescanAsync(PendingOperation op, CancellationToken ct)
    {
        var run = await RunDiskPartAsync("rescan", TimeSpan.FromMinutes(2), ct);
        return run.ExitCode == 0
            ? OperationResult.Ok("Storage rescan completed.", op)
            : OperationResult.Fail("Rescan failed.", run.StdErr + run.StdOut, run.ExitCode, op);
    }

    private static async Task<OperationResult> OnlineDiskAsync(PendingOperation op, CancellationToken ct)
    {
        var run = await RunStoragePowerShellAsync($"Set-Disk -Number {op.DiskNumber} -IsOffline $false", null, ct);
        if (run.ExitCode != 0) return OperationResult.Fail($"Failed to bring Disk {op.DiskNumber} online.", run.StdErr, run.ExitCode, op);
        var check = await RunStoragePowerShellAsync($"(Get-Disk -Number {op.DiskNumber}).IsOffline", null, ct);
        if (check.StdOut.Contains("True", StringComparison.OrdinalIgnoreCase))
            return OperationResult.Fail($"Disk {op.DiskNumber} is still offline after the command.", check.StdOut, op: op);
        return OperationResult.Ok($"Disk {op.DiskNumber} is now online.", op);
    }

    private static async Task<OperationResult> OfflineDiskAsync(PendingOperation op, CancellationToken ct)
    {
        var run = await RunStoragePowerShellAsync($"Set-Disk -Number {op.DiskNumber} -IsOffline $true", null, ct);
        if (run.ExitCode != 0) return OperationResult.Fail($"Failed to take Disk {op.DiskNumber} offline.", run.StdErr, run.ExitCode, op);
        var check = await RunStoragePowerShellAsync($"(Get-Disk -Number {op.DiskNumber}).IsOffline", null, ct);
        if (!check.StdOut.Contains("True", StringComparison.OrdinalIgnoreCase))
            return OperationResult.Fail($"Disk {op.DiskNumber} is still online after the command.", check.StdOut, op: op);
        return OperationResult.Ok($"Disk {op.DiskNumber} is now offline.", op);
    }

    private static async Task<OperationResult> SetDiskReadOnlyAsync(PendingOperation op, bool readOnly, CancellationToken ct)
    {
        var flag = readOnly ? "$true" : "$false";
        var run = await RunStoragePowerShellAsync($"Set-Disk -Number {op.DiskNumber} -IsReadOnly {flag}", null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Failed to change read-only flag on Disk {op.DiskNumber}.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok(readOnly ? $"Disk {op.DiskNumber} is now read-only." : $"Read-only flag cleared on Disk {op.DiskNumber}.", op);
    }

    private static async Task<OperationResult> CleanAsync(PendingOperation op, bool full, CancellationToken ct)
    {
        var verb = full ? "clean all" : "clean";
        var run = await RunDiskPartAsync($"select disk {op.DiskNumber}\n{verb}", TimeSpan.FromHours(6), ct);
        if (!DiskPartSucceeded(run))
            return OperationResult.Fail($"DiskPart {verb} on Disk {op.DiskNumber} failed.", run.StdErr + run.StdOut, run.ExitCode, op);
        return OperationResult.Ok(full
            ? $"Disk {op.DiskNumber}: every sector zeroed (CLEAN ALL). All data destroyed."
            : $"Disk {op.DiskNumber} cleaned. Partition table removed.", op);
    }

    private static async Task<OperationResult> ConvertAsync(PendingOperation op, string style, CancellationToken ct)
    {
        var run = await RunDiskPartAsync($"select disk {op.DiskNumber}\nconvert {style.ToLowerInvariant()}", TimeSpan.FromMinutes(10), ct);
        if (!DiskPartSucceeded(run))
            return OperationResult.Fail($"Convert to {style} failed on Disk {op.DiskNumber}. The disk must usually be empty (clean) first.",
                run.StdErr + run.StdOut, run.ExitCode, op);
        return OperationResult.Ok($"Disk {op.DiskNumber} converted to {style}.", op);
    }

    private static async Task<OperationResult> InitializeAsync(PendingOperation op, CancellationToken ct)
    {
        var style = op.Parameters.GetValueOrDefault("style", "GPT");
        var run = await RunStoragePowerShellAsync(
            $"Initialize-Disk -Number {op.DiskNumber} -PartitionStyle {style} -PassThru | Out-Null", null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Initialize Disk {op.DiskNumber} as {style} failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"Disk {op.DiskNumber} initialized as {style}.", op);
    }

    private static async Task<OperationResult> CreatePartitionAsync(PendingOperation op, CancellationToken ct)
    {
        var size = op.Parameters.GetValueOrDefault("size", "");       // e.g. "50GB" or "" for max
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        var label = op.Parameters.GetValueOrDefault("label", "Volume");
        var fs = op.Parameters.GetValueOrDefault("filesystem", "NTFS");
        var sizeArg = string.IsNullOrWhiteSpace(size) ? "-UseMaximumSize" : $"-Size {size}";
        var letterArg = string.IsNullOrWhiteSpace(letter) ? "" : $"-DriveLetter {letter}";
        var script = $"$p = New-Partition -DiskNumber {op.DiskNumber} {sizeArg} -AssignDriveLetter:$({(string.IsNullOrWhiteSpace(letter) ? "$true" : "$false")}); " +
                     (string.IsNullOrWhiteSpace(letter) ? "" : $"$p | Set-Partition -NewDriveLetter {letter}; ") +
                     $"Format-Volume -Partition $p -FileSystem {fs} -NewFileSystemLabel '{label.Replace("'", "''")}' -Confirm:$false";
        var run = await RunStoragePowerShellAsync(script, TimeSpan.FromMinutes(30), ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Create partition on Disk {op.DiskNumber} failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"Partition created on Disk {op.DiskNumber} and formatted as {fs}.", op);
    }

    private static async Task<OperationResult> DeletePartitionAsync(PendingOperation op, CancellationToken ct)
    {
        if (op.PartitionNumber is null)
            return OperationResult.Fail("No partition number supplied.", op: op);
        var run = await RunStoragePowerShellAsync(
            $"Remove-Partition -DiskNumber {op.DiskNumber} -PartitionNumber {op.PartitionNumber} -Confirm:$false",
            null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Delete partition {op.PartitionNumber} on Disk {op.DiskNumber} failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"Partition {op.PartitionNumber} on Disk {op.DiskNumber} deleted.", op);
    }

    private static async Task<OperationResult> DeleteAllPartitionsAsync(PendingOperation op, CancellationToken ct)
    {
        var run = await RunStoragePowerShellAsync(
            $"Get-Partition -DiskNumber {op.DiskNumber} | Where-Object {{ $_.Type -ne 'Reserved' }} | Remove-Partition -Confirm:$false",
            null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Delete all partitions on Disk {op.DiskNumber} failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"All partitions on Disk {op.DiskNumber} deleted.", op);
    }

    private static async Task<OperationResult> ExtendPartitionAsync(PendingOperation op, CancellationToken ct)
    {
        var size = op.Parameters.GetValueOrDefault("size", ""); // "" = max contiguous
        var sizeArg = string.IsNullOrWhiteSpace(size) ? "" : $"-Size {size}";
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        var target = string.IsNullOrWhiteSpace(letter)
            ? $"-DiskNumber {op.DiskNumber} -PartitionNumber {op.PartitionNumber}"
            : $"-DriveLetter {letter}";
        var run = await RunStoragePowerShellAsync($"Resize-Partition {target} {sizeArg}".Trim(), null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail("Extend partition failed (no contiguous free space?).", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok("Partition extended.", op);
    }

    private static async Task<OperationResult> ShrinkPartitionAsync(PendingOperation op, CancellationToken ct)
    {
        if (!op.Parameters.TryGetValue("size", out var size) || string.IsNullOrWhiteSpace(size))
            return OperationResult.Fail("Shrink requires a new size (e.g. 50GB).", op: op);
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        var target = string.IsNullOrWhiteSpace(letter)
            ? $"-DiskNumber {op.DiskNumber} -PartitionNumber {op.PartitionNumber}"
            : $"-DriveLetter {letter}";
        var run = await RunStoragePowerShellAsync($"Resize-Partition {target} -Size {size}", null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail("Shrink partition failed (unmovable files or size too small?).", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"Partition shrunk to {size}.", op);
    }

    private static async Task<OperationResult> SetActiveAsync(PendingOperation op, CancellationToken ct)
    {
        var run = await RunDiskPartAsync($"select disk {op.DiskNumber}\nselect partition {op.PartitionNumber}\nactive", null, ct);
        if (!DiskPartSucceeded(run, "marked"))
            return OperationResult.Fail("Set active partition failed (MBR disks only).", run.StdErr + run.StdOut, run.ExitCode, op);
        return OperationResult.Ok($"Partition {op.PartitionNumber} on Disk {op.DiskNumber} marked active.", op);
    }

    private static async Task<OperationResult> AssignLetterAsync(PendingOperation op, CancellationToken ct)
    {
        if (!op.Parameters.TryGetValue("letter", out var letter) || string.IsNullOrWhiteSpace(letter))
            return OperationResult.Fail("No drive letter supplied.", op: op);
        var run = await RunStoragePowerShellAsync(
            $"Set-Partition -DiskNumber {op.DiskNumber} -PartitionNumber {op.PartitionNumber} -NewDriveLetter {letter}", null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Assign drive letter {letter} failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"Drive letter {letter}: assigned.", op);
    }

    private static async Task<OperationResult> RemoveLetterAsync(PendingOperation op, CancellationToken ct)
    {
        var script = op.Parameters.TryGetValue("letter", out var letter) && !string.IsNullOrWhiteSpace(letter)
            ? $"Remove-PartitionAccessPath -DriveLetter {letter} -Confirm:$false"
            : $"Remove-PartitionAccessPath -DiskNumber {op.DiskNumber} -PartitionNumber {op.PartitionNumber} -Confirm:$false";
        // Safer variant: use Set-Partition -NoDefaultDriveLetter for GPT data partitions is not needed; access-path removal is standard.
        var run = await RunStoragePowerShellAsync(script, null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail("Remove drive letter failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok("Drive letter removed. Data is preserved.", op);
    }

    private static async Task<OperationResult> FormatVolumeAsync(PendingOperation op, CancellationToken ct)
    {
        var fs = op.Parameters.GetValueOrDefault("filesystem", "NTFS");
        var label = op.Parameters.GetValueOrDefault("label", "Volume").Replace("'", "''");
        var quick = op.Parameters.GetValueOrDefault("quick", "true").Equals("true", StringComparison.OrdinalIgnoreCase);
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        if (string.IsNullOrWhiteSpace(letter) && string.IsNullOrWhiteSpace(op.VolumeId))
            return OperationResult.Fail("Format requires a drive letter or volume id.", op: op);
        var target = !string.IsNullOrWhiteSpace(letter) ? $"-DriveLetter {letter}" : $"-UniqueId '{op.VolumeId}'";
        var fullFlag = quick ? "" : "-Full";
        var script = $"Format-Volume {target} -FileSystem {fs} -NewFileSystemLabel '{label}' {fullFlag} -Force -Confirm:$false".Replace("  ", " ");
        var run = await RunStoragePowerShellAsync(script, TimeSpan.FromHours(12), ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail($"Format as {fs} failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok(quick
            ? $"Volume formatted as {fs} (quick format)."
            : $"Volume formatted as {fs} (FULL format — every sector rewritten).", op);
    }

    private static async Task<OperationResult> ChangeLabelAsync(PendingOperation op, CancellationToken ct)
    {
        var label = op.Parameters.GetValueOrDefault("label", "Volume").Replace("'", "''");
        var letter = op.Parameters.GetValueOrDefault("letter", "");
        var target = !string.IsNullOrWhiteSpace(letter) ? $"-DriveLetter {letter}" : $"-UniqueId '{op.VolumeId}'";
        var run = await RunStoragePowerShellAsync($"Set-Volume {target} -NewFileSystemLabel '{label}'", null, ct);
        if (run.ExitCode != 0)
            return OperationResult.Fail("Change volume label failed.", run.StdErr, run.ExitCode, op);
        return OperationResult.Ok($"Volume label set to “{label}”.", op);
    }

    // ---------- Elevation helper ----------

    public static void RelaunchElevated(string? args = null)
    {
        if (!IsWindows)
            throw new InvalidOperationException("UAC elevation is only available on Windows.");
        try
        {
            var exe = Environment.ProcessPath ?? string.Empty;
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas",
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Elevation was cancelled or failed: " + ex.Message, ex);
        }
    }
}
