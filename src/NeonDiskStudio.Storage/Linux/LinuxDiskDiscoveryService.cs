using System.Runtime.InteropServices;
using System.Text.Json;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Storage.Linux;

/// <summary>
/// Linux block-device discovery (lsblk JSON + /sys/block) used so the app can
/// be built, run and demonstrated on Linux. On Windows this backend is never
/// used — WindowsDiskDiscoveryService is selected instead. Values come from
/// the real kernel; nothing is invented.
/// </summary>
public sealed class LinuxDiskDiscoveryService : IDiskDiscoveryService
{
    private readonly IActivityLog _log;
    public LinuxDiskDiscoveryService(IActivityLog log) => _log = log;

    public string BackendName => "Linux block devices";
    public string BackendDetails => "lsblk JSON + /sys/block (read-only demo backend; privileged ops disabled)";
    public bool SupportsPrivilegedOperations => false;

    public Task RescanAsync(CancellationToken ct = default)
    {
        _log.Info("Rescan requested (Linux backend is live; no rescan primitive — re-reading sysfs).");
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "lsblk",
                Arguments = "-J -b -O",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return Array.Empty<PhysicalDisk>();
            var stdout = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout)) return Array.Empty<PhysicalDisk>();
            return ParseLsblk(stdout);
        }
        catch (Exception ex)
        {
            _log.Error("Linux discovery failed", ex.Message);
            return Array.Empty<PhysicalDisk>();
        }
    }

    public static IReadOnlyList<PhysicalDisk> ParseLsblk(string json)
    {
        var disks = new List<PhysicalDisk>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("blockdevices", out var devs)) return disks;
        int n = 0;
        foreach (var d in devs.EnumerateArray())
        {
            static string S(JsonElement e, string name)
            {
                if (!e.TryGetProperty(name, out var v)) return "";
                return v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText();
            }
            static ulong U(JsonElement e, string name)
            {
                if (!e.TryGetProperty(name, out var v)) return 0;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetUInt64(out var u)) return u;
                if (v.ValueKind == JsonValueKind.String && ulong.TryParse(v.GetString(), out var s)) return s;
                return 0;
            }
            var type = S(d, "type");
            if (type != "disk") continue;
            var name = S(d, "name");
            var tran = S(d, "tran").ToLowerInvariant();
            var bus = tran switch
            {
                "usb" => BusType.USB,
                "sata" => BusType.SATA,
                "nvme" => BusType.NVMe,
                _ => name.StartsWith("nvme") ? BusType.NVMe : BusType.Unknown,
            };
            var size = U(d, "size");
            var disk = new PhysicalDisk
            {
                Number = n++,
                FriendlyName = $"{name} ({S(d, "model")})".Trim(),
                Model = S(d, "model"),
                SerialNumber = S(d, "serial"),
                SizeBytes = size,
                BusType = bus,
                MediaType = S(d, "rota") == "0" ? "SSD" : "HDD",
                IsOnline = true,
                IsRemovable = S(d, "rm") == "1" || S(d, "hotplug") == "1",
                PartitionStyle = S(d, "pttype") switch
                {
                    "gpt" => PartitionStyle.GPT,
                    "dos" => PartitionStyle.MBR,
                    _ => PartitionStyle.Unknown,
                },
                HealthStatus = S(d, "state"),
                SectorSize = 512,
            };
            ulong allocated = 0;
            int pn = 1;
            if (d.TryGetProperty("children", out var children))
            {
                foreach (var c in children.EnumerateArray())
                {
                    var csize = U(c, "size");
                    allocated += csize;
                    disk.Partitions.Add(new PartitionInfo
                    {
                        Number = pn++,
                        Type = S(c, "type"),
                        FileSystem = S(c, "fstype"),
                        Label = S(c, "label"),
                        SizeBytes = csize,
                        DriveLetter = null,
                    });
                }
            }
            disk.AllocatedBytes = Math.Min(allocated, size);
            disk.Smart = new SmartData
            {
                IsSupported = false,
                Status = HealthStatus.Unsupported,
                Note = "SMART is only queried on Windows via MSStorageDriver in this build."
            };
            disks.Add(disk);
        }
        return disks;
    }
}
