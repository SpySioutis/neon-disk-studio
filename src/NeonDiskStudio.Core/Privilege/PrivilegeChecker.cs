using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Core.Privilege;

public static class PrivilegeChecker
{
    public static bool IsWindows =>
        System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);

    /// <summary>
    /// Elevated on Windows (UAC token), root (euid 0) on Linux/macOS — so
    /// <c>sudo</c> counts, not just a user literally named "root".
    /// </summary>
    public static bool IsAdministrator() => Environment.IsPrivilegedProcess;

    public static string ElevationHint =>
        IsWindows
            ? "Administrator rights are required for disk operations. Restart Neon Disk Studio as Administrator (right-click → Run as administrator) or approve the UAC prompt."
            : "On Linux this backend is read-only: browsing and operation previews (exact commands) work without elevation; reading SMART health via smartctl usually needs root (sudo). Disk-changing operations run only on Windows.";
}
