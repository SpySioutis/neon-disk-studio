using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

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

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    /// <summary>
    /// DiskPart writes localized text in the console's OEM code page (e.g. 737 for
    /// Greek); decoding it as UTF-8 would garble the error details shown to the user.
    /// </summary>
    private static Encoding OutputEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding((int)GetOEMCP());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or EntryPointNotFoundException or DllNotFoundException)
        {
            return Encoding.UTF8;
        }
    }

    public static async Task<ProcessRunResult> RunScriptAsync(
        string scriptBody, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return new ProcessRunResult { ExitCode = -1, StdErr = "DiskPart is only available on Windows." };

        // DiskPart script files are CRLF text; normalize so "\n"-joined scripts are read line by line.
        var text = scriptBody.Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (!text.EndsWith("\r\n", StringComparison.Ordinal)) text += "\r\n";

        var dir = CreateScriptDirectory();
        var file = Path.Combine(dir ?? Path.GetTempPath(), $"nds-diskpart-{Guid.NewGuid():N}.txt");
        try
        {
            await File.WriteAllTextAsync(file, text, ct);
            return await ProcessRunner.RunAsync(
                Path.Combine(Environment.SystemDirectory, "diskpart.exe"),
                $"/s \"{file}\"",
                timeoutMs: (int)(timeout ?? TimeSpan.FromMinutes(5)).TotalMilliseconds, ct: ct,
                outputEncoding: OutputEncoding());
        }
        finally
        {
            try { File.Delete(file); } catch { /* best effort */ }
            if (dir is not null) try { Directory.Delete(dir); } catch { /* best effort */ }
        }
    }

    /// <summary>
    /// When elevated, DiskPart scripts must not live in the user's %TEMP%: any
    /// non-elevated process of the same user could rewrite the file between the
    /// write and diskpart reading it (e.g. “select disk 2” → “select disk 0”) and so
    /// run commands elevated. Instead: a fresh folder under %SystemRoot%\Temp
    /// (standard users cannot rename or delete other users' entries there),
    /// created atomically with an ACL that lets only Administrators and SYSTEM in.
    /// Returns null when not elevated — then there is no privilege to steal and
    /// the normal temp folder is used.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string? CreateScriptDirectory()
    {
        if (!Environment.IsPrivilegedProcess) return null;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
        var dir = new DirectoryInfo(Path.Combine(root, "nds-" + Guid.NewGuid().ToString("N")));
        dir.Create(security);
        return dir.FullName;
    }
}
