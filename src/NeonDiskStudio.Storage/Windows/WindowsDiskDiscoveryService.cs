using System.Text;
using System.Text.Json;
using NeonDiskStudio.Core.Health;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Storage.Windows;

/// <summary>
/// Real Windows storage discovery using the PowerShell Storage module
/// (Get-Disk / Get-Partition / Get-Volume / Get-PhysicalDisk), enriched with WMI
/// Win32_DiskDrive (model, serial, bus type) and SMART status from
/// MSStorageDriver_FailurePredictStatus + Get-StorageReliabilityCounter.
/// Never fabricates readings: anything the OS does not report stays null.
/// </summary>
/// <remarks>
/// Storage-module properties are CIM integers underneath (PartitionStyle,
/// BusType, MediaType, OperationalStatus); depending on the PowerShell host they
/// serialize as names or as numbers, so every parser accepts both.
/// </remarks>
public sealed class WindowsDiskDiscoveryService : IDiskDiscoveryService, IDeviceHealthService
{
    private readonly IActivityLog _log;

    public WindowsDiskDiscoveryService(IActivityLog log) => _log = log;

    public string BackendName => "Windows Storage API";
    public string BackendDetails => "PowerShell Storage module + WMI Win32_DiskDrive + MSStorageDriver SMART";
    public bool SupportsPrivilegedOperations => true;

    public Task RescanAsync(CancellationToken ct = default) =>
        DiskPart.RunScriptAsync("rescan", TimeSpan.FromMinutes(2), ct);

    // UTF-8 output: Windows PowerShell 5.1 otherwise writes redirected output in the
    // OEM code page, garbling non-ASCII volume labels and model names. Warnings and
    // progress are silenced because the console host writes them to stdout, which
    // must contain nothing but the JSON document.
    private const string Preamble =
        "[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)\n" +
        "$WarningPreference = 'SilentlyContinue'\n" +
        "$ProgressPreference = 'SilentlyContinue'";

    // Optional enrichment queries may fail quietly; Get-Disk may not — a failed
    // Get-Disk must fail the scan instead of looking like "0 disks found".
    private const string DiscoveryScript = $$"""
        $ErrorActionPreference = 'SilentlyContinue'
        {{Preamble}}
        $disks = Get-Disk -ErrorAction Stop | Select-Object Number, UniqueId, FriendlyName, Manufacturer, Model, SerialNumber,
          FirmwareVersion, Size, AllocatedSize, PartitionStyle, BusType, OperationalStatus,
          IsOffline, IsReadOnly, IsSystem, IsBoot, IsClustered, LogicalSectorSize, PhysicalSectorSize
        $parts = Get-Partition | Select-Object DiskNumber, PartitionNumber, Type, DriveLetter, Size, Offset,
          IsActive, IsBoot, IsSystem, IsHidden, GptType, IsReadOnly, AccessPaths
        $vols = Get-Volume | Select-Object UniqueId, DriveLetter, FileSystemLabel, FileSystem, Size, SizeRemaining
        $physical = Get-PhysicalDisk | Select-Object DeviceId, MediaType
        $drives = Get-CimInstance Win32_DiskDrive | Select-Object Index, Model, SerialNumber, InterfaceType
        [PSCustomObject]@{ Disks = @($disks); Partitions = @($parts); Volumes = @($vols);
          PhysicalDisks = @($physical); Drives = @($drives) } | ConvertTo-Json -Depth 4 -Compress
        """;

