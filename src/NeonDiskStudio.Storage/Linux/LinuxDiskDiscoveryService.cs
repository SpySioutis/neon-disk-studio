using System.Text.Json;
using System.Text.RegularExpressions;
using NeonDiskStudio.Core.Health;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Storage.Linux;

/// <summary>
/// Linux block-device discovery (lsblk JSON + /sys/class/block) and SMART
/// health via smartctl. Used so the app can be built, run and demonstrated on
/// Linux; on Windows this backend is never used. Every value comes from the
/// kernel or the device — nothing is invented, and the backend never writes.
/// </summary>
public sealed class LinuxDiskDiscoveryService : IDiskDiscoveryService, IDeviceHealthService
{
    // smartctl usually lives in /usr/sbin, which is often not on a normal user's PATH.
    private static readonly string[] SbinDirectories = ["/usr/sbin", "/sbin", "/usr/local/sbin", "/usr/bin", "/bin"];
    private static readonly Regex SafeDevicePath = new(@"^/dev/[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant);

    private readonly IActivityLog _log;
    public LinuxDiskDiscoveryService(IActivityLog log) => _log = log;

    public string BackendName => "Linux block devices";
    public string BackendDetails => "lsblk JSON + /sys/class/block + smartctl (read-only backend: operations open as previews)";
    public bool SupportsPrivilegedOperations => false;

    public Task RescanAsync(CancellationToken ct = default)
    {
        _log.Info("Rescan requested (Linux backend is live; no rescan primitive — re-reading lsblk/sysfs).");
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default)
    {
        var lsblk = ProcessRunner.FindExecutable("lsblk", SbinDirectories)
            ?? throw new InvalidOperationException(
                "lsblk (util-linux) was not found. This read-only backend needs lsblk, which is standard on Linux but not available on macOS.");

        var run = await ProcessRunner.RunAsync(lsblk, "-J -b -O", timeoutMs: 30_000, ct: ct);
        if (run.ExitCode != 0 || string.IsNullOrWhiteSpace(run.StdOut))
        {
            var why = run.StdErr.Trim() is { Length: > 0 } err ? err : $"exit code {run.ExitCode}";
            _log.Error("lsblk failed", why);
            throw new InvalidOperationException("Linux discovery failed: lsblk " + why);
        }

        var disks = ParseLsblk(run.StdOut);
        EnrichFromSysfs(disks);
        return disks;
    }

    // ---------- lsblk parsing ----------

    private static string S(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            _ => v.GetRawText(),
        };
    }

