using System.Reflection;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;
using NeonDiskStudio.Operations;
using NeonDiskStudio.Storage;

namespace NeonDiskStudio.Cli;

/// <summary>
/// <c>nds</c> — headless, read-only companion to the GUI. It lists disks, exports
/// reports, reads health and prints the exact script of an operation
/// (<c>plan</c>). It never executes a disk operation: there is deliberately no
/// command for that, so the GUI's preview + typed-confirmation gate stays the
/// only way to change a disk.
/// </summary>
public static class CliApp
{
    public const int ExitOk = 0;
    public const int ExitError = 1;
    public const int ExitUsage = 2;
    public const int ExitHealthWarning = 3;
    public const int ExitHealthCritical = 4;

    public static string Version =>
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "1.0.0";

    public const string Usage = """
        nds — Neon Disk Studio command line (read-only)

        Usage:
          nds list                                 Table of all disks
          nds show <disk>                          Details of one disk and its partitions
          nds report [--format txt|csv|json] [--output FILE]
                                                   Full disk report (default: txt to stdout)
          nds health <disk>                        SMART health with assessment
          nds plan <operation> [options]           Print the exact DiskPart/PowerShell script an
                                                   operation would run — dry run, never executes
          nds version | help

        Plan operations and options:
          rescan
          online | offline | set-readonly | clear-readonly   --disk N
          clean | clean-all | convert-gpt | convert-mbr      --disk N
          initialize            --disk N [--style GPT|MBR]
          create-partition      --disk N [--size 50GB] [--letter E] [--fs NTFS] [--label NAME]
          delete-partition      --disk N --partition P
          delete-all-partitions --disk N
          extend                --disk N --partition P [--size 80GB]   (or --letter E)
          shrink                --disk N --partition P --size 40GB     (or --letter E)
          set-active            --disk N --partition P
          assign-letter         --disk N --partition P --letter E
          remove-letter         --letter E
          format                --letter E [--fs exFAT] [--label NAME] [--full]
          label                 --letter E --label NAME

        Exit codes: 0 ok · 1 error (incl. SMART could not be read) · 2 usage ·
                    3 health warning · 4 health critical
        On Linux, `nds health` needs smartctl (smartmontools) and usually root.
        """;

    private sealed class UsageException(string message) : Exception(message);

    public static async Task<int> RunAsync(
        string[] args, TextWriter stdout, TextWriter stderr,
        Func<IDiskDiscoveryService> discoveryFactory, CancellationToken ct = default)
    {
        if (args.Length == 0)
        {
            stderr.Write(Usage);
            return ExitUsage;
        }

        try
        {
            var command = args[0].ToLowerInvariant();
            var rest = args.Skip(1).ToArray();
            switch (command)
            {
                case "help" or "--help" or "-h" or "/?":
                    stdout.Write(Usage);
                    return ExitOk;
                case "version" or "--version":
                    stdout.WriteLine($"nds {Version}");
                    return ExitOk;
                case "list":
                    Parse(rest, [], [], maxPositional: 0);
                    return await ListAsync(stdout, discoveryFactory(), ct);
                case "show":
                {
                    var o = Parse(rest, [], [], maxPositional: 1);
                    var disk = await FindDiskAsync(discoveryFactory(), DiskArg(o), ct);
                    stdout.Write(DiskReportExporter.ToTxt([disk]));
                    return ExitOk;
                }
                case "report":
                    return await ReportAsync(Parse(rest, ["format", "output"], [], maxPositional: 0), stdout, discoveryFactory(), ct);
                case "health":
                    return await HealthAsync(Parse(rest, [], [], maxPositional: 1), stdout, discoveryFactory(), ct);
                case "plan":
                    return Plan(rest, stdout);
                default:
                    throw new UsageException($"Unknown command “{args[0]}”. Run `nds help`.");
            }
        }
        catch (UsageException ex)
        {
            stderr.WriteLine("Usage error: " + ex.Message);
            return ExitUsage;
        }
        catch (OperationCanceledException)
        {
            stderr.WriteLine("Cancelled.");
            return ExitError;
        }
        catch (Exception ex)
        {
            stderr.WriteLine("Error: " + ex.Message);
            return ExitError;
        }
    }

    // ---------- argument parsing ----------

    private sealed record Options(Dictionary<string, string> Values, HashSet<string> Switches, List<string> Positional);

