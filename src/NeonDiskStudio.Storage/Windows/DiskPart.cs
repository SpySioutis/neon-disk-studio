using System.Runtime.InteropServices;

namespace NeonDiskStudio.Storage.Windows;

/// <summary>
/// Minimal DiskPart script runner. Used for discovery-time rescan and by the
/// operations engine. Success is never assumed from the exit code alone —
/// callers must verify output and re-query state.
/// </summary>
public static class DiskPart
{
    public static bool IsWindows =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    public static async Task<ProcessRunResult> RunScriptAsync(
        string scriptBody, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!IsWindows)
            return new ProcessRunResult { ExitCode = -1, StdErr = "DiskPart is only available on Windows." };

        var tmp = Path.Combine(Path.GetTempPath(), $"nds-diskpart-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(tmp, scriptBody + Environment.NewLine, ct);
        try
        {
            return await ProcessRunner.RunAsync(
                Path.Combine(Environment.SystemDirectory, "diskpart.exe"),
                $"/s \"{tmp}\"",
                timeoutMs: (int)(timeout ?? TimeSpan.FromMinutes(5)).TotalMilliseconds, ct: ct);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }
}
