using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Core.Privilege;

public static class PrivilegeChecker
{
    public static bool IsWindows =>
        System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows);

    public static bool IsAdministrator()
    {
        if (!IsWindows)
            return string.Equals(Environment.UserName, "root", StringComparison.OrdinalIgnoreCase);

        try
        {
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static string ElevationHint =>
        IsWindows
            ? "Administrator rights are required for disk operations. Restart Neon Disk Studio as Administrator (right-click → Run as administrator) or approve the UAC prompt."
            : "On Linux, raw disk management typically requires root. Storage view works read-only without elevation; destructive operations are Windows-only and disabled here.";
}
