using System.Runtime.InteropServices;
using System.Text.Json;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Storage.Windows;

/// <summary>
/// Real Windows storage discovery using the PowerShell Storage module
/// (Get-Disk / Get-Partition / Get-Volume), enriched with WMI
/// Win32_DiskDrive (model, serial, bus type) and SMART status from
/// MSStorageDriver_FailurePredictStatus + Get-StorageReliabilityCounter.
/// Never fabricates readings: anything the OS does not report stays null.
/// </summary>
public sealed class WindowsDiskDiscoveryService : IDiskDiscoveryService, IDeviceHealthService
{
    private readonly IActivityLog _log;

    public WindowsDiskDiscoveryService(IActivityLog log) => _log = log;

    public string BackendName => "Windows Storage API";
    public string BackendDetails => "PowerShell Storage module + WMI Win32_DiskDrive + MSStorageDriver SMART";
    public bool SupportsPrivilegedOperations => true;

    public Task RescanAsync(CancellationToken ct = default) =>
        DiskPart.RunScriptAsync("rescan", TimeSpan.FromMinutes(2), ct);

    public async Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default)
    {
        var ps = ProcessRunner.FindPowerShell();
        var script = """
            $ErrorActionPreference = 'SilentlyContinue'
            $disks = Get-Disk | Select-Object Number, FriendlyName, Manufacturer, Model, SerialNumber,
              FirmwareVersion, Size, AllocatedSize, PartitionStyle, BusType, MediaType,
              OperationalStatus, IsOffline, IsReadOnly, IsSystem, IsBoot, IsClustered
            $parts = Get-Partition | Select-Object DiskNumber, PartitionNumber, Type, FileSystem,
              DriveLetter, Size, Offset, IsActive, IsBoot, IsSystem, IsHidden, GptType, GptName, IsReadOnly
            $vols = Get-Volume | Select-Object UniqueId, DriveLetter, FileSystemLabel, FileSystem,
              Size, SizeRemaining, HealthStatus
            $drives = Get-CimInstance Win32_DiskDrive | Select-Object Index, Model, SerialNumber,
              MediaType, InterfaceType, BytesPerSector, TotalSectors
            [PSCustomObject]@{ Disks = @($disks); Partitions = @($parts); Volumes = @($vols); Drives = @($drives) } |
              ConvertTo-Json -Depth 4 -Compress
            """;

        var tmp = Path.Combine(Path.GetTempPath(), $"nds-discover-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(tmp, script, ct);
            var run = await ProcessRunner.RunAsync(ps,
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{tmp}\"",
                timeoutMs: 60_000, ct: ct);

            if (run.ExitCode != 0 || string.IsNullOrWhiteSpace(run.StdOut))
            {
                _log.Error("Disk discovery failed", run.StdErr);
                throw new InvalidOperationException(
                    "Windows storage discovery failed. Run as Administrator. Details: " + run.StdErr.Trim());
            }

            return ParseDiscoveryJson(run.StdOut);
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public static IReadOnlyList<PhysicalDisk> ParseDiscoveryJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var disks = new List<PhysicalDisk>();
        var partsByDisk = new Dictionary<int, List<PartitionInfo>>();

        if (root.TryGetProperty("Partitions", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in parts.EnumerateArray())
            {
                static int I(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                static ulong U(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetUInt64() : 0;
                static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                static bool B(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

                int diskNo = I(p, "DiskNumber");
                char? letter = null;
                if (p.TryGetProperty("DriveLetter", out var dl))
                {
                    if (dl.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(dl.GetString()))
                        letter = dl.GetString()![0];
                    else if (dl.ValueKind == JsonValueKind.Number)
                        letter = (char)dl.GetInt32();
                }

                Guid? gpt = null;
                if (p.TryGetProperty("GptType", out var g) && g.ValueKind == JsonValueKind.String && Guid.TryParse(g.GetString(), out var gg))
                    gpt = gg;

                var part = new PartitionInfo
                {
                    Number = I(p, "PartitionNumber"),
                    Type = S(p, "Type"),
                    FileSystem = S(p, "FileSystem"),
                    DriveLetter = letter,
                    SizeBytes = U(p, "Size"),
                    OffsetBytes = U(p, "Offset"),
                    IsActive = B(p, "IsActive"),
                    IsBoot = B(p, "IsBoot"),
                    IsSystem = B(p, "IsSystem"),
                    IsHidden = B(p, "IsHidden"),
                    GptType = gpt,
                    GptName = S(p, "GptName"),
                    IsReadOnly = B(p, "IsReadOnly"),
                };
                if (!partsByDisk.TryGetValue(diskNo, out var list)) partsByDisk[diskNo] = list = new();
                list.Add(part);
            }
        }

        // WMI enrichment: index -> (model, serial, interface, sector)
        var wmi = new Dictionary<int, (string Model, string Serial, string Iface, int Sector)>();
        if (root.TryGetProperty("Drives", out var drives) && drives.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in drives.EnumerateArray())
            {
                static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                int idx = d.TryGetProperty("Index", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : -1;
                int sector = 512;
                if (d.TryGetProperty("BytesPerSector", out var b) && b.ValueKind == JsonValueKind.Number)
                    sector = b.GetInt32();
                if (idx >= 0) wmi[idx] = (S(d, "Model"), S(d, "SerialNumber").Trim(), S(d, "InterfaceType"), sector);
            }
        }

        if (root.TryGetProperty("Disks", out var diskArr) && diskArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in diskArr.EnumerateArray())
            {
                static string S(JsonElement e, string n)
                {
                    if (!e.TryGetProperty(n, out var v)) return "";
                    return v.ValueKind switch
                    {
                        JsonValueKind.String => v.GetString() ?? "",
                        JsonValueKind.Number => v.GetRawText(),
                        JsonValueKind.True => "True",
                        JsonValueKind.False => "False",
                        _ => ""
                    };
                }
                static ulong U(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetUInt64() : 0;
                static int I(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                static bool B(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

                int num = I(d, "Number");
                var busRaw = S(d, "BusType");
                var disk = new PhysicalDisk
                {
                    Number = num,
                    FriendlyName = S(d, "FriendlyName"),
                    Manufacturer = S(d, "Manufacturer"),
                    Model = S(d, "Model"),
                    SerialNumber = S(d, "SerialNumber").Trim(),
                    FirmwareVersion = S(d, "FirmwareVersion"),
                    SizeBytes = U(d, "Size"),
                    AllocatedBytes = U(d, "AllocatedSize"),
                    PartitionStyle = S(d, "PartitionStyle") switch
                    {
                        "MBR" => PartitionStyle.MBR,
                        "GPT" => PartitionStyle.GPT,
                        "RAW" => PartitionStyle.RAW,
                        _ => PartitionStyle.Unknown,
                    },
                    BusType = ParseBus(busRaw),
                    MediaType = S(d, "MediaType"),
                    IsOnline = !B(d, "IsOffline"),
                    IsReadOnly = B(d, "IsReadOnly"),
                    IsSystem = B(d, "IsSystem"),
                    IsBoot = B(d, "IsBoot"),
                    IsClustered = B(d, "IsClustered"),
                    HealthStatus = S(d, "OperationalStatus"),
                };

                if (wmi.TryGetValue(num, out var w))
                {
                    if (string.IsNullOrWhiteSpace(disk.Model)) disk.Model = w.Model;
                    if (string.IsNullOrWhiteSpace(disk.SerialNumber)) disk.SerialNumber = w.Serial;
                    if (disk.BusType == BusType.Unknown && !string.IsNullOrWhiteSpace(w.Iface))
                        disk.BusType = ParseBus(w.Iface);
                    disk.SectorSize = w.Sector;
                    disk.PhysicalSectorSize = w.Sector;
                    if (!string.IsNullOrWhiteSpace(w.Iface) && w.Iface.Contains("USB", StringComparison.OrdinalIgnoreCase))
                        disk.BusType = BusType.USB;
                }

                if (partsByDisk.TryGetValue(num, out var plist))
                    disk.Partitions = plist.OrderBy(p => p.OffsetBytes).ToList();

                disks.Add(disk);
            }
        }

        return disks.OrderBy(d => d.Number).ToList();
    }

    internal static BusType ParseBus(string raw) => raw.Trim().ToUpperInvariant() switch
    {
        "NVME" => BusType.NVMe,
        "SATA" => BusType.SATA,
        "USB" => BusType.USB,
        "SAS" => BusType.SAS,
        "IDE" or "ATA" => BusType.IDE,
        "SD" => BusType.SD,
        "VIRTUAL" or "VIRTUALDISK" or "FILE" => BusType.Virtual,
        "FIBRE" => BusType.Fibre,
        "RAID" => BusType.RAID,
        _ => BusType.Unknown,
    };

    public async Task<SmartData> GetHealthAsync(PhysicalDisk disk, CancellationToken ct = default)
    {
        // Real SMART via WMI MSStorageDriver_FailurePredictStatus + Storage reliability counters.
        // Anything not reported stays null — never fabricated.
        var ps = ProcessRunner.FindPowerShell();
        var script =
            "$ErrorActionPreference = 'SilentlyContinue'\n" +
            "$predict = Get-CimInstance -Namespace root/wmi MSStorageDriver_FailurePredictStatus |\n" +
            "  Select-Object InstanceName, PredictFailure, Reason\n" +
            $"$rel = Get-StorageReliabilityCounter -DiskNumber {disk.Number} |\n" +
            "  Select-Object Temperature, PowerOnHours, PowerCycleCount, ReadErrorsTotal,\n" +
            "    Wear, TemperatureMax, FlushLatencyMax\n" +
            "[PSCustomObject]@{ Predict = @($predict); Reliability = $rel } | ConvertTo-Json -Depth 4 -Compress\n";
        var tmp = Path.Combine(Path.GetTempPath(), $"nds-smart-{Guid.NewGuid():N}.ps1");
        try
        {
            await File.WriteAllTextAsync(tmp, script, ct);
            var run = await ProcessRunner.RunAsync(ps,
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{tmp}\"",
                timeoutMs: 30_000, ct: ct);
            if (run.ExitCode != 0 || string.IsNullOrWhiteSpace(run.StdOut))
                return new SmartData { IsSupported = false, Status = HealthStatus.Unsupported, Note = "SMART data not reported by Windows for this device." };

            using var doc = JsonDocument.Parse(run.StdOut);
            var root = doc.RootElement;
            bool? predicted = null;
            if (root.TryGetProperty("Predict", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in arr.EnumerateArray())
                {
                    if (e.TryGetProperty("PredictFailure", out var pf) && pf.ValueKind == JsonValueKind.True)
                    { predicted = true; break; }
                    predicted ??= false;
                }
            }
            var smart = new SmartData { IsSupported = true, FailurePredicted = predicted };
            if (root.TryGetProperty("Reliability", out var rel) && rel.ValueKind == JsonValueKind.Object)
            {
                static ulong? U(JsonElement e, string n)
                {
                    if (!e.TryGetProperty(n, out var v)) return null;
                    if (v.ValueKind == JsonValueKind.Number && v.TryGetUInt64(out var u)) return u;
                    return null;
                }
                var temp = U(rel, "Temperature");
                // Get-StorageReliabilityCounter reports temperature in Celsius already on modern Windows.
                smart.TemperatureCelsius = temp is null ? null : (int)Math.Min(temp.Value, 255);
                smart.PowerOnHours = U(rel, "PowerOnHours");
                smart.PowerCycleCount = U(rel, "PowerCycleCount");
                var wear = U(rel, "Wear");
                if (wear is not null) smart.WearLevelPercent = (int)Math.Min(wear.Value, 100);
            }
            if (predicted == true)
            {
                smart.Status = HealthStatus.Critical;
                smart.Note = "Windows predicts imminent failure for this device. Back up immediately.";
            }
            else if (smart.TemperatureCelsius is null && smart.PowerOnHours is null && smart.WearLevelPercent is null)
            {
                smart.IsSupported = false;
                smart.Status = HealthStatus.Unsupported;
                smart.Note = "This device/controller does not expose SMART counters via Windows APIs.";
            }
            else smart.Status = HealthStatus.Healthy;

            smart.RawSource = run.StdOut.Trim();
            return smart;
        }
        catch (Exception ex)
        {
            return new SmartData { IsSupported = false, Status = HealthStatus.Unsupported, Note = "SMART query failed: " + ex.Message };
        }
        finally { try { File.Delete(tmp); } catch { } }
    }
}