    private static Options Parse(string[] args, string[] valueOptions, string[] switches, int maxPositional)
    {
        var o = new Options(new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), new());
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var name = a[2..];
                if (switches.Contains(name, StringComparer.OrdinalIgnoreCase))
                    o.Switches.Add(name);
                else if (valueOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length) throw new UsageException($"Option --{name} needs a value.");
                    if (!o.Values.TryAdd(name, args[++i])) throw new UsageException($"Option --{name} given twice.");
                }
                else throw new UsageException($"Unknown option “{a}”.");
            }
            else o.Positional.Add(a);
        }
        if (o.Positional.Count > maxPositional)
            throw new UsageException($"Unexpected argument “{o.Positional[maxPositional]}”.");
        return o;
    }

    private static int DiskArg(Options o)
    {
        if (o.Positional.Count == 0) throw new UsageException("Give a disk number (see `nds list`).");
        return ParseNumber(o.Positional[0], "disk");
    }

    private static int ParseNumber(string text, string what) =>
        int.TryParse(text, out var n) && n >= 0 ? n : throw new UsageException($"Invalid {what} number “{text}”.");

    // ---------- commands ----------

    private static async Task<PhysicalDisk> FindDiskAsync(IDiskDiscoveryService discovery, int number, CancellationToken ct)
    {
        var disks = await discovery.DiscoverAsync(ct);
        return disks.FirstOrDefault(d => d.Number == number)
               ?? throw new InvalidOperationException($"Disk {number} not found. Run `nds list` to see the disks.");
    }

    private static async Task<int> ListAsync(TextWriter stdout, IDiskDiscoveryService discovery, CancellationToken ct)
    {
        var disks = await discovery.DiscoverAsync(ct);
        if (disks.Count == 0)
        {
            stdout.WriteLine($"No disks found ({discovery.BackendName}).");
            return ExitOk;
        }

        var rows = new List<string[]> { new[] { "DISK", "SIZE", "STYLE", "BUS", "MEDIA", "PARTS", "MODEL", "FLAGS" } };
        rows.AddRange(disks.Select(d => new[]
        {
            d.Number.ToString(),
            SafetyPolicy.FormatBytes(d.SizeBytes),
            d.PartitionStyle.ToString(),
            d.BusType.ToString(),
            d.MediaType.Length > 0 ? d.MediaType : "-",
            d.Partitions.Count.ToString(),
            d.Model.Length > 0 ? d.Model : d.FriendlyName,
            Flags(d),
        }));
        var widths = Enumerable.Range(0, rows[0].Length).Select(c => rows.Max(r => r[c].Length)).ToArray();
        foreach (var r in rows)
            stdout.WriteLine(string.Join("  ", r.Select((cell, c) => c == r.Length - 1 ? cell : cell.PadRight(widths[c]))).TrimEnd());
        stdout.WriteLine();
        stdout.WriteLine($"{disks.Count} disk(s) · {discovery.BackendName}");
        return ExitOk;
    }

    private static string Flags(PhysicalDisk d)
    {
        var flags = new List<string>();
        if (d.IsSystem) flags.Add("system");
        if (d.IsBoot) flags.Add("boot");
        if (!d.IsOnline) flags.Add("offline");
        if (d.IsReadOnly) flags.Add("read-only");
        if (d.IsRemovable) flags.Add("removable");
        return flags.Count > 0 ? string.Join(",", flags) : "-";
    }

    private static async Task<int> ReportAsync(Options o, TextWriter stdout, IDiskDiscoveryService discovery, CancellationToken ct)
    {
        var format = o.Values.GetValueOrDefault("format", "txt").ToLowerInvariant();
        if (!DiskReportExporter.Formats.Contains(format))
            throw new UsageException($"Unknown format “{format}”. Use txt, csv or json.");
        var text = DiskReportExporter.Export(await discovery.DiscoverAsync(ct), format);
        if (o.Values.TryGetValue("output", out var path))
        {
            await File.WriteAllTextAsync(path, text, ct);
            stdout.WriteLine($"Report written to {Path.GetFullPath(path)}");
        }
        else stdout.Write(text);
        return ExitOk;
    }

    private static async Task<int> HealthAsync(Options o, TextWriter stdout, IDiskDiscoveryService discovery, CancellationToken ct)
    {
        var disk = await FindDiskAsync(discovery, DiskArg(o), ct);
        var s = discovery is IDeviceHealthService health
            ? await health.GetHealthAsync(disk, ct)
            : new SmartData { Status = HealthStatus.Unsupported, Note = "This backend does not read SMART data." };

        static string Val<T>(T? v, string suffix = "") where T : struct => v is null ? "not reported" : $"{v}{suffix}";
        stdout.WriteLine(disk.DisplayName + (disk.DevicePath.Length > 0 ? $" ({disk.DevicePath})" : ""));
        stdout.WriteLine($"  Status:               {s.Status}");
        if (s.Source.Length > 0) stdout.WriteLine($"  Source:               {s.Source}");
        stdout.WriteLine($"  Failure predicted:    {(s.FailurePredicted is null ? "not reported" : s.FailurePredicted.Value ? "YES" : "no")}");
        stdout.WriteLine($"  Temperature:          {Val(s.TemperatureCelsius, " °C")}");
        stdout.WriteLine($"  Power-on hours:       {Val(s.PowerOnHours)}");
        stdout.WriteLine($"  Power cycles:         {Val(s.PowerCycleCount)}");
        stdout.WriteLine($"  Wear (life used):     {Val(s.WearLevelPercent, " %")}");
        stdout.WriteLine($"  Reallocated sectors:  {Val(s.ReallocatedSectors)}");
        stdout.WriteLine($"  Pending sectors:      {Val(s.PendingSectors)}");
        stdout.WriteLine($"  Uncorrectable:        {Val(s.UncorrectableSectors)}");
        stdout.WriteLine($"  Media errors:         {Val(s.MediaErrors)}");
        foreach (var f in s.Findings) stdout.WriteLine($"  ! {f}");
        if (s.Note.Length > 0) stdout.WriteLine($"  Note: {s.Note}");

        return s.Status switch
        {
            HealthStatus.Critical => ExitHealthCritical,
            HealthStatus.Warning => ExitHealthWarning,
            // "Could not read" (no root, smartctl missing, timeout) is an error, not a verdict:
            // otherwise `nds health 0 || alert` would stay silent exactly when nobody looked.
            _ when s.ReadFailed => ExitError,
            _ => ExitOk,
        };
    }

    private static readonly Dictionary<string, OperationKind> PlanOperations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rescan"] = OperationKind.Rescan,
        ["online"] = OperationKind.OnlineDisk,
        ["offline"] = OperationKind.OfflineDisk,
        ["set-readonly"] = OperationKind.SetReadOnly,
        ["clear-readonly"] = OperationKind.ClearReadOnly,
        ["clean"] = OperationKind.Clean,
        ["clean-all"] = OperationKind.CleanAll,
        ["convert-gpt"] = OperationKind.ConvertGpt,
        ["convert-mbr"] = OperationKind.ConvertMbr,
        ["initialize"] = OperationKind.InitializeDisk,
        ["create-partition"] = OperationKind.CreatePartition,
        ["delete-partition"] = OperationKind.DeletePartition,
        ["delete-all-partitions"] = OperationKind.DeleteAllPartitions,
        ["extend"] = OperationKind.ExtendPartition,
        ["shrink"] = OperationKind.ShrinkPartition,
        ["set-active"] = OperationKind.SetActivePartition,
        ["assign-letter"] = OperationKind.AssignLetter,
        ["remove-letter"] = OperationKind.RemoveLetter,
        ["format"] = OperationKind.FormatVolume,
        ["label"] = OperationKind.ChangeLabel,
    };

    private static int Plan(string[] args, TextWriter stdout)
    {
        if (args.Length == 0)
            throw new UsageException("Name an operation, e.g. `nds plan clean --disk 2` (see `nds help`).");
        if (!PlanOperations.TryGetValue(args[0], out var kind))
            throw new UsageException($"Unknown operation “{args[0]}”. See `nds help` for the list.");

        var o = Parse(args.Skip(1).ToArray(), ["disk", "partition", "letter", "size", "fs", "label", "style"], ["full"], maxPositional: 0);
        var op = new PendingOperation
        {
            Kind = kind,
            Title = args[0],
            DiskNumber = o.Values.TryGetValue("disk", out var disk) ? ParseNumber(disk, "disk") : -1,
            PartitionNumber = o.Values.TryGetValue("partition", out var part) ? ParseNumber(part, "partition") : null,
        };
        if (o.Values.TryGetValue("letter", out var letter)) op.Parameters["letter"] = letter.ToUpperInvariant();
        if (o.Values.TryGetValue("size", out var size)) op.Parameters["size"] = size.ToUpperInvariant();
        if (o.Values.TryGetValue("style", out var style)) op.Parameters["style"] = style.ToUpperInvariant();
        if (kind is OperationKind.CreatePartition or OperationKind.FormatVolume)
        {
            var fs = o.Values.GetValueOrDefault("fs", "NTFS");
            // Canonical spelling (exFAT, ReFS…) so the post-check compares like with like.
            op.Parameters["filesystem"] = SafetyPolicy.SupportedFileSystems
                .FirstOrDefault(f => f.Equals(fs, StringComparison.OrdinalIgnoreCase)) ?? fs;
            op.Parameters["label"] = o.Values.GetValueOrDefault("label", "Volume");
        }
        else if (o.Values.TryGetValue("label", out var label))
            op.Parameters["label"] = label;
        if (kind == OperationKind.FormatVolume)
            op.Parameters["quick"] = o.Switches.Contains("full") ? "false" : "true";
        else if (o.Switches.Contains("full"))
            throw new UsageException("--full only applies to `format`.");

        if (!OperationPlanner.TryBuild(op, out var plan, out var error))
            throw new UsageException(error);

        var severity = SafetyPolicy.Classify(kind);
        stdout.WriteLine($"Operation:  {args[0]} ({kind})");
        stdout.WriteLine($"Severity:   {severity}" + (SafetyPolicy.RequiresTypedConfirmation(kind)
            ? $" — the app requires typing “{SafetyPolicy.TypedConfirmationPhrase}”"
            : ""));
        stdout.WriteLine();
        stdout.Write(plan!.Render());
        stdout.WriteLine();
        stdout.WriteLine("Dry run: nothing was executed. Neon Disk Studio runs these steps only after");
        stdout.WriteLine("preview and confirmation in the app, and reports success only if every step passes.");
        return ExitOk;
    }
}
