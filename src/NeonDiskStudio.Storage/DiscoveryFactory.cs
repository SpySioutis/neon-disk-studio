using System.Runtime.InteropServices;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Storage.Linux;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Storage;

public static class DiscoveryFactory
{
    public static IDiskDiscoveryService Create(IActivityLog log)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return new WindowsDiskDiscoveryService(log);
        return new LinuxDiskDiscoveryService(log);
    }
}
