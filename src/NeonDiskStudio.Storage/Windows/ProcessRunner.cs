using System.Diagnostics;
using System.Text;

namespace NeonDiskStudio.Storage.Windows;

public sealed class ProcessRunResult
{
    public int ExitCode { get; set; }
    public string StdOut { get; set; } = string.Empty;
    public string StdErr { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public bool TimedOut { get; set; }
}

public static class ProcessRunner
{
    public static async Task<ProcessRunResult> RunAsync(
        string fileName,
        string arguments,
        string? stdin = null,
        int timeoutMs = 120_000,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardInput = stdin is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        try
        {
            if (!proc.Start())
                return new ProcessRunResult { ExitCode = -1, StdErr = "Failed to start process.", Duration = sw.Elapsed };
        }
        catch (Exception ex)
        {
            return new ProcessRunResult { ExitCode = -1, StdErr = ex.Message, Duration = sw.Elapsed };
        }

        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        if (stdin is not null)
        {
            await proc.StandardInput.WriteAsync(stdin);
            await proc.StandardInput.FlushAsync();
            proc.StandardInput.Close();
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            sw.Stop();
            return new ProcessRunResult { ExitCode = -1, StdOut = stdout.ToString(), StdErr = stderr.ToString() + "\n[TIMED OUT]", Duration = sw.Elapsed, TimedOut = true };
        }

        sw.Stop();
        return new ProcessRunResult
        {
            ExitCode = proc.ExitCode,
            StdOut = stdout.ToString(),
            StdErr = stderr.ToString(),
            Duration = sw.Elapsed
        };
    }

    public static string FindPowerShell()
    {
        foreach (var candidate in new[] { "pwsh", "powershell" })
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = candidate,
                    Arguments = "-NoProfile -Command \"$PSVersionTable.PSVersion\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var p = Process.Start(psi);
                if (p is null) continue;
                p.WaitForExit(5000);
                if (p.ExitCode == 0) return candidate;
            }
            catch { /* try next */ }
        }
        return "powershell";
    }
}
