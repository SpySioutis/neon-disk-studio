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
        CancellationToken ct = default,
        Encoding? outputEncoding = null)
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
            StandardOutputEncoding = outputEncoding ?? Encoding.UTF8,
            StandardErrorEncoding = outputEncoding ?? Encoding.UTF8,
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
        cts.CancelAfter(timeoutMs); // -1 (Timeout.Infinite) = no time limit
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
            sw.Stop();
            // The caller cancelled (e.g. Ctrl+C): that is not a timeout — propagate it.
            ct.ThrowIfCancellationRequested();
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

    /// <summary>
    /// Finds an executable on PATH, then in <paramref name="extraDirectories"/>
    /// (e.g. <c>/usr/sbin</c>, which is often missing from a normal user's PATH).
    /// Returns the full path, or null when it is not installed.
    /// </summary>
    public static string? FindExecutable(string name, params string[] extraDirectories)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Concat(extraDirectories);
        var candidates = OperatingSystem.IsWindows() ? new[] { name + ".exe", name } : new[] { name };
        foreach (var dir in dirs)
            foreach (var file in candidates)
            {
                try
                {
                    var full = Path.Combine(dir, file);
                    if (File.Exists(full)) return full;
                }
                catch (ArgumentException) { /* malformed PATH entry */ }
            }
        return null;
    }

    /// <summary>
    /// The PowerShell to run storage scripts with. On Windows an absolute path —
    /// inbox Windows PowerShell 5.1, else PowerShell 7 under Program Files — never a
    /// bare name: an elevated process resolving “powershell”/“pwsh” through PATH could
    /// run a planted executable from a user-writable folder. No probe process is
    /// started, so this is cheap enough to call on the UI thread.
    /// </summary>
    public static string FindPowerShell()
    {
        if (OperatingSystem.IsWindows())
        {
            var inbox = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            if (File.Exists(inbox)) return inbox;
            var pwsh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
            if (File.Exists(pwsh)) return pwsh;
        }
        return FindExecutable("pwsh") ?? FindExecutable("powershell") ?? "powershell";
    }

    private static readonly Lazy<string> PowerShellPath = new(FindPowerShell);

    /// <summary>
    /// Runs a PowerShell script passed with <c>-EncodedCommand</c>: there is no script
    /// file another process could rewrite before it runs, and a Group-Policy
    /// execution policy (e.g. AllSigned) cannot block it. A terminating error or
    /// <c>throw</c> still ends the process with exit code 1. <paramref name="timeoutMs"/>
    /// of -1 means no time limit.
    /// </summary>
    public static Task<ProcessRunResult> RunPowerShellAsync(string script, int timeoutMs, CancellationToken ct = default)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        if (encoded.Length > 30_000)
            throw new ArgumentException("PowerShell script too long for -EncodedCommand.", nameof(script));
        return RunAsync(PowerShellPath.Value,
            $"-NoProfile -NonInteractive -OutputFormat Text -EncodedCommand {encoded}",
            timeoutMs: timeoutMs, ct: ct);
    }
}
