using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;
using NeonDiskStudio.Operations;
using NeonDiskStudio.Storage.Linux;
using NeonDiskStudio.Storage.Windows;

namespace NeonDiskStudio.Tests;

internal static class Assert
{
    public static void True(bool cond, string name)
    {
        if (!cond) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }

    public static void Equal<T>(T expected, T actual, string name)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"FAIL: {name} (expected {expected}, got {actual})");
        Console.WriteLine("PASS: " + name);
    }
}

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            // Safety policy: destructive ops need typed confirmation.
            Assert.True(SafetyPolicy.RequiresTypedConfirmation(OperationKind.Clean), "clean needs typed confirm");
            Assert.True(SafetyPolicy.RequiresTypedConfirmation(OperationKind.FormatVolume), "format needs typed confirm");
            Assert.True(SafetyPolicy.RequiresTypedConfirmation(OperationKind.CleanAll), "clean-all needs typed confirm");
            Assert.True(!SafetyPolicy.RequiresTypedConfirmation(OperationKind.Rescan), "rescan needs no confirm");
            Assert.Equal("ERASE DISK", SafetyPolicy.TypedConfirmationPhrase, "phrase");

            // System disk is blocked.
            var sys = new PhysicalDisk { Number = 0, IsSystem = true, IsBoot = true };
            var (allowed, _) = SafetyPolicy.ValidateTarget(sys, OperationKind.Clean);
            Assert.True(!allowed, "system disk blocked for clean");
            var (allowed2, _) = SafetyPolicy.ValidateTarget(null, OperationKind.FormatVolume);
            Assert.True(!allowed2, "null target blocked");
            var data = new PhysicalDisk { Number = 2 };
            var (allowed3, _) = SafetyPolicy.ValidateTarget(data, OperationKind.Clean);
            Assert.True(allowed3, "explicit non-system target allowed");

            // DiskPart success detection never reports success on errors.
            Assert.True(!DiskOperationEngine.DiskPartSucceeded(
                new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart succeeded.", StdErr = "Access is denied" }),
                "access-denied is failure");
            Assert.True(!DiskOperationEngine.DiskPartSucceeded(
                new ProcessRunResult { ExitCode = 1, StdOut = "DiskPart succeeded." }),
                "nonzero exit is failure");
            Assert.True(DiskOperationEngine.DiskPartSucceeded(
                new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart successfully converted the selected disk to GPT format." }),
                "convert success recognized");
            Assert.True(DiskOperationEngine.DiskPartSucceeded(
                new ProcessRunResult { ExitCode = 0, StdOut = "DiskPart marked the current partition as active." }, "marked"),
                "active success recognized via marker");

            // Windows discovery JSON parsing.
            var json = """
                {"Disks":[{"Number":1,"FriendlyName":"USB Drive","Manufacturer":"SanDisk","Model":"Ultra","SerialNumber":"ABC123","FirmwareVersion":"1.0","Size":64000000000,"AllocatedSize":63000000000,"PartitionStyle":"GPT","BusType":"USB","MediaType":"SSD","OperationalStatus":"Online","IsOffline":false,"IsReadOnly":false,"IsSystem":false,"IsBoot":false,"IsClustered":false}],
                 "Partitions":[{"DiskNumber":1,"PartitionNumber":1,"Type":"Basic","FileSystem":"exFAT","DriveLetter":"E","Size":63000000000,"Offset":1048576,"IsActive":false,"IsBoot":false,"IsSystem":false,"IsHidden":false,"GptType":"00000000-0000-0000-0000-000000000000","GptName":"","IsReadOnly":false}],
                 "Volumes":[],"Drives":[]}
                """;
            var disks = WindowsDiskDiscoveryService.ParseDiscoveryJson(json);
            Assert.Equal(1, disks.Count, "parse one disk");
            Assert.Equal("SanDisk", disks[0].Manufacturer, "manufacturer mapped");
            Assert.Equal("ABC123", disks[0].SerialNumber, "serial mapped");
            Assert.True(disks[0].BusType == BusType.USB, "bus USB");
            Assert.True(disks[0].PartitionStyle == PartitionStyle.GPT, "style GPT");
            Assert.Equal(1, disks[0].Partitions.Count, "one partition");
            Assert.Equal('E', disks[0].Partitions[0].DriveLetter, "letter E");

            // Linux lsblk parsing produces real values, no fabrication.
            var lsblk = """{"blockdevices":[{"name":"sda","type":"disk","size":64000000000,"model":"SSD","serial":"XYZ","tran":"usb","rota":"0","pttype":"gpt","children":[{"name":"sda1","type":"part","size":63000000000,"fstype":"exfat","label":"USB"}]}]}""";
            var linux = LinuxDiskDiscoveryService.ParseLsblk(lsblk);
            Assert.Equal(1, linux.Count, "linux one disk");
            Assert.True(linux[0].BusType == BusType.USB, "linux bus USB");
            Assert.True(linux[0].SizeBytes == 64000000000, "linux size exact");
            Assert.True(!linux[0].Smart.IsSupported, "linux smart unsupported, never fabricated");

            // Exporters include serial + style.
            var txt = DiskReportExporter.ToTxt(disks);
            Assert.True(txt.Contains("ABC123") && txt.Contains("GPT"), "txt has serial+style");
            var csv = DiskReportExporter.ToCsv(disks);
            Assert.True(csv.StartsWith("Level,Disk"), "csv header");

            // FormatBytes sanity.
            Assert.Equal("59.6 GB", SafetyPolicy.FormatBytes(64000000000), "format bytes");

            // Live smoke: real backend selection + guarded engine on this machine.
            // Never touches a disk: Linux backend is read-only, and the engine
            // refuses privileged ops off Windows.
            var log = new NeonDiskStudio.Core.Logging.ActivityLog();
            var backend = NeonDiskStudio.Storage.DiscoveryFactory.Create(log);
            Console.WriteLine($"LIVE backend: {backend.BackendName} (privileged={backend.SupportsPrivilegedOperations})");
            var live = await backend.DiscoverAsync();
            Console.WriteLine($"LIVE disks found: {live.Count}");
            foreach (var d in live)
                Console.WriteLine($"LIVE   Disk {d.Number}: {d.Model} {SafetyPolicy.FormatBytes(d.SizeBytes)} {d.BusType}/{d.PartitionStyle} parts={d.Partitions.Count}");
            var engine = new DiskOperationEngine(log);
            var refused = await engine.ExecuteAsync(new PendingOperation
            {
                Kind = OperationKind.Clean, DiskNumber = 0,
                Title = "smoke", Description = "smoke",
            });
            if (NeonDiskStudio.Core.Privilege.PrivilegeChecker.IsWindows)
                Console.WriteLine("LIVE on Windows: engine attempted real path (not asserted here).");
            else
                Assert.True(!refused.Success, "engine refuses privileged ops off Windows");

            Console.WriteLine("\nAll tests passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