    public async Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default)
    {
        var run = await ProcessRunner.RunPowerShellAsync(DiscoveryScript, 60_000, ct);
        if (run.ExitCode != 0 || string.IsNullOrWhiteSpace(run.StdOut))
        {
            var why = run.TimedOut ? "the query timed out after 60 s" : run.StdErr.Trim();
            _log.Error("Disk discovery failed", why);
            throw new InvalidOperationException(
                "Windows storage discovery failed. Run as Administrator. Details: " + why);
        }
        return ParseDiscoveryJson(JsonPayload(run.StdOut));
    }

    /// <summary>The JSON document in a script's stdout, ignoring any stray text before it.</summary>
    internal static string JsonPayload(string stdout)
    {
        var start = stdout.IndexOf('{');
        return start > 0 ? stdout[start..] : stdout;
    }

    // ---------- JSON helpers (tolerant: wrong kinds read as missing) ----------

    private static string S(JsonElement e, string n)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(n, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => "",
        };
    }

    private static ulong? UN(JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetUInt64(out var u) ? u : null;

    private static ulong U(JsonElement e, string n) => UN(e, n) ?? 0;

    private static int? IN(JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static bool B(JsonElement e, string n) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    private static IEnumerable<JsonElement> Objects(JsonElement root, string n) =>
        root.TryGetProperty(n, out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
            : [];

    /// <summary>Drive letters arrive as "C", "\u0000" (no letter) or a char code.</summary>
    private static char? Letter(JsonElement e, string n)
    {
        if (!e.TryGetProperty(n, out var v)) return null;
        if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return NormalizeLetter(s[0]);
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var code) && code is > 0 and < 0x10000) return NormalizeLetter((char)code);
        return null;
    }

    private static char? NormalizeLetter(char c)
    {
        c = char.ToUpperInvariant(c);
        return c is >= 'A' and <= 'Z' ? c : null;
    }

    private sealed record VolumeRow(string FileSystem, string Label, ulong? Size, ulong? Free);

    public static IReadOnlyList<PhysicalDisk> ParseDiscoveryJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        // Volumes: joined to partitions by volume path (AccessPaths) or drive letter,
        // because Get-Partition carries no filesystem, label or free space.
        var volumesById = new Dictionary<string, VolumeRow>(StringComparer.OrdinalIgnoreCase);
        var volumesByLetter = new Dictionary<char, VolumeRow>();
        foreach (var v in Objects(root, "Volumes"))
        {
            var size = UN(v, "Size");
            var row = new VolumeRow(S(v, "FileSystem"), S(v, "FileSystemLabel"),
                size is > 0 ? size : null, size is > 0 ? UN(v, "SizeRemaining") : null);
            if (S(v, "UniqueId") is { Length: > 0 } id) volumesById[id] = row;
            if (Letter(v, "DriveLetter") is { } l) volumesByLetter[l] = row;
        }

        var partsByDisk = new Dictionary<int, List<PartitionInfo>>();
        foreach (var p in Objects(root, "Partitions"))
        {
            var letter = Letter(p, "DriveLetter");
            Guid? gpt = Guid.TryParse(S(p, "GptType"), out var gg) ? gg : null;
            var part = new PartitionInfo
            {
                Number = IN(p, "PartitionNumber") ?? 0,
                Type = S(p, "Type"),
                DriveLetter = letter,
                SizeBytes = U(p, "Size"),
                OffsetBytes = U(p, "Offset"),
                IsActive = B(p, "IsActive"),
                IsBoot = B(p, "IsBoot"),
                IsSystem = B(p, "IsSystem"),
                IsHidden = B(p, "IsHidden"),
                GptType = gpt,
                IsReadOnly = B(p, "IsReadOnly"),
            };

            VolumeRow? vol = null;
            if (p.TryGetProperty("AccessPaths", out var paths) && paths.ValueKind == JsonValueKind.Array)
                foreach (var ap in paths.EnumerateArray())
                    if (ap.ValueKind == JsonValueKind.String && volumesById.TryGetValue(ap.GetString()!, out vol))
                        break;
            if (vol is null && letter is { } key) volumesByLetter.TryGetValue(key, out vol);
            if (vol is not null)
            {
                part.FileSystem = vol.FileSystem;
                part.Label = vol.Label;
                part.VolumeSizeBytes = vol.Size;
                part.VolumeFreeBytes = vol.Free;
            }

            var diskNo = IN(p, "DiskNumber") ?? -1;
            if (!partsByDisk.TryGetValue(diskNo, out var list)) partsByDisk[diskNo] = list = new();
            list.Add(part);
        }

        // Get-Disk has no media type; Get-PhysicalDisk does (DeviceId == disk number for non-pooled disks).
        var mediaByDisk = new Dictionary<int, string>();
        foreach (var pd in Objects(root, "PhysicalDisks"))
            if (int.TryParse(S(pd, "DeviceId"), out var id))
                mediaByDisk[id] = ParseMediaType(S(pd, "MediaType"));

        var wmi = new Dictionary<int, (string Model, string Serial, string Iface)>();
        foreach (var d in Objects(root, "Drives"))
            if (IN(d, "Index") is int idx and >= 0)
                wmi[idx] = (S(d, "Model"), S(d, "SerialNumber").Trim(), S(d, "InterfaceType"));

        var disks = new List<PhysicalDisk>();
        foreach (var d in Objects(root, "Disks"))
        {
            if (IN(d, "Number") is not int num) continue; // never invent a disk number
            var disk = new PhysicalDisk
            {
                Number = num,
                DevicePath = $@"\\.\PHYSICALDRIVE{num}",
                UniqueId = S(d, "UniqueId").Trim(),
                FriendlyName = S(d, "FriendlyName"),
                Manufacturer = S(d, "Manufacturer").Trim(),
                Model = S(d, "Model").Trim(),
                SerialNumber = S(d, "SerialNumber").Trim(),
                FirmwareVersion = S(d, "FirmwareVersion").Trim(),
                SizeBytes = U(d, "Size"),
                AllocatedBytes = U(d, "AllocatedSize"),
                PartitionStyle = S(d, "PartitionStyle").ToUpperInvariant() switch
                {
                    "MBR" or "1" => PartitionStyle.MBR,
                    "GPT" or "2" => PartitionStyle.GPT,
                    "RAW" or "0" => PartitionStyle.RAW,
                    _ => PartitionStyle.Unknown,
                },
                BusType = ParseBus(S(d, "BusType")),
                MediaType = mediaByDisk.GetValueOrDefault(num, ""),
                IsOnline = !B(d, "IsOffline"),
                IsReadOnly = B(d, "IsReadOnly"),
                IsSystem = B(d, "IsSystem"),
                IsBoot = B(d, "IsBoot"),
                IsClustered = B(d, "IsClustered"),
                OperationalStatus = ParseOperationalStatus(d),
                SectorSize = IN(d, "LogicalSectorSize") is int ls and > 0 ? ls : 512,
                PhysicalSectorSize = IN(d, "PhysicalSectorSize") is int ps and > 0 ? ps : 512,
            };

            if (wmi.TryGetValue(num, out var w))
            {
                if (string.IsNullOrWhiteSpace(disk.Model)) disk.Model = w.Model;
                if (string.IsNullOrWhiteSpace(disk.SerialNumber)) disk.SerialNumber = w.Serial;
                if (disk.BusType == BusType.Unknown && !string.IsNullOrWhiteSpace(w.Iface))
                    disk.BusType = ParseBus(w.Iface);
                if (w.Iface.Contains("USB", StringComparison.OrdinalIgnoreCase))
                    disk.BusType = BusType.USB;
            }
            disk.IsRemovable = disk.BusType is BusType.USB or BusType.SD;

            if (partsByDisk.TryGetValue(num, out var plist))
                disk.Partitions = plist.OrderBy(p => p.OffsetBytes).ToList();

            disks.Add(disk);
        }

        return disks.OrderBy(d => d.Number).ToList();
    }

    // Names, or raw MSFT_PhysicalDisk MediaType codes.
    internal static string ParseMediaType(string raw) => raw.Trim().ToUpperInvariant() switch
    {
        "HDD" or "3" => "HDD",
        "SSD" or "4" => "SSD",
        "SCM" or "5" => "SCM",
        _ => "",
    };

    // MSFT_Disk.OperationalStatus is a UInt16[]; hosts emit names, a number or an array.
    private static string ParseOperationalStatus(JsonElement d)
    {
        if (!d.TryGetProperty("OperationalStatus", out var v)) return "";
        static string Name(JsonElement x) => x.ValueKind switch
        {
            JsonValueKind.String => x.GetString() ?? "",
            JsonValueKind.Number when x.TryGetInt32(out var code) => code switch
            {
                2 => "OK", 3 => "Degraded", 5 => "Predictive Failure", 6 => "Error",
                7 => "Non-Recoverable Error", 8 => "Starting", 10 => "Stopped",
                12 => "No Contact", 13 => "Lost Communication",
                0xD010 => "Online", 0xD011 => "Not Ready", 0xD012 => "No Media",
                0xD013 => "Offline", 0xD014 => "Failed",
                _ => "",
            },
            _ => "",
        };
        return v.ValueKind == JsonValueKind.Array
            ? string.Join(", ", v.EnumerateArray().Select(Name).Where(s => s.Length > 0))
            : Name(v);
    }

    // Names, or raw MSFT_Disk BusType codes when the host serializes the number.
    internal static BusType ParseBus(string raw) => raw.Trim().ToUpperInvariant() switch
    {
        "3" => BusType.IDE,
        "6" => BusType.Fibre,
        "7" => BusType.USB,
        "8" => BusType.RAID,
        "10" => BusType.SAS,
        "11" => BusType.SATA,
        "12" => BusType.SD,
        "14" or "15" or "16" => BusType.Virtual,
        "17" => BusType.NVMe,
        "NVME" => BusType.NVMe,
        "SATA" => BusType.SATA,
        "USB" => BusType.USB,
        "SAS" => BusType.SAS,
        "IDE" or "ATA" => BusType.IDE,
        "SD" => BusType.SD,
        "VIRTUAL" or "VIRTUALDISK" or "FILE BACKED VIRTUAL" or "FILE" or "SPACES" or "STORAGE SPACES" => BusType.Virtual,
        "FIBRE" or "FIBRE CHANNEL" => BusType.Fibre,
        "RAID" => BusType.RAID,
        _ => BusType.Unknown,
    };

    // ---------- SMART / reliability counters ----------

    /// <summary>
    /// The failure-predict class lists every drive; its InstanceName starts with the
    /// drive's PNPDeviceID, so only this disk's entry is kept (no cross-disk verdicts).
    /// Reliability counters hang off Get-PhysicalDisk (DeviceId == disk number);
    /// Get-Disk is the fallback for hosts that only expose that association.
    /// MSFT_StorageReliabilityCounter has no power-cycle counter, so none is read.
    /// Query errors (typically access denied without elevation) are returned, so an
    /// empty result is not mistaken for "this device has no SMART".
    /// </summary>
    private static string HealthScript(int diskNumber) =>
        "$ErrorActionPreference = 'SilentlyContinue'\n" +
        Preamble + "\n" +
        // The first query creates $errs (an ArrayList); later ones append with +errs.
        $"$pnp = (Get-CimInstance Win32_DiskDrive -Filter 'Index={diskNumber}' -ErrorVariable errs).PNPDeviceID\n" +
        "$predict = if ($pnp) { Get-CimInstance -Namespace root/wmi MSStorageDriver_FailurePredictStatus -ErrorVariable +errs |\n" +
        "  Where-Object { $_.InstanceName.StartsWith($pnp, [StringComparison]::OrdinalIgnoreCase) } |\n" +
        "  Select-Object InstanceName, PredictFailure, Reason }\n" +
        $"$pd = Get-PhysicalDisk -ErrorVariable +errs | Where-Object {{ $_.DeviceId -eq '{diskNumber}' }}\n" +
        $"$rel = if ($pd) {{ $pd | Get-StorageReliabilityCounter -ErrorVariable +errs }} else {{ Get-Disk -Number {diskNumber} | Get-StorageReliabilityCounter -ErrorVariable +errs }}\n" +
        "$rel = $rel | Select-Object -First 1 Temperature, PowerOnHours, Wear,\n" +
        "  ReadErrorsUncorrected, WriteErrorsUncorrected\n" +
        "[PSCustomObject]@{ Predict = @($predict); Reliability = $rel;\n" +
        "  Errors = @($errs | ForEach-Object { $_.Exception.Message }) } | ConvertTo-Json -Depth 4 -Compress\n";

    public async Task<SmartData> GetHealthAsync(PhysicalDisk disk, CancellationToken ct = default)
    {
        var run = await ProcessRunner.RunPowerShellAsync(HealthScript(disk.Number), 30_000, ct);
        if (run.TimedOut)
            return Unreported("The SMART query timed out after 30 s.", readFailed: true);
        if (run.ExitCode != 0 || string.IsNullOrWhiteSpace(run.StdOut))
            return Unreported("The SMART query failed: " + (run.StdErr.Trim() is { Length: > 0 } e ? e : $"exit code {run.ExitCode}"), readFailed: true);
        try
        {
            return HealthAssessor.Apply(ParseHealthJson(JsonPayload(run.StdOut)), disk.IsRotational);
        }
        catch (JsonException ex)
        {
            return Unreported("SMART query returned unreadable output: " + ex.Message, readFailed: true);
        }
    }

    private static SmartData Unreported(string note, bool readFailed) => new()
    {
        IsSupported = false,
        Status = HealthStatus.Unsupported,
        Note = note,
        ReadFailed = readFailed,
        Source = "Windows reliability counters + WMI failure prediction",
    };

    /// <summary>
    /// Parses the health script's JSON. Readings the OS does not report stay null;
    /// a temperature of 0 means “not reported” (no running drive is at 0 °C).
    /// The caller applies <see cref="HealthAssessor"/>.
    /// </summary>
    public static SmartData ParseHealthJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var smart = new SmartData { Source = "Windows reliability counters + WMI failure prediction" };

        foreach (var e in Objects(root, "Predict"))
        {
            if (!e.TryGetProperty("PredictFailure", out var pf)) continue;
            if (pf.ValueKind == JsonValueKind.True) { smart.FailurePredicted = true; break; }
            if (pf.ValueKind == JsonValueKind.False) smart.FailurePredicted = false;
        }

        if (root.TryGetProperty("Reliability", out var rel) && rel.ValueKind == JsonValueKind.Object)
        {
            if (UN(rel, "Temperature") is { } t and > 0) smart.TemperatureCelsius = (int)Math.Min(t, 255);
            smart.PowerOnHours = UN(rel, "PowerOnHours");
            if (UN(rel, "Wear") is { } wear) smart.WearLevelPercent = (int)Math.Min(wear, 100);
            var readErr = UN(rel, "ReadErrorsUncorrected");
            var writeErr = UN(rel, "WriteErrorsUncorrected");
            if (readErr is not null || writeErr is not null)
                smart.MediaErrors = (readErr ?? 0) + (writeErr ?? 0);
        }

        var errors = root.TryGetProperty("Errors", out var errArr) && errArr.ValueKind == JsonValueKind.Array
            ? errArr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => x.Length > 0).Distinct().ToList()
            : new List<string>();

        if (smart.FailurePredicted == true)
            smart.Note = "Windows predicts imminent failure for this device. Back up immediately.";
        else if (!HealthAssessor.HasAnyReading(smart) && errors.Count > 0)
        {
            // Nothing read because Windows refused the queries — not a device limitation.
            smart.ReadFailed = true;
            smart.Note = "Windows refused the SMART queries (run as Administrator?): " + string.Join(" · ", errors);
        }
        else if (!HealthAssessor.HasAnyReading(smart))
            smart.Note = "This device/controller does not expose SMART counters via Windows APIs.";
        smart.RawSource = json.Trim();
        return smart;
    }
}
