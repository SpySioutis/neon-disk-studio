using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Storage;

public interface IDiskDiscoveryService
{
    Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default);
    Task RescanAsync(CancellationToken ct = default);
    string BackendName { get; }
    string BackendDetails { get; }
    bool SupportsPrivilegedOperations { get; }
}

public interface IDeviceHealthService
{
    Task<SmartData> GetHealthAsync(PhysicalDisk disk, CancellationToken ct = default);
}
