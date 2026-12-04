using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Operations;

/// <summary>
/// Executes privileged storage operations. Every operation is first turned
/// into an <see cref="OperationPlan"/> by <see cref="OperationPlanner"/> — the
/// same plan the confirm dialog and the CLI show — and its steps run in order
/// through DiskPart (scripted, output-verified) or the PowerShell Storage
/// module. Success is only reported when every step passes, including the
/// post-condition re-query steps. Nothing is ever simulated.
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

    private static readonly string[] DiskPartFatalMarkers =
    [
        "failed", "failure", " error", "error:", "error.", "access is denied",
        "access denied", "incorrect function", "i/o device error", "invalid",
        "not valid", "not found", "cannot", "unable to", "no disk selected",
        "no volume selected", "no partition selected", "not supported", "refused",
        "write-protected", "write protected", "timed out",
    ];

    /// <summary>
    /// DiskPart prints localized prose, not machine-readable status, so success
    /// requires ALL of: exit code 0, NO error markers, and a positive marker.
    /// Error markers always win — e.g. "Access is denied" alongside any other
    /// text is a failure.
    /// </summary>
    public static bool DiskPartSucceeded(ProcessRunResult run) =>
        DiskPartSucceededCore(run, all => all.Contains("succeed") || all.Contains("success"));

    /// <summary>
    /// Variant for commands (like <c>active</c>) whose success line has no
    /// success-word: <paramref name="mustContain"/> is the required positive marker.
    /// </summary>
    public static bool DiskPartSucceeded(ProcessRunResult run, string mustContain) =>
        DiskPartSucceededCore(run, all => all.Contains(mustContain.ToLowerInvariant()));

    /// <summary>
    /// Exit code 0 and no error marker, without requiring an English success
    /// word — for steps whose outcome a following re-query step confirms.
    /// </summary>
    public static bool DiskPartReportedNoErrors(ProcessRunResult run) => DiskPartSucceededCore(run, _ => true);

    private static bool DiskPartSucceededCore(ProcessRunResult run, Func<string, bool> positive)
    {
        if (run.ExitCode != 0 || run.TimedOut) return false;
        var all = (run.StdOut + "\n" + run.StdErr).ToLowerInvariant();
        if (DiskPartFatalMarkers.Any(all.Contains)) return false;
        return positive(all);
    }

    /// <inheritdoc cref="OperationPlanner.PsQuote"/>
    public static string PsQuote(string value) => OperationPlanner.PsQuote(value);

    // ---------- PowerShell Storage module ----------

    /// <summary>
    /// Runs a plan step's script verbatim via <see cref="ProcessRunner.RunPowerShellAsync"/>
    /// (<c>-EncodedCommand</c>: no temp file another process could swap, no execution-policy
    /// dependency). Plan steps already contain <see cref="OperationPlanner.PowerShellPreamble"/>.
    /// </summary>
    public static Task<ProcessRunResult> RunPowerShellScriptAsync(
        string script, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!IsWindows)
            return Task.FromResult(new ProcessRunResult { ExitCode = -1, StdErr = "The Storage PowerShell module is only available on Windows." });
        return ProcessRunner.RunPowerShellAsync(script, (int)(timeout ?? TimeSpan.FromMinutes(10)).TotalMilliseconds, ct);
    }

    // ---------- Execution ----------

    public async Task<OperationResult> ExecuteAsync(PendingOperation op, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        _log.Info($"Executing: {op.Title}", op.Description);
        try
        {
            // Every parameter is whitelisted (inside TryBuild) before it can reach a script.
            if (!OperationPlanner.TryBuild(op, out var plan, out var error))
                return Finish(OperationResult.Fail("Refused: " + error, op: op));

            if (!IsWindows)
                return Finish(OperationResult.Fail("Privileged disk operations are only supported on Windows. This backend is read-only.", op: op));

            var output = new StringBuilder();
            for (var i = 0; i < plan!.Steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var step = plan.Steps[i];
                var run = step.Tool == ScriptTool.DiskPart
                    ? await RunDiskPartAsync(step.Script, step.Timeout, ct)
                    : await RunPowerShellScriptAsync(step.Script, step.Timeout, ct);
                output.AppendLine($"[step {i + 1}/{plan.Steps.Count}] {step.Purpose}").AppendLine(run.StdOut.TrimEnd());

                var ok = step.Check switch
                {
                    StepCheck.DiskPartOutput => step.SuccessMarker is null
                        ? DiskPartSucceeded(run)
                        : DiskPartSucceeded(run, step.SuccessMarker),
                    StepCheck.DiskPartNoErrors => DiskPartReportedNoErrors(run),
                    _ => run.ExitCode == 0 && !run.TimedOut,
                };
                if (!ok)
                {
                    var details = $"Step {i + 1}/{plan.Steps.Count} ({step.Purpose}) failed" +
                                  (run.TimedOut ? $" — no result after {step.Timeout:g}" : $" with exit code {run.ExitCode}") +
                                  ".\n" + (run.StdErr + "\n" + run.StdOut).Trim();
                    // A timed-out script was killed, but work already handed to Windows'
                    // storage service may still be running: never present that as a clean failure.
                    var message = run.TimedOut
                        ? $"{step.FailureMessage} The step did not finish in time, so the outcome is UNKNOWN and Windows may still be working on the disk. Wait, then re-scan before doing anything else."
                        : step.FailureMessage;
                    return Finish(OperationResult.Fail(message, details, run.ExitCode, op));
                }
            }

            var result = OperationResult.Ok(plan.SuccessMessage, op);
            result.StandardOutput = output.ToString();
            return Finish(result);
        }
        catch (OperationCanceledException)
        {
            return Finish(OperationResult.Fail("Operation cancelled before it completed. Re-scan to see the current state.", op: op));
        }
        catch (Exception ex)
        {
            var r = OperationResult.Fail($"Operation threw: {ex.Message}", ex.ToString(), op: op);
            r.Duration = sw.Elapsed;
            _log.Error(r.Message, ex.ToString());
            return r;
        }

        OperationResult Finish(OperationResult result)
        {
            result.Duration = sw.Elapsed;
            result.Operation = op;
            if (result.Success) _log.Success(result.Message, result.StandardOutput.Trim());
            else _log.Error(result.Message, result.StandardError.Trim());
            return result;
        }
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
