using System.Text.Json;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Cli;
using NeonDiskStudio.Core.Localization;
using NeonDiskStudio.Core.Formatting;
using NeonDiskStudio.Core.Health;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;
using NeonDiskStudio.Core.Settings;
using NeonDiskStudio.Operations;
using NeonDiskStudio.Storage;
using NeonDiskStudio.Storage.Linux;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Tests;

internal sealed class AssertionException(string message) : Exception(message);

internal static class Assert
{
    public static void True(bool cond, string what)
    {
        if (!cond) throw new AssertionException(what);
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new AssertionException($"{what} (expected {expected}, got {actual})");
    }

    public static void Contains(string needle, string haystack, string what)
    {
        if (!haystack.Contains(needle, StringComparison.Ordinal))
            throw new AssertionException($"{what} (missing “{needle}”)");
    }
}

/// <summary>Fixed disks for CLI tests: one system SSD, one USB stick with a Warning health state.</summary>
internal sealed class FakeDiscovery(Func<PhysicalDisk, SmartData>? health = null) : IDiskDiscoveryService, IDeviceHealthService
{
    public string BackendName => "Fake backend";
    public string BackendDetails => "test fixture";
    public bool SupportsPrivilegedOperations => false;
    public Task RescanAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PhysicalDisk>>(
        [
            new PhysicalDisk
            {
                Number = 0, FriendlyName = "Samsung SSD", Model = "Samsung SSD 980", SerialNumber = "S0SYS",
                SizeBytes = 500_000_000_000, AllocatedBytes = 500_000_000_000, PartitionStyle = PartitionStyle.GPT,
                BusType = BusType.NVMe, MediaType = "SSD", IsOnline = true, IsSystem = true, IsBoot = true,
                Partitions = { new PartitionInfo { Number = 1, FileSystem = "NTFS", DriveLetter = 'C', Label = "Windows",
                    SizeBytes = 499_000_000_000, OffsetBytes = 1_048_576, VolumeSizeBytes = 499_000_000_000, VolumeFreeBytes = 99_800_000_000 } },
            },
            new PhysicalDisk
            {
                Number = 1, FriendlyName = "USB Stick", Model = "Ultra", SerialNumber = "USB123",
                SizeBytes = 64_000_000_000, AllocatedBytes = 63_000_000_000, PartitionStyle = PartitionStyle.MBR,
                BusType = BusType.USB, IsOnline = true, IsRemovable = true,
                Partitions = { new PartitionInfo { Number = 1, FileSystem = "exFAT", DriveLetter = 'E', Label = "=SUM(A1)",
                    SizeBytes = 63_000_000_000, OffsetBytes = 1_048_576 } },
            },
        ]);

    // Completes synchronously on purpose (like the Linux backend's early returns).
    public Task<SmartData> GetHealthAsync(PhysicalDisk disk, CancellationToken ct = default) =>
        Task.FromResult(health?.Invoke(disk) ??
            HealthAssessor.Apply(new SmartData { TemperatureCelsius = 40, ReallocatedSectors = disk.Number == 1 ? 12UL : 0UL }, disk.IsRotational));
}

/// <summary>Discovery whose disk list the test changes between scans (hot-plug, renumbering).</summary>
internal sealed class ScriptedDiscovery : IDiskDiscoveryService
{
    public List<PhysicalDisk> Disks { get; set; } = new();
    public string BackendName => "Scripted backend";
    public string BackendDetails => "test fixture";
    public bool SupportsPrivilegedOperations => false;
    public Task RescanAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task<IReadOnlyList<PhysicalDisk>> DiscoverAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<PhysicalDisk>>(Disks.ToList());

    // Numbers 97/98 never exist on a real machine: even a bug that let an operation
    // through could not touch a real disk (and these tests do not run on Windows).
    public static PhysicalDisk Stick(int number, string id, bool system = false) => new()
    {
        Number = number, UniqueId = id, SizeBytes = 64_000_000_000, Model = "Stick " + id,
        IsOnline = true, IsSystem = system, IsBoot = system, PartitionStyle = PartitionStyle.MBR,
    };
}

internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    private static async Task Test(string name, Func<Task> body)
    {
        try
        {
            await body();
            _passed++;
            Console.WriteLine("PASS: " + name);
        }
        catch (Exception ex)
        {
            Failures.Add($"{name}: {ex.Message}");
            Console.WriteLine($"FAIL: {name} — {(ex is AssertionException ? ex.Message : ex.ToString())}");
        }
    }

    private static Task Test(string name, Action body) => Test(name, () => { body(); return Task.CompletedTask; });

    private static async Task<(int Code, string Out, string Err)> Cli(params string[] args) =>
        await CliWith(() => new FakeDiscovery(), args);

    private static async Task<(int Code, string Out, string Err)> CliWith(Func<IDiskDiscoveryService> discovery, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await CliApp.RunAsync(args, o, e, discovery);
        return (code, o.ToString(), e.ToString());
    }

    private static async Task<int> Main()
    {
        await SafetyTests();
        await PlannerTests();
        await DiskPartTests();
        await WindowsParserTests();
        await LinuxParserTests();
        await HealthTests();
        await SettingsTests();
        await ExportTests();
        await CliTests();
        await IdentityAndRobustnessTests();
        await ViewModelTests();
        await LiveSmokeTests();

        Console.WriteLine();
        if (Failures.Count == 0)
        {
            Console.WriteLine($"All tests passed ({_passed}).");
            return 0;
        }
        Console.Error.WriteLine($"{Failures.Count} test(s) FAILED, {_passed} passed:");
        foreach (var f in Failures) Console.Error.WriteLine("  - " + f);
        return 1;
    }

    // ---------------------------------------------------------------- safety

    private static async Task SafetyTests()
    {
        await Test("destructive kinds need the typed phrase", () =>
        {
            Assert.True(SafetyPolicy.RequiresTypedConfirmation(OperationKind.Clean), "clean");
            Assert.True(SafetyPolicy.RequiresTypedConfirmation(OperationKind.FormatVolume), "format");
            Assert.True(SafetyPolicy.RequiresTypedConfirmation(OperationKind.CleanAll), "clean all");
            Assert.True(!SafetyPolicy.RequiresTypedConfirmation(OperationKind.Rescan), "rescan needs none");
            Assert.Equal("ERASE DISK", SafetyPolicy.TypedConfirmationPhrase, "phrase");
            // Pinned explicitly (RequiresTypedConfirmation is derived from Classify, so
            // only a fixed list can catch an accidental reclassification).
            OperationKind[] destructive =
            [
                OperationKind.Clean, OperationKind.CleanAll, OperationKind.FormatVolume, OperationKind.DeletePartition,
                OperationKind.DeleteAllPartitions, OperationKind.ConvertMbr, OperationKind.ConvertGpt,
                OperationKind.ShrinkPartition, OperationKind.InitializeDisk,
            ];
            foreach (var kind in Enum.GetValues<OperationKind>())
                Assert.Equal(destructive.Contains(kind), SafetyPolicy.RequiresTypedConfirmation(kind), $"{kind} typed confirmation");
            Assert.Equal(OperationSeverity.Catastrophic, SafetyPolicy.Classify(OperationKind.CleanAll), "clean all catastrophic");
        });

        await Test("system/boot disks blocked unless acknowledged; null target blocked", () =>
        {
            var sys = new PhysicalDisk { Number = 0, IsSystem = true, IsBoot = true };
            Assert.True(!SafetyPolicy.ValidateTarget(sys, OperationKind.Clean).Allowed, "system disk blocked for clean");
            Assert.True(!SafetyPolicy.ValidateTarget(null, OperationKind.FormatVolume).Allowed, "null target blocked");
            Assert.True(SafetyPolicy.ValidateTarget(new PhysicalDisk { Number = 2 }, OperationKind.Clean).Allowed, "explicit data disk allowed");
            Assert.True(!SafetyPolicy.ValidateTarget(new PhysicalDisk { Number = 1, IsBoot = true }, OperationKind.FormatVolume).Allowed, "boot disk blocked");
            Assert.True(SafetyPolicy.ValidateTarget(sys, OperationKind.Clean, userAcknowledgedSystemDisk: true).Allowed, "acknowledged system disk allowed");
        });

        await Test("parameter whitelist rejects script injection", () =>
        {
            Assert.True(SafetyPolicy.IsValidSizeText("50GB") && SafetyPolicy.IsValidSizeText("1.5tb") && SafetyPolicy.IsValidSizeText("500MB"), "valid sizes");
            Assert.True(!SafetyPolicy.IsValidSizeText("50GB; Remove-Item C:\\") && !SafetyPolicy.IsValidSizeText("50") && !SafetyPolicy.IsValidSizeText("50GB\n"), "bad sizes");
            Assert.True(SafetyPolicy.IsValidDriveLetter("e") && !SafetyPolicy.IsValidDriveLetter("1") && !SafetyPolicy.IsValidDriveLetter("EF"), "letters");
            Assert.True(!SafetyPolicy.IsValidFileSystem("NTFS -Force; rm"), "filesystem whitelist");
            Assert.True(!SafetyPolicy.IsValidSizeText("\uFF15GB") && !SafetyPolicy.IsValidSizeText("5\u212AB"), "full-width digit / Kelvin sign refused");
            Assert.True(!SafetyPolicy.IsValidDriveLetter("\u017F") && !SafetyPolicy.IsValidDriveLetter("\u00C9"), "non-ASCII letters refused");
            Assert.True(SafetyPolicy.TryParseSizeBytes("1.5GB", out var b15) && b15 == 1_610_612_736, "1.5GB = 1.5 GiB");
            Assert.True(!SafetyPolicy.TryParseSizeBytes("999999999TB", out _), "overflowing size refused, not thrown");
            var badCreate = new PendingOperation
            {
                Kind = OperationKind.CreatePartition, DiskNumber = 2,
                Parameters = new() { ["size"] = "1GB$(Clear-Disk)", ["filesystem"] = "NTFS", ["label"] = "x" },
            };
            Assert.True(!SafetyPolicy.ValidateParameters(badCreate).Valid, "injected size refused");
            Assert.True(!SafetyPolicy.ValidateParameters(new PendingOperation { Kind = OperationKind.Clean, DiskNumber = -1 }).Valid, "clean without disk");
            Assert.True(!SafetyPolicy.ValidateParameters(new PendingOperation { Kind = OperationKind.DeletePartition, DiskNumber = 2 }).Valid, "delete without partition");
            Assert.True(SafetyPolicy.ValidateParameters(OperationBuilder.Format('E', "exFAT", "MY USB", quick: true)).Valid, "valid format");
        });

        await Test("PowerShell quoting doubles straight and typographic quotes", () =>
        {
            Assert.Equal("'Bob''s'", DiskOperationEngine.PsQuote("Bob's"), "straight");
            foreach (var q in new[] { '\u2018', '\u2019', '\u201A', '\u201B' })
                Assert.Equal($"'a{q}{q}b'", DiskOperationEngine.PsQuote($"a{q}b"), $"typographic U+{(int)q:X4}");
        });

        await Test("format consequences name the target volume", () =>
        {
            var op = OperationBuilder.Format('E', "exFAT", "USB", quick: false);
            var text = SafetyPolicy.DescribeConsequences(op, new PhysicalDisk { Number = 1, FriendlyName = "Stick" });
            Assert.Contains("Volume E:", text, "letter named");
            Assert.Contains("FULLY formatted", text, "full format stated");
        });
    }

    // ---------------------------------------------------------------- planner (feature 1)

    private static PendingOperation Op(OperationKind kind, int disk = 2, int? part = null, params (string, string)[] p)
    {
        var op = new PendingOperation { Kind = kind, DiskNumber = disk, PartitionNumber = part };
        foreach (var (k, v) in p) op.Parameters[k] = v;
        return op;
    }

    private static OperationPlan Plan(PendingOperation op)
    {
        Assert.True(OperationPlanner.TryBuild(op, out var plan, out var error), $"{op.Kind} plan builds ({error})");
        return plan!;
    }

    private static async Task PlannerTests()
    {
        await Test("every supported operation has a plan; PowerShell steps carry the preamble", () =>
        {
            var samples = new[]
            {
                Op(OperationKind.Rescan, -1), Op(OperationKind.OnlineDisk), Op(OperationKind.OfflineDisk),
                Op(OperationKind.SetReadOnly), Op(OperationKind.ClearReadOnly), Op(OperationKind.Clean), Op(OperationKind.CleanAll),
                Op(OperationKind.ConvertGpt), Op(OperationKind.ConvertMbr), Op(OperationKind.InitializeDisk, p: ("style", "MBR")),
                Op(OperationKind.CreatePartition, p: [("filesystem", "NTFS"), ("label", "Data")]),
                Op(OperationKind.DeletePartition, part: 3), Op(OperationKind.DeleteAllPartitions),
                Op(OperationKind.ExtendPartition, part: 2), Op(OperationKind.ShrinkPartition, part: 2, p: ("size", "40GB")),
                Op(OperationKind.SetActivePartition, part: 1), Op(OperationKind.AssignLetter, part: 1, p: ("letter", "F")),
                Op(OperationKind.RemoveLetter, part: 1, p: ("letter", "F")),
                Op(OperationKind.FormatVolume, -1, p: [("letter", "E"), ("filesystem", "exFAT"), ("label", "USB"), ("quick", "true")]),
                Op(OperationKind.ChangeLabel, -1, p: [("letter", "E"), ("label", "New")]),
            };
            var covered = new HashSet<OperationKind>();
            foreach (var op in samples)
            {
                var plan = Plan(op);
                covered.Add(op.Kind);
                Assert.True(plan.Steps.Count > 0 && plan.SuccessMessage.Length > 0, $"{op.Kind} has steps");
                foreach (var step in plan.Steps.Where(s => s.Tool == ScriptTool.PowerShell))
                    Assert.True(step.Script.StartsWith(OperationPlanner.PowerShellPreamble, StringComparison.Ordinal), $"{op.Kind} preamble");
            }
            foreach (var kind in Enum.GetValues<OperationKind>().Except([OperationKind.None, OperationKind.SetVolumeAttributes]))
                Assert.True(covered.Contains(kind), $"{kind} covered by the sample list");
        });

        await Test("clean = DiskPart step + locale-independent PowerShell verification", () =>
        {
            var plan = Plan(Op(OperationKind.Clean));
            Assert.Equal(2, plan.Steps.Count, "two steps");
            Assert.True(plan.Steps[0].Tool == ScriptTool.DiskPart && plan.Steps[0].Script == "select disk 2\nclean\n", "exact DiskPart script");
            Assert.True(plan.Steps[0].Check == StepCheck.DiskPartNoErrors, "DiskPart step does not depend on English words");
            Assert.Contains("Get-Partition -DiskNumber 2", plan.Steps[1].Script, "verify step re-queries");
            Assert.Contains("── Step 1 of 2", plan.Render(), "render lists steps");
            foreach (var kind in new[] { OperationKind.CleanAll, OperationKind.ConvertGpt, OperationKind.ConvertMbr, OperationKind.SetActivePartition })
            {
                var p = Plan(Op(kind, part: 1));
                Assert.True(p.Steps[0].Tool == ScriptTool.DiskPart && p.Steps[^1].Tool == ScriptTool.PowerShell, $"{kind} DiskPart then verify");
            }
        });

        await Test("format/create scripts: quoting, flags, defaults", () =>
        {
            var full = Plan(Op(OperationKind.FormatVolume, -1, p: [("letter", "e"), ("filesystem", "exFAT"), ("label", "Bob\u2019s USB"), ("quick", "false")]));
            Assert.Contains("-DriveLetter E", full.Steps[0].Script, "letter upper-cased");
            Assert.Contains("'Bob\u2019\u2019s USB'", full.Steps[0].Script, "label quoted");
            Assert.Contains(" -Full ", full.Steps[0].Script, "full flag");
            var quick = Plan(Op(OperationKind.FormatVolume, -1, p: [("letter", "E"), ("filesystem", "NTFS"), ("label", "X"), ("quick", "true")]));
            Assert.True(!quick.Steps[0].Script.Contains("-Full"), "quick has no -Full");
            var create = Plan(Op(OperationKind.CreatePartition, p: [("filesystem", "NTFS"), ("label", "Data")]));
            Assert.Contains("-UseMaximumSize -AssignDriveLetter", create.Steps[0].Script, "max size + auto letter");
            var extend = Plan(Op(OperationKind.ExtendPartition, part: 2));
            Assert.Contains("Get-PartitionSupportedSize -DiskNumber 2 -PartitionNumber 2", extend.Steps[0].Script, "extend to max via supported size");
        });

        await Test("planner refuses invalid or unsupported operations", () =>
        {
            Assert.True(!OperationPlanner.TryBuild(Op(OperationKind.RemoveLetter, part: 1), out _, out var e1) && e1.Contains("no drive letter"), "remove letter without letter");
            Assert.True(!OperationPlanner.TryBuild(Op(OperationKind.SetVolumeAttributes), out _, out _), "unsupported kind");
            Assert.True(!OperationPlanner.TryBuild(Op(OperationKind.ShrinkPartition, part: 1, p: ("size", "40GB; Format-Volume C")), out var plan, out _) && plan is null, "injection refused, no plan");
        });
    }

    // ---------------------------------------------------------------- DiskPart output

    private static async Task DiskPartTests()
    {
        await Test("DiskPart success detection never reports success on errors", () =>
        {
            Assert.True(!DiskOperationEngine.DiskPartSucceeded(new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart succeeded.", StdErr = "Access is denied" }), "access denied");
            Assert.True(!DiskOperationEngine.DiskPartSucceeded(new ProcessRunResult { ExitCode = 1, StdOut = "DiskPart succeeded." }), "non-zero exit");
            Assert.True(DiskOperationEngine.DiskPartSucceeded(new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart successfully converted the selected disk to GPT format." }), "convert ok");
            Assert.True(DiskOperationEngine.DiskPartSucceeded(new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart marked the current partition as active." }, "marked"), "marker");
            Assert.True(!DiskOperationEngine.DiskPartSucceeded(new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart succeeded.", TimedOut = true }), "timeout");
        });

        await Test("localized DiskPart output: exit 0 + no error marker is enough when a re-query follows", () =>
        {
            var greek = new ProcessRunResult { ExitCode = 0, StdOut = "Το DiskPart καθάρισε με επιτυχία τον δίσκο." };
            Assert.True(!DiskOperationEngine.DiskPartSucceeded(greek), "English-only check rejects localized success");
            Assert.True(DiskOperationEngine.DiskPartReportedNoErrors(greek), "no-errors check accepts it");
            Assert.True(!DiskOperationEngine.DiskPartReportedNoErrors(new ProcessRunResult { ExitCode = 5, StdOut = "…" }), "non-zero exit still fails");
        });

        await Test("engine refuses an invalid target before executing (safe on any OS)", async () =>
        {
            var engine = new DiskOperationEngine(new ActivityLog(logDirectory: null));
            var r = await engine.ExecuteAsync(new PendingOperation { Kind = OperationKind.Clean, DiskNumber = -1, Title = "t", Description = "t" });
            Assert.True(!r.Success && r.Message.StartsWith("Refused", StringComparison.Ordinal), "refused");
        });
    }

    // ---------------------------------------------------------------- Windows parser (feature 2)

    private static async Task WindowsParserTests()
    {
        await Test("Windows discovery JSON (names)", () =>
        {
            var json = """
                {"Disks":[{"Number":1,"FriendlyName":"USB Drive","Manufacturer":"SanDisk","Model":"Ultra","SerialNumber":"ABC123","FirmwareVersion":"1.0","Size":64000000000,"AllocatedSize":63000000000,"PartitionStyle":"GPT","BusType":"USB","OperationalStatus":"Online","IsOffline":false,"IsReadOnly":false,"IsSystem":false,"IsBoot":false,"IsClustered":false}],
                 "Partitions":[{"DiskNumber":1,"PartitionNumber":1,"Type":"Basic","DriveLetter":"E","Size":63000000000,"Offset":1048576,"IsActive":false,"IsBoot":false,"IsSystem":false,"IsHidden":false,"GptType":"00000000-0000-0000-0000-000000000000","IsReadOnly":false}],
                 "Volumes":[{"UniqueId":"\\\\?\\Volume{33333333-3333-3333-3333-333333333333}\\","DriveLetter":"E","FileSystemLabel":"STICK","FileSystem":"exFAT","Size":62999000000,"SizeRemaining":12999000000}],
                 "Drives":[]}
                """;
            var d = WindowsDiskDiscoveryService.ParseDiscoveryJson(json).Single();
            Assert.True(d.Manufacturer == "SanDisk" && d.SerialNumber == "ABC123", "identity");
            Assert.True(d.BusType == BusType.USB && d.IsRemovable && d.PartitionStyle == PartitionStyle.GPT, "bus/style");
            Assert.Equal(@"\\.\PHYSICALDRIVE1", d.DevicePath, "device path");
            var p = d.Partitions.Single();
            Assert.Equal('E', p.DriveLetter, "letter");
            Assert.True(p.FileSystem == "exFAT" && p.Label == "STICK", "fs/label joined by letter");
            Assert.True(p.VolumeSizeBytes == 62999000000 && p.VolumeFreeBytes == 12999000000 && p.VolumeUsedBytes == 50000000000, "usage joined");
            Assert.True(p.VolumeUsedPercent is > 79 and < 80, "used percent");
        });

        await Test("Windows discovery JSON (numeric codes, NUL letters, media type, sectors)", () =>
        {
            var json = """
                {"Disks":[{"Number":0,"Size":500107862016,"PartitionStyle":2,"BusType":17,"IsSystem":true,"IsBoot":true,"OperationalStatus":[53264],"LogicalSectorSize":512,"PhysicalSectorSize":4096},
                          {"FriendlyName":"no number - must be skipped"}],
                 "Partitions":[
                   {"DiskNumber":0,"PartitionNumber":1,"Type":"System","DriveLetter":"\u0000","Size":104857600,"Offset":1048576,"AccessPaths":["\\\\?\\Volume{11111111-1111-1111-1111-111111111111}\\"]},
                   {"DiskNumber":0,"PartitionNumber":2,"Type":"Reserved","DriveLetter":0,"Size":16777216,"Offset":105906176},
                   {"DiskNumber":0,"PartitionNumber":3,"Type":"Basic","DriveLetter":"C","Size":499000000000,"Offset":122683392,"AccessPaths":["C:\\"]}],
                 "Volumes":[
                   {"UniqueId":"\\\\?\\Volume{11111111-1111-1111-1111-111111111111}\\","DriveLetter":null,"FileSystemLabel":"","FileSystem":"FAT32","Size":0,"SizeRemaining":0},
                   {"UniqueId":"\\\\?\\Volume{22222222-2222-2222-2222-222222222222}\\","DriveLetter":"C","FileSystemLabel":"Windows","FileSystem":"NTFS"}],
                 "PhysicalDisks":[{"DeviceId":"0","MediaType":4}, null],
                 "Drives":[]}
                """;
            var disks = WindowsDiskDiscoveryService.ParseDiscoveryJson(json);
            Assert.Equal(1, disks.Count, "disk without Number skipped (never assume Disk 0)");
            var d = disks[0];
            Assert.True(d.PartitionStyle == PartitionStyle.GPT && d.BusType == BusType.NVMe, "numeric style/bus");
            Assert.Equal("SSD", d.MediaType, "media type from Get-PhysicalDisk");
            Assert.True(d.SectorSize == 512 && d.PhysicalSectorSize == 4096, "512e sectors");
            Assert.Equal("Online", d.OperationalStatus, "operational status array");
            Assert.True(d.Partitions[0].DriveLetter is null && d.Partitions[1].DriveLetter is null, "NUL letters ignored");
            Assert.Equal("FAT32", d.Partitions[0].FileSystem, "fs via access path");
            Assert.True(d.Partitions[0].VolumeSizeBytes is null && !d.Partitions[0].HasUsage, "size 0 = not reported");
            Assert.True(d.Partitions[2].FileSystem == "NTFS" && d.Partitions[2].Label == "Windows", "fs/label via letter");
        });

        await Test("Windows health JSON + assessment", () =>
        {
            var ok = WindowsDiskDiscoveryService.ParseHealthJson("""{"Predict":[{"PredictFailure":false}],"Reliability":{"Temperature":0,"PowerOnHours":1200,"PowerCycleCount":300,"Wear":3,"ReadErrorsUncorrected":0,"WriteErrorsUncorrected":null}}""");
            Assert.True(ok.TemperatureCelsius is null, "temperature 0 = not reported");
            Assert.True(ok.PowerOnHours == 1200 && ok.WearLevelPercent == 3 && ok.MediaErrors == 0 && ok.FailurePredicted == false, "readings");
            Assert.Equal(HealthStatus.Healthy, HealthAssessor.Apply(ok, isRotational: false).Status, "healthy");
            var bad = WindowsDiskDiscoveryService.ParseHealthJson("""{"Predict":[{"PredictFailure":true}],"Reliability":null}""");
            Assert.Equal(HealthStatus.Critical, HealthAssessor.Apply(bad, false).Status, "predicted failure = critical");
            var none = WindowsDiskDiscoveryService.ParseHealthJson("""{"Predict":[],"Reliability":null}""");
            Assert.Equal(HealthStatus.Unsupported, HealthAssessor.Apply(none, false).Status, "nothing reported");
        });
    }

    // ---------------------------------------------------------------- Linux parser (feature 2)

    private static async Task LinuxParserTests()
    {
        await Test("lsblk: legacy string flags, exact sizes, SMART not invented", () =>
        {
            // Old util-linux: numbers as strings, flags as "0"/"1".
            var d = LinuxDiskDiscoveryService.ParseLsblk("""{"blockdevices":[{"name":"sda","type":"disk","size":"64000000000","model":"SSD","serial":"XYZ","tran":"usb","rota":"0","pttype":"gpt","children":[{"name":"sda1","type":"part","size":"63000000000","fstype":"exfat","label":"USB"}]}]}""").Single();
            Assert.True(d.Partitions.Single().SizeBytes == 63000000000, "string partition size");
            Assert.True(d.BusType == BusType.USB && d.SizeBytes == 64000000000 && d.MediaType == "SSD", "basics");
            Assert.True(d.Smart.Status == HealthStatus.Unknown && !d.Smart.IsSupported, "health not loaded yet, nothing invented");
            Assert.Equal("/dev/sda", d.DevicePath, "device path");
        });

        await Test("lsblk: JSON booleans, partn/start, usage, mount points, empty model", () =>
        {
            var json = """
                {"blockdevices":[
                  {"name":"nvme0n1","path":"/dev/nvme0n1","type":"disk","size":1000204886016,"model":null,"rota":false,"rm":false,"hotplug":true,"ro":false,"pttype":"gpt","log-sec":512,"phy-sec":4096,
                   "children":[
                     {"name":"nvme0n1p1","path":"/dev/nvme0n1p1","type":"part","partn":1,"start":2048,"size":536870912,"fstype":"vfat","label":"EFI","parttypename":"EFI System","fssize":535801856,"fsavail":529000000,"mountpoint":"/boot/efi","mountpoints":["/boot/efi"]},
                     {"name":"nvme0n1p3","path":"/dev/nvme0n1p3","type":"part","partn":3,"start":1050625,"size":999000000000,"fstype":"crypto_LUKS","mountpoints":[null],
                      "children":[{"name":"luks-1","type":"crypt","fstype":"ext4","fssize":980000000000,"fsavail":490000000000,"mountpoints":["/home"]}]}]},
                  {"name":"sdb","type":"disk","size":2000000000000,"rota":true,"children":[{"name":"vg-data","type":"lvm","size":2000000000000}]},
                  {"name":"loop0","type":"loop","size":100}]}
                """;
            var disks = LinuxDiskDiscoveryService.ParseLsblk(json);
            Assert.Equal(2, disks.Count, "loop devices skipped");
            var n = disks[0];
            Assert.True(n.MediaType == "SSD" && n.IsRemovable && n.BusType == BusType.NVMe, "booleans + bus from name");
            Assert.True(n.FriendlyName == "nvme0n1" && n.PhysicalSectorSize == 4096, "no '()' for missing model; phy-sec");
            var efi = n.Partitions[0];
            Assert.True(efi.Number == 1 && efi.OffsetBytes == 2048UL * 512 && efi.Type == "EFI System", "partn/start/type");
            Assert.True(efi.MountPoint == "/boot/efi" && efi.HasUsage && efi.VolumeFreeBytes == 529000000, "usage + mount");
            var luks = n.Partitions[1];
            Assert.True(luks.Number == 3 && luks.MountPoint == "/home" && luks.VolumeSizeBytes == 980000000000, "usage from mounted LUKS child");
            Assert.True(luks.OffsetBytes % 4096 != 0, "misaligned offset preserved as reported");
            var lvm = disks[1];
            Assert.True(lvm.MediaType == "HDD" && lvm.AllocatedBytes == lvm.SizeBytes, "whole-disk LVM counts as allocated");
            Assert.True(lvm.Partitions.Single().Number == 0 && lvm.Partitions[0].Type.Contains("lvm"), "whole-disk pseudo entry");
        });

        await Test("partition actions refuse the whole-disk pseudo entry (number 0)", () =>
        {
            Assert.True(!SafetyPolicy.ValidateParameters(Op(OperationKind.DeletePartition, part: 0)).Valid, "partition 0 refused");
        });
    }

    // ---------------------------------------------------------------- health (feature 3)

    private static async Task HealthTests()
    {
        await Test("assessor thresholds", () =>
        {
            Assert.Equal(HealthStatus.Unsupported, HealthAssessor.Assess(new SmartData(), false).Status, "no data");
            Assert.Equal(HealthStatus.Warning, HealthAssessor.Assess(new SmartData { TemperatureCelsius = 56 }, isRotational: true).Status, "HDD 56 °C");
            Assert.Equal(HealthStatus.Healthy, HealthAssessor.Assess(new SmartData { TemperatureCelsius = 56 }, isRotational: false).Status, "SSD 56 °C");
            Assert.Equal(HealthStatus.Warning, HealthAssessor.Assess(new SmartData { TemperatureCelsius = 70 }, false).Status, "SSD 70 °C");
            Assert.Equal(HealthStatus.Warning, HealthAssessor.Assess(new SmartData { WearLevelPercent = 90 }, false).Status, "wear 90");
            Assert.Equal(HealthStatus.Healthy, HealthAssessor.Assess(new SmartData { WearLevelPercent = 89 }, false).Status, "wear 89");
            Assert.Equal(HealthStatus.Healthy, HealthAssessor.Assess(new SmartData { ReallocatedSectors = 0, PendingSectors = 0 }, true).Status, "zero counters");
            var crit = HealthAssessor.Assess(new SmartData { CriticalWarning = 0x04 | 0x02, MediaErrors = 3 }, false);
            Assert.True(crit.Status == HealthStatus.Critical && crit.Findings.Count == 3, "NVMe reliability bit + temperature bit + media errors");
        });

        const string ata = """
            {"json_format_version":[1,0],"smartctl":{"version":[7,4],"exit_status":0},
             "device":{"name":"/dev/sda","protocol":"ATA"},"smart_status":{"passed":true},
             "temperature":{"current":34},"power_on_time":{"hours":12345},"power_cycle_count":678,
             "ata_smart_attributes":{"table":[
               {"id":5,"name":"Reallocated_Sector_Ct","raw":{"value":8,"string":"8"}},
               {"id":197,"name":"Current_Pending_Sector","raw":{"value":0,"string":"0"}},
               {"id":198,"name":"Offline_Uncorrectable","raw":{"value":0,"string":"0"}}]}}
            """;
        await Test("smartctl ATA parse + reallocated sectors => Warning", () =>
        {
            var s = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson(ata, 0, "/dev/sda"), isRotational: true);
            Assert.True(s.Source == "smartctl 7.4" && s.TemperatureCelsius == 34 && s.PowerOnHours == 12345 && s.PowerCycleCount == 678, "readings");
            Assert.True(s.ReallocatedSectors == 8 && s.PendingSectors == 0 && s.UncorrectableSectors == 0 && s.FailurePredicted == false, "attributes");
            Assert.True(s.Status == HealthStatus.Warning && s.Findings.Single().Contains("8 reallocated"), "warning with reason");
        });

        await Test("smartctl NVMe parse; status bits still parse; failing self-assessment", () =>
        {
            const string nvme = """
                {"smartctl":{"version":[7,3],"exit_status":4},"smart_status":{"passed":true},
                 "nvme_smart_health_information_log":{"critical_warning":0,"temperature":38,"percentage_used":3,"power_cycles":100,"power_on_hours":1000,"media_errors":0}}
                """;
            var s = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson(nvme, 4), false);
            Assert.True(s.Status == HealthStatus.Healthy && s.WearLevelPercent == 3 && s.TemperatureCelsius == 38 && s.PowerOnHours == 1000, "nvme healthy");
            var failing = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson("""{"smartctl":{"exit_status":8},"smart_status":{"passed":false}}""", 8), true);
            Assert.Equal(HealthStatus.Critical, failing.Status, "self-assessment failed");
        });

        await Test("smartctl errors become a clear note, never readings", () =>
        {
            const string denied = """
                {"smartctl":{"version":[7,4],"exit_status":2,"messages":[{"string":"Smartctl open device: /dev/sda failed: Permission denied","severity":"error"}]}}
                """;
            var s = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson(denied, 2, "/dev/sda"), false);
            Assert.True(s.Status == HealthStatus.Unsupported && s.Note.Contains("needs root"), "permission denied hint");
            var old = LinuxDiskDiscoveryService.ParseSmartctlJson("smartctl 6.6 usage: …", 1);
            Assert.Contains("7.0", old.Note, "non-JSON output explained");
        });
    }

    // ---------------------------------------------------------------- settings (feature 4)

    private static async Task SettingsTests()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nds-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await Test("settings round-trip and missing file", () =>
            {
                var store = new SettingsStore(Path.Combine(dir, "a", "settings.json"));
                var fresh = store.Load();
                Assert.True(fresh.Theme == "Dark" && !fresh.OnboardingDismissed && store.LastError is null, "defaults without error");
                Assert.True(store.Save(new AppSettings { Theme = "Light", AccentColor = "#22D3EE", Language = "Greek", OnboardingDismissed = true }), "saved");
                var back = store.Load();
                Assert.True(back.Theme == "Light" && back.AccentColor == "#22D3EE" && back.Language == "Greek" && back.OnboardingDismissed, "round-trip");
                Assert.True(Directory.GetFiles(Path.GetDirectoryName(store.Path)!, "*.tmp").Length == 0, "no temp file left");
            });

            await Test("settings: corrupt/invalid values fall back to defaults", () =>
            {
                var path = Path.Combine(dir, "bad.json");
                File.WriteAllText(path, "{ not json");
                var store = new SettingsStore(path);
                Assert.True(store.Load().Theme == "Dark" && store.LastError is not null, "corrupt file");
                File.WriteAllText(path, """{"Theme":"Blue","AccentColor":"red; x","Language":"fr"}""");
                var s = store.Load();
                Assert.True(s.Theme == "Dark" && s.AccentColor is null && s.Language == "English", "normalized");
            });

            await Test("settings: unwritable location reports failure instead of throwing", () =>
            {
                var blocker = Path.Combine(dir, "file-not-dir");
                File.WriteAllText(blocker, "x");
                var store = new SettingsStore(Path.Combine(blocker, "settings.json"));
                Assert.True(!store.Save(new AppSettings()) && store.LastError is not null, "save failed cleanly");
            });

            await Test("activity log: file mirror only when a directory is given", () =>
            {
                var logDir = Path.Combine(dir, "logs");
                var mirrored = new ActivityLog(logDir);
                mirrored.Info("hello");
                mirrored.Error("boom", "details");
                var file = Directory.GetFiles(logDir).Single();
                Assert.True(File.ReadAllLines(file).Length == 2, "both entries appended to one daily file");
                var memoryOnly = new ActivityLog(logDirectory: null);
                memoryOnly.Info("memory only");
                Assert.True(memoryOnly.Entries.Count == 1 && memoryOnly.ExportCsv().Contains("memory only"), "kept in memory");
            });
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup */ }
        }
    }

    // ---------------------------------------------------------------- reports

    private static async Task ExportTests()
    {
        var disks = await new FakeDiscovery().DiscoverAsync();

        await Test("TXT/CSV reports include identity, usage and safe CSV fields", () =>
        {
            var txt = DiskReportExporter.ToTxt(disks);
            Assert.Contains("S0SYS", txt, "serial");
            Assert.Contains("GPT", txt, "style");
            var expectedUsage = $"{SafetyPolicy.FormatBytes(399_200_000_000)} of {SafetyPolicy.FormatBytes(499_000_000_000)} used (80 %)";
            Assert.Contains(expectedUsage, txt, "usage line");
            var csv = DiskReportExporter.ToCsv(disks);
            Assert.True(csv.StartsWith("Level,Disk", StringComparison.Ordinal), "header");
            Assert.Contains("\"'=SUM(A1)\"", csv, "formula-looking label neutralized");
            Assert.Equal("\"a\"\"b\"", Csv.Field("a\"b"), "quotes doubled");
        });

        await Test("JSON report is valid and stable", () =>
        {
            using var doc = JsonDocument.Parse(DiskReportExporter.ToJson(disks));
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32(), "schema");
            var d0 = root.GetProperty("disks")[0];
            Assert.True(d0.GetProperty("isSystem").GetBoolean() && d0.GetProperty("busType").GetString() == "NVMe", "disk fields");
            var p = d0.GetProperty("partitions")[0];
            Assert.True(p.GetProperty("volumeFreeBytes").GetUInt64() == 99_800_000_000 && p.GetProperty("driveLetter").GetString() == "C", "partition fields");
            var p1 = root.GetProperty("disks")[1].GetProperty("partitions")[0];
            Assert.True(p1.GetProperty("volumeSizeBytes").ValueKind == JsonValueKind.Null, "unknown usage is null, never 0");
            Assert.Equal("Unknown", d0.GetProperty("health").GetProperty("status").GetString(), "health not queried");
        });

        await Test("FormatBytes", () => Assert.Equal("59.6 GB", SafetyPolicy.FormatBytes(64000000000), "64e9 bytes"));
    }

    // ---------------------------------------------------------------- CLI (feature 5)

    private static async Task CliTests()
    {
        await Test("nds list / show", async () =>
        {
            var (code, output, _) = await Cli("list");
            Assert.Equal(0, code, "exit");
            Assert.Contains("Samsung SSD 980", output, "model");
            Assert.Contains("system,boot", output, "flags");
            var show = await Cli("show", "1");
            Assert.True(show.Code == 0 && show.Out.Contains("USB123"), "show disk 1");
            var missing = await Cli("show", "9");
            Assert.True(missing.Code == CliApp.ExitError && missing.Err.Contains("not found"), "missing disk");
        });

        await Test("nds report formats", async () =>
        {
            var json = await Cli("report", "--format", "json");
            Assert.Equal(0, json.Code, "json exit");
            using (var doc = JsonDocument.Parse(json.Out)) Assert.Equal(2, doc.RootElement.GetProperty("disks").GetArrayLength(), "two disks");
            Assert.Equal(CliApp.ExitUsage, (await Cli("report", "--format", "xml")).Code, "bad format");
            var file = Path.Combine(Path.GetTempPath(), $"nds-report-{Guid.NewGuid():N}.csv");
            try
            {
                var csv = await Cli("report", "--format", "csv", "--output", file);
                Assert.True(csv.Code == 0 && File.ReadAllText(file).StartsWith("Level,Disk", StringComparison.Ordinal), "written to file");
            }
            finally { File.Delete(file); }
        });

        await Test("nds health exit codes follow the assessment", async () =>
        {
            var warn = await Cli("health", "1");
            Assert.True(warn.Code == CliApp.ExitHealthWarning && warn.Out.Contains("12 reallocated"), "warning");
            Assert.Equal(CliApp.ExitOk, (await Cli("health", "0")).Code, "healthy");
        });

        await Test("nds plan prints the exact script and never needs discovery", async () =>
        {
            var plan = await CliWith(() => throw new InvalidOperationException("plan must not discover"), "plan", "clean", "--disk", "2");
            Assert.True(plan.Code == 0 && plan.Out.Contains("select disk 2") && plan.Out.Contains("Dry run"), "clean plan without discovery");
            var fmt = await Cli("plan", "format", "--letter", "e", "--fs", "exfat", "--label", "My USB", "--full");
            Assert.True(fmt.Code == 0 && fmt.Out.Contains("-FileSystem exFAT") && fmt.Out.Contains(" -Full ") && fmt.Out.Contains("'My USB'"), "format plan");
            Assert.Equal(CliApp.ExitUsage, (await Cli("plan", "clean")).Code, "missing disk");
            Assert.Equal(CliApp.ExitUsage, (await Cli("plan", "nope")).Code, "unknown op");
            Assert.Equal(CliApp.ExitUsage, (await Cli("plan", "delete-partition", "--disk", "2", "--partition", "x")).Code, "bad number");
            Assert.Equal(CliApp.ExitUsage, (await Cli("plan", "shrink", "--disk", "2", "--partition", "1", "--size", "1GB;rm")).Code, "injection refused");
            Assert.Equal(CliApp.ExitUsage, (await Cli("plan", "clean", "--disk", "2", "--full")).Code, "--full only for format");
        });

        await Test("nds usage errors", async () =>
        {
            Assert.Equal(CliApp.ExitUsage, (await Cli()).Code, "no args");
            Assert.Equal(CliApp.ExitUsage, (await Cli("bogus")).Code, "unknown command");
            Assert.Equal(CliApp.ExitUsage, (await Cli("list", "--wat")).Code, "unknown option");
            Assert.Equal(CliApp.ExitOk, (await Cli("help")).Code, "help");
            Assert.True((await Cli("version")).Out.StartsWith("nds ", StringComparison.Ordinal), "version");
        });
    }

    // ---------------------------------------------------------------- review fixes

    private static async Task IdentityAndRobustnessTests()
    {
        await Test("identity safety check is step 1 when the app recorded the target", () =>
        {
            var disk = new PhysicalDisk { Number = 2, SizeBytes = 64_000_000_000, UniqueId = "USBSTOR\\Disk&Ven_Sandisk'x" };
            var op = Op(OperationKind.Clean);
            SafetyPolicy.RecordTargetIdentity(op, disk);
            var plan = Plan(op);
            Assert.Equal(3, plan.Steps.Count, "identity + clean + verify");
            Assert.True(plan.Steps[0].Tool == ScriptTool.PowerShell, "identity check runs in PowerShell");
            Assert.Contains("$d = Get-Disk -Number 2", plan.Steps[0].Script, "re-reads disk 2");
            Assert.Contains("$d.Size -ne 64000000000", plan.Steps[0].Script, "exact size");
            Assert.Contains("'USBSTOR\\Disk&Ven_Sandisk''x'", plan.Steps[0].Script, "unique id quoted");
            var fmt = Op(OperationKind.FormatVolume, 2, p: [("letter", "e"), ("filesystem", "exFAT"), ("label", "U"), ("quick", "true")]);
            SafetyPolicy.RecordTargetIdentity(fmt, disk);
            Assert.Contains("(Get-Partition -DriveLetter E).DiskNumber -ne 2", Plan(fmt).Steps[0].Script, "letter must still be on disk 2");
            var assign = Op(OperationKind.AssignLetter, 2, 1, ("letter", "F"));
            SafetyPolicy.RecordTargetIdentity(assign, disk);
            Assert.True(!Plan(assign).Steps[0].Script.Contains("-DriveLetter F"), "the new letter is not expected on the disk");
            Assert.True(SafetyPolicy.TargetIdentityMatches(op, disk), "same disk matches");
            Assert.True(!SafetyPolicy.TargetIdentityMatches(op, new PhysicalDisk { Number = 2, SizeBytes = 64_000_000_000, UniqueId = "other" }), "swapped stick of the same size does not");
            Assert.True(!SafetyPolicy.TargetIdentityMatches(op, null), "vanished disk does not");
            Assert.True(!OperationPlanner.TryBuild(Op(OperationKind.Clean, p: (SafetyPolicy.ExpectedDiskSizeKey, "1; rm")), out _, out _), "recorded size is whitelisted too");
        });

        await Test("long-running steps have no deadline; create cleans up; clean verifies via Get-Disk", () =>
        {
            Assert.True(Plan(Op(OperationKind.CleanAll)).Steps[0].Timeout == OperationPlanner.NoTimeLimit, "clean all");
            Assert.True(Plan(Op(OperationKind.Clean)).Steps[0].Timeout != OperationPlanner.NoTimeLimit, "quick clean keeps a limit");
            Assert.True(Plan(Op(OperationKind.ShrinkPartition, part: 2, p: ("size", "40GB"))).Steps[0].Timeout == OperationPlanner.NoTimeLimit, "shrink");
            Assert.True(Plan(Op(OperationKind.FormatVolume, -1, p: [("letter", "E"), ("filesystem", "NTFS"), ("label", "X"), ("quick", "false")])).Steps[0].Timeout == OperationPlanner.NoTimeLimit, "full format");
            var create = Plan(Op(OperationKind.CreatePartition, p: [("filesystem", "FAT32"), ("label", "X")]));
            Assert.Contains("$p | Remove-Partition", create.Steps[0].Script, "failed format removes the new partition");
            Assert.Contains("(Get-Disk -Number 2).PartitionStyle", Plan(Op(OperationKind.Clean)).Steps[1].Script, "post-clean check needs the disk to exist and be RAW");
            Assert.Contains("$ProgressPreference = 'SilentlyContinue'", OperationPlanner.PowerShellPreamble, "no progress records on stderr");
        });

        await Test("Initialize is destructive and says why", () =>
        {
            var op = Op(OperationKind.InitializeDisk, p: ("style", "GPT"));
            Assert.Contains("Linux filesystem", SafetyPolicy.DescribeConsequences(op, new PhysicalDisk { Number = 2 }), "explains RAW-but-not-empty");
        });

        await Test("smartctl: DISK FAILING bit and failing attributes are critical; read failures flagged", () =>
        {
            var bit3 = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson("""{"smartctl":{"exit_status":8},"temperature":{"current":30}}""", 8), true);
            Assert.True(bit3.Status == HealthStatus.Critical && bit3.FailurePredicted == true, "bit 3 without smart_status");
            var attr = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson("""{"smartctl":{"exit_status":0},"ata_smart_attributes":{"table":[{"id":5,"name":"Reallocated_Sector_Ct","when_failed":"now","raw":{"value":900}}]}}""", 0), true);
            Assert.True(attr.Status == HealthStatus.Critical && attr.Findings.Any(f => f.Contains("Reallocated_Sector_Ct")), "attribute failing now");
            var bit4 = HealthAssessor.Apply(LinuxDiskDiscoveryService.ParseSmartctlJson("""{"smartctl":{"exit_status":16},"temperature":{"current":30}}""", 16), true);
            Assert.Equal(HealthStatus.Critical, bit4.Status, "bit 4 = pre-failure attribute at threshold");
            var denied = LinuxDiskDiscoveryService.ParseSmartctlJson("""{"smartctl":{"exit_status":2,"messages":[{"string":"open failed: Permission denied","severity":"error"}]}}""", 2);
            Assert.True(denied.ReadFailed, "permission denied is a read failure");
            var nvmeQuiet = LinuxDiskDiscoveryService.ParseSmartctlJson("""{"smartctl":{"exit_status":0}}""", 0);
            Assert.True(!nvmeQuiet.ReadFailed && !HealthAssessor.HasAnyReading(nvmeQuiet), "device reporting nothing is not a read failure");
        });

        await Test("Windows health: refused queries are a read failure, not 'no SMART'", () =>
        {
            var denied = WindowsDiskDiscoveryService.ParseHealthJson("""{"Predict":[],"Reliability":null,"Errors":["Access denied"]}""");
            Assert.True(denied.ReadFailed && denied.Note.Contains("Access denied"), "errors surfaced");
            var quiet = WindowsDiskDiscoveryService.ParseHealthJson("""{"Predict":[],"Reliability":null,"Errors":[]}""");
            Assert.True(!quiet.ReadFailed && quiet.Note.Contains("does not expose"), "nothing reported, no errors");
        });

        await Test("nds health exits 1 when SMART could not be read", async () =>
        {
            var r = await CliWith(() => new FakeDiscovery(_ => new SmartData { Status = HealthStatus.Unsupported, ReadFailed = true, Note = "needs root" }), "health", "0");
            Assert.True(r.Code == CliApp.ExitError && r.Out.Contains("needs root"), "exit 1 + note");
        });

        if (!OperatingSystem.IsWindows())
            await Test("ProcessRunner: caller cancellation throws; timeout is reported; -1 = no limit", async () =>
            {
                using var cts = new CancellationTokenSource(200);
                var threw = false;
                try { await ProcessRunner.RunAsync("sleep", "5", timeoutMs: 10_000, ct: cts.Token); }
                catch (OperationCanceledException) { threw = true; }
                Assert.True(threw, "cancellation propagates instead of posing as a timeout");
                var slow = await ProcessRunner.RunAsync("sleep", "5", timeoutMs: 200);
                Assert.True(slow.TimedOut && slow.ExitCode == -1, "timeout reported");
                var ok = await ProcessRunner.RunAsync("sh", "-c \"echo hi\"", timeoutMs: -1);
                Assert.True(ok.ExitCode == 0 && ok.StdOut.Trim() == "hi", "no time limit runs to completion");
            });

        await Test("every localization key has English and Greek text", () =>
        {
            var en = new Localizer();
            var el = new Localizer { Language = AppLanguage.Greek };
            foreach (var key in Localizer.Keys)
                Assert.True(en[key].Length > 0 && el[key].Length > 0 && en[key] != key, $"{key} translated");
            Assert.True(el["nav.inspector"] != en["nav.inspector"], "Greek differs");
        });
    }

    // ---------------------------------------------------------------- view model

    private static async Task ViewModelTests()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nds-vm-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        MainViewModel Vm(IDiskDiscoveryService discovery) =>
            new(new ActivityLog(logDirectory: null), new SettingsStore(Path.Combine(dir, Guid.NewGuid() + ".json")), discovery);
        try
        {
            await Test("VM: health reloads after a load that completed synchronously", async () =>
            {
                var calls = 0;
                var vm = Vm(new FakeDiscovery(_ => { calls++; return new SmartData { Status = HealthStatus.Unsupported, ReadFailed = true }; }));
                await vm.RefreshAsync();
                var loaded = 0;
                vm.HealthLoaded += _ => loaded++;
                await vm.LoadHealthAsync(vm.Disks[0]);
                await vm.LoadHealthAsync(vm.Disks[0]);
                Assert.True(calls == 2 && loaded == 2, $"second load must query again (calls={calls}, loaded={loaded})");
            });

            await Test("VM: selection follows the disk's identity across renumbering", async () =>
            {
                var scripted = new ScriptedDiscovery { Disks = [ScriptedDiscovery.Stick(97, "A"), ScriptedDiscovery.Stick(98, "B")] };
                var vm = Vm(scripted);
                await vm.RefreshAsync();
                vm.SelectedDisk = vm.Disks.Single(d => d.UniqueId == "B");
                scripted.Disks = [ScriptedDiscovery.Stick(97, "B"), ScriptedDiscovery.Stick(98, "A")];
                await vm.RefreshAsync();
                Assert.Equal("B", vm.SelectedDisk?.UniqueId, "still disk B, now number 97");
            });

            await Test("VM: settings persist and notify", () =>
            {
                var store = new SettingsStore(Path.Combine(dir, "vm-settings.json"));
                var vm = new MainViewModel(new ActivityLog(logDirectory: null), store, new FakeDiscovery());
                var changed = 0;
                vm.SettingsChanged += _ => changed++;
                vm.UpdateSettings(s => s.Language = "Greek");
                vm.DismissOnboarding();
                var back = store.Load();
                Assert.True(changed == 2 && back.Language == "Greek" && back.OnboardingDismissed && !vm.ShowOnboarding, "saved + raised");
                Assert.Equal("Πίνακας", vm.Strings["nav.dashboard"], "language applied");
            });

            // Execution tests only off Windows (and on impossible disk numbers): they must
            // be refused before the engine, but a bug must never reach a real disk.
            if (!OperatingSystem.IsWindows())
            {
                await Test("VM: execution refused when the confirmed disk was swapped", async () =>
                {
                    var scripted = new ScriptedDiscovery { Disks = [ScriptedDiscovery.Stick(97, "A")] };
                    var vm = Vm(scripted);
                    await vm.RefreshAsync();
                    string? error = null;
                    vm.Notify += (m, ok) => { if (!ok) error = m; };
                    var op = OperationBuilder.Clean(vm.Disks[0], full: false);
                    vm.Preview(op);
                    Assert.True(op.Parameters.ContainsKey(SafetyPolicy.ExpectedDiskIdKey), "identity recorded at preview");
                    scripted.Disks = [ScriptedDiscovery.Stick(97, "B")]; // same number, same size, other stick
                    await vm.RefreshAsync();
                    await vm.ExecuteAsync(op, systemDiskAcknowledged: false);
                    Assert.True(error?.Contains("changed since you confirmed") == true, "refused: " + error);
                });

                await Test("VM: system disk refused at execution without acknowledgement", async () =>
                {
                    var vm = Vm(new ScriptedDiscovery { Disks = [ScriptedDiscovery.Stick(98, "SYS", system: true)] });
                    await vm.RefreshAsync();
                    string? error = null;
                    vm.Notify += (m, ok) => { if (!ok) error = m; };
                    var op = OperationBuilder.Clean(vm.Disks[0], full: false);
                    vm.Preview(op);
                    await vm.ExecuteAsync(op, systemDiskAcknowledged: false);
                    Assert.True(error?.Contains("system/boot disk") == true, "refused: " + error);
                });
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup */ }
        }
    }

    // ---------------------------------------------------------------- live smoke

    private static async Task LiveSmokeTests()
    {
        // Real backend on this machine. Never touches a disk: the Linux backend is
        // read-only, and the engine is only exercised with refusals.
        var log = new ActivityLog(logDirectory: null);
        var backend = DiscoveryFactory.Create(log);
        Console.WriteLine($"LIVE backend: {backend.BackendName} (privileged={backend.SupportsPrivilegedOperations})");
        try
        {
            var live = await backend.DiscoverAsync();
            Console.WriteLine($"LIVE disks found: {live.Count}");
            foreach (var d in live)
                Console.WriteLine($"LIVE   Disk {d.Number}: {d.Model} {SafetyPolicy.FormatBytes(d.SizeBytes)} {d.BusType}/{d.PartitionStyle} parts={d.Partitions.Count} " +
                                  string.Join(" ", d.Partitions.Select(p => $"[{DiskReportExporter.Location(p)} {DiskReportExporter.DescribeUsage(p)}]")));
            if (live.Count > 0 && backend is IDeviceHealthService health)
            {
                var s = await health.GetHealthAsync(live[0]);
                Console.WriteLine($"LIVE   health Disk {live[0].Number}: {s.Status} — {s.Note}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine("LIVE discovery unavailable here: " + ex.Message);
        }

        // NEVER run a real operation from the test harness: on an elevated
        // Windows box it would actually change the disk.
        if (OperatingSystem.IsWindows())
            Console.WriteLine("LIVE on Windows: real-execution smoke skipped by design.");
        else
            await Test("engine refuses privileged ops off Windows", async () =>
            {
                var r = await new DiskOperationEngine(log).ExecuteAsync(new PendingOperation { Kind = OperationKind.Clean, DiskNumber = 0, Title = "smoke", Description = "smoke" });
                Assert.True(!r.Success, "refused");
            });
    }
}