    private static ulong? U(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetUInt64(out var u)) return u;
        if (v.ValueKind == JsonValueKind.String && ulong.TryParse(v.GetString(), out var s)) return s;
        return null;
    }

    // lsblk ≥ 2.33 emits real JSON booleans; older versions emit "0"/"1".
    private static bool Flag(JsonElement e, string name) => S(e, name) is "1" or "true";

    private static string MountPointOf(JsonElement e)
    {
        if (e.TryGetProperty("mountpoints", out var mps) && mps.ValueKind == JsonValueKind.Array)
        {
            var all = mps.EnumerateArray()
                .Where(m => m.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(m.GetString()))
                .Select(m => m.GetString()!)
                .ToList();
            if (all.Count > 0) return string.Join(", ", all);
        }
        return S(e, "mountpoint");
    }

    /// <summary>The node itself if mounted, else its first mounted descendant (e.g. LUKS → ext4).</summary>
    private static JsonElement? MountedNode(JsonElement e)
    {
        if (MountPointOf(e).Length > 0) return e;
        if (e.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
            foreach (var k in kids.EnumerateArray())
                if (MountedNode(k) is { } found) return found;
        return null;
    }

    private static void ApplyUsage(PartitionInfo part, JsonElement node)
    {
        var mounted = MountedNode(node);
        if (mounted is not { } m) return;
        part.MountPoint = MountPointOf(m);
        part.VolumeSizeBytes = U(m, "fssize");
        part.VolumeFreeBytes = U(m, "fsavail");
        if (string.IsNullOrEmpty(part.FileSystem)) part.FileSystem = S(m, "fstype");
    }

    private static BusType ParseBus(string tran, string name) => tran.ToLowerInvariant() switch
    {
        "usb" => BusType.USB,
        "sata" => BusType.SATA,
        "ata" => BusType.IDE,
        "nvme" => BusType.NVMe,
        "sas" => BusType.SAS,
        "mmc" => BusType.SD,
        "fc" => BusType.Fibre,
        _ when name.StartsWith("nvme", StringComparison.Ordinal) => BusType.NVMe,
        _ when name.StartsWith("mmcblk", StringComparison.Ordinal) => BusType.SD,
        _ when name.StartsWith("vd", StringComparison.Ordinal) || name.StartsWith("xvd", StringComparison.Ordinal) => BusType.Virtual,
        _ => BusType.Unknown,
    };

    public static IReadOnlyList<PhysicalDisk> ParseLsblk(string json)
    {
        var disks = new List<PhysicalDisk>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("blockdevices", out var devs) || devs.ValueKind != JsonValueKind.Array)
            return disks;

        int n = 0;
        foreach (var d in devs.EnumerateArray())
        {
            if (S(d, "type") != "disk") continue;
            var name = S(d, "name");
            var model = S(d, "model").Trim();
            var size = U(d, "size") ?? 0;
            var disk = new PhysicalDisk
            {
                // Linux has no disk numbers: this is the position in lsblk order, display-only.
                Number = n++,
                DevicePath = S(d, "path") is { Length: > 0 } path ? path : "/dev/" + name,
                UniqueId = S(d, "wwn").Trim(),
                FriendlyName = model.Length > 0 ? $"{name} ({model})" : name,
                Model = model,
                Manufacturer = S(d, "vendor").Trim(),
                SerialNumber = S(d, "serial").Trim(),
                FirmwareVersion = S(d, "rev").Trim(),
                SizeBytes = size,
                BusType = ParseBus(S(d, "tran"), name),
                MediaType = d.TryGetProperty("rota", out _) ? (Flag(d, "rota") ? "HDD" : "SSD") : "",
                IsOnline = true,
                IsReadOnly = Flag(d, "ro"),
                IsRemovable = Flag(d, "rm") || Flag(d, "hotplug"),
                PartitionStyle = S(d, "pttype") switch
                {
                    "gpt" => PartitionStyle.GPT,
                    "dos" => PartitionStyle.MBR,
                    _ => PartitionStyle.Unknown,
                },
                OperationalStatus = S(d, "state"),
                SectorSize = (int)(U(d, "log-sec") ?? 512),
                PhysicalSectorSize = (int)(U(d, "phy-sec") ?? 512),
                // Not loaded yet (Unknown): the Health page queries smartctl on demand.
                Smart = new SmartData(),
            };

            ulong allocated = 0;
            var children = d.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array
                ? kids.EnumerateArray().ToList()
                : new List<JsonElement>();
            int pn = 1;
            foreach (var c in children.Where(c => S(c, "type") == "part"))
            {
                var csize = U(c, "size") ?? 0;
                allocated += csize;
                var part = new PartitionInfo
                {
                    Number = U(c, "partn") is { } partn and > 0 ? (int)partn : pn,
                    Type = S(c, "parttypename") is { Length: > 0 } typeName ? typeName : "part",
                    FileSystem = S(c, "fstype"),
                    Label = S(c, "label"),
                    GptName = S(c, "partlabel"),
                    SizeBytes = csize,
                    // lsblk START is in 512-byte units regardless of the logical sector size.
                    OffsetBytes = (U(c, "start") ?? 0) * 512,
                    DevicePath = S(c, "path") is { Length: > 0 } cpath ? cpath : "/dev/" + S(c, "name"),
                    IsReadOnly = Flag(c, "ro"),
                };
                ApplyUsage(part, c);
                disk.Partitions.Add(part);
                pn++;
            }

            // No partition table, but the whole disk is in use (filesystem, LVM PV, LUKS…):
            // show it as one entry so the disk is not mistaken for empty. Number 0 = not a
            // real partition, so partition actions refuse it.
            if (disk.Partitions.Count == 0 && (S(d, "fstype").Length > 0 || children.Count > 0))
            {
                var usage = new PartitionInfo
                {
                    Number = 0,
                    Type = children.Count > 0
                        ? "Whole disk (" + string.Join(", ", children.Select(c => S(c, "type")).Distinct()) + ")"
                        : "Whole disk (no partition table)",
                    FileSystem = S(d, "fstype"),
                    Label = S(d, "label"),
                    SizeBytes = size,
                    DevicePath = disk.DevicePath,
                };
                ApplyUsage(usage, d);
                disk.Partitions.Add(usage);
                allocated = size;
            }

            disk.AllocatedBytes = Math.Min(allocated, size);
            disks.Add(disk);
        }
        return disks;
    }

    /// <summary>
    /// sysfs is authoritative for partition numbers (older lsblk has no PARTN, and the
    /// positional fallback misnumbers GPT gaps and MBR logical partitions) and fills
    /// in offsets where lsblk has no START column.
    /// </summary>
    private void EnrichFromSysfs(IEnumerable<PhysicalDisk> disks)
    {
        foreach (var p in disks.SelectMany(d => d.Partitions).Where(p => p.Number > 0 && p.DevicePath.Length > 0))
        {
            var node = Path.Combine("/sys/class/block", Path.GetFileName(p.DevicePath));
            try
            {
                if (ReadSysfsNumber(Path.Combine(node, "partition")) is { } number and > 0 and <= int.MaxValue)
                    p.Number = (int)number;
                if (p.OffsetBytes == 0 && ReadSysfsNumber(Path.Combine(node, "start")) is { } sectors)
                    p.OffsetBytes = sectors * 512;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warning("Could not read partition details from sysfs", node + ": " + ex.Message);
            }
        }
    }

    private static ulong? ReadSysfsNumber(string file) =>
        File.Exists(file) && ulong.TryParse(File.ReadAllText(file).Trim(), out var value) ? value : null;

    // ---------- SMART via smartctl ----------

    public async Task<SmartData> GetHealthAsync(PhysicalDisk disk, CancellationToken ct = default)
    {
        if (!SafeDevicePath.IsMatch(disk.DevicePath))
            return Unreported($"No usable device path for this disk (“{disk.DevicePath}”).");

        var smartctl = ProcessRunner.FindExecutable("smartctl", SbinDirectories);
        if (smartctl is null)
            return Unreported("smartctl (smartmontools 7.0 or newer) is not installed — install it (e.g. `sudo apt install smartmontools`) to read SMART data on Linux.");

        // -j: JSON (smartmontools ≥ 7.0); -a: all SMART info. Read-only.
        var run = await ProcessRunner.RunAsync(smartctl, $"-j -a {disk.DevicePath}", timeoutMs: 30_000, ct: ct);
        if (run.TimedOut)
            return Unreported("smartctl timed out while reading this device.");
        if (string.IsNullOrWhiteSpace(run.StdOut) && run.StdErr.Trim() is { Length: > 0 } startError)
            return Unreported("smartctl could not be run: " + startError);
        var smart = ParseSmartctlJson(run.StdOut, run.ExitCode, disk.DevicePath);
        return HealthAssessor.Apply(smart, disk.IsRotational);
    }

    /// <summary>The health query itself failed (tool missing, path refused, timeout).</summary>
    private static SmartData Unreported(string note) =>
        new() { IsSupported = false, Status = HealthStatus.Unsupported, Note = note, Source = "smartctl", ReadFailed = true };

    /// <summary>
    /// Parses <c>smartctl -j -a</c> output (ATA and NVMe). smartctl's exit status
    /// is a bit mask: bits 0–1 mean the device could not be read at all; bit 3
    /// (“DISK FAILING”) and bit 4 (pre-failure attribute at/below threshold) are
    /// failure verdicts even when <c>smart_status</c> is missing (common behind
    /// USB bridges); higher bits only flag history, so readings are still parsed.
    /// Missing readings stay null. The caller applies <see cref="HealthAssessor"/>.
    /// </summary>
    public static SmartData ParseSmartctlJson(string json, int processExitCode, string devicePath = "")
    {
        var s = new SmartData { Source = "smartctl" };
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "null" : json);
        }
        catch (JsonException)
        {
            s.Note = "smartctl did not return JSON — smartmontools 7.0 or newer is required.";
            s.ReadFailed = true;
            return s;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                s.Note = "smartctl returned no data for this device.";
                s.ReadFailed = true;
                return s;
            }

            int exitStatus = processExitCode;
            var errors = new List<string>();
            if (root.TryGetProperty("smartctl", out var sc) && sc.ValueKind == JsonValueKind.Object)
            {
                if (sc.TryGetProperty("version", out var ver) && ver.ValueKind == JsonValueKind.Array)
                    s.Source = "smartctl " + string.Join(".", ver.EnumerateArray().Select(v => v.GetRawText()));
                if (sc.TryGetProperty("exit_status", out var es) && es.TryGetInt32(out var e))
                    exitStatus = e;
                if (sc.TryGetProperty("messages", out var msgs) && msgs.ValueKind == JsonValueKind.Array)
                    errors.AddRange(msgs.EnumerateArray()
                        .Where(m => S(m, "severity") == "error")
                        .Select(m => S(m, "string"))
                        .Where(m => m.Length > 0));
            }

            if (exitStatus < 0 || (exitStatus & 0x03) != 0)
            {
                var msg = errors.FirstOrDefault() ?? $"smartctl exit status {exitStatus}";
                s.Note = msg.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ||
                         msg.Contains("Operation not permitted", StringComparison.OrdinalIgnoreCase)
                    ? $"Reading SMART on Linux needs root: run `sudo smartctl -a {devicePath}` or `sudo nds health <disk>`. ({msg})"
                    : $"smartctl could not read this device: {msg}";
                s.ReadFailed = true;
                return s;
            }

            if (root.TryGetProperty("smart_status", out var st) && st.ValueKind == JsonValueKind.Object &&
                st.TryGetProperty("passed", out var passed) && passed.ValueKind is JsonValueKind.True or JsonValueKind.False)
                s.FailurePredicted = passed.ValueKind == JsonValueKind.False;
            if ((exitStatus & 0x08) != 0)
                s.FailurePredicted = true; // "SMART status check returned DISK FAILING"

            if (root.TryGetProperty("temperature", out var temp) && temp.ValueKind == JsonValueKind.Object &&
                temp.TryGetProperty("current", out var cur) && cur.TryGetInt32(out var c) && c > 0)
                s.TemperatureCelsius = c;

            if (root.TryGetProperty("power_on_time", out var pot) && pot.ValueKind == JsonValueKind.Object)
                s.PowerOnHours = U(pot, "hours");
            s.PowerCycleCount = U(root, "power_cycle_count");

            if (root.TryGetProperty("ata_smart_attributes", out var ata) && ata.ValueKind == JsonValueKind.Object &&
                ata.TryGetProperty("table", out var table) && table.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in table.EnumerateArray())
                {
                    if (!a.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out var id)) continue;
                    if (S(a, "when_failed") == "now")
                        s.FailingAttributes.Add(S(a, "name") is { Length: > 0 } attrName ? $"{attrName} (#{id})" : $"#{id}");
                    ulong? raw = a.TryGetProperty("raw", out var r) && r.ValueKind == JsonValueKind.Object ? U(r, "value") : null;
                    switch (id)
                    {
                        case 5: s.ReallocatedSectors = raw; break;
                        case 197: s.PendingSectors = raw; break;
                        case 198: s.UncorrectableSectors = raw; break;
                    }
                }
            }

            if (root.TryGetProperty("nvme_smart_health_information_log", out var nv) && nv.ValueKind == JsonValueKind.Object)
            {
                if (nv.TryGetProperty("critical_warning", out var cw) && cw.TryGetInt32(out var cwv)) s.CriticalWarning = cwv;
                if (nv.TryGetProperty("percentage_used", out var pu) && pu.TryGetInt32(out var puv)) s.WearLevelPercent = puv;
                s.MediaErrors = U(nv, "media_errors");
                if (s.TemperatureCelsius is null && nv.TryGetProperty("temperature", out var nt) && nt.TryGetInt32(out var ntv) && ntv > 0)
                    s.TemperatureCelsius = ntv;
                s.PowerOnHours ??= U(nv, "power_on_hours");
                s.PowerCycleCount ??= U(nv, "power_cycles");
            }

            if ((exitStatus & 0x10) != 0 && s.FailingAttributes.Count == 0)
                s.FailingAttributes.Add("a pre-failure attribute (reported by smartctl's exit status)");

            if (!HealthAssessor.HasAnyReading(s))
                s.Note = errors.FirstOrDefault() ?? "The device returned no SMART readings (common for USB bridges and SD cards).";
            s.RawSource = json.Trim();
        }
        return s;
    }
}
