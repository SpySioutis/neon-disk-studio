using System.Text;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.Operations;

public static class DiskReportExporter
{
    public static string ToTxt(IReadOnlyList<PhysicalDisk> disks)
    {
        var sb = new StringBuilder();
        sb.AppendLine("NEON DISK STUDIO — Disk report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('=', 64));
        foreach (var d in disks)
        {
            sb.AppendLine($"Disk {d.Number}: {d.FriendlyName}");
            sb.AppendLine($"  Model:        {d.Model}");
            sb.AppendLine($"  Manufacturer: {d.Manufacturer}");
            sb.AppendLine($"  Serial:       {(string.IsNullOrWhiteSpace(d.SerialNumber) ? "n/a" : d.SerialNumber)}");
            sb.AppendLine($"  Firmware:     {d.FirmwareVersion}");
            sb.AppendLine($"  Size:         {SafetyPolicy.FormatBytes(d.SizeBytes)} ({d.SizeBytes} bytes)");
            sb.AppendLine($"  Allocated:    {SafetyPolicy.FormatBytes(d.AllocatedBytes)}");
            sb.AppendLine($"  Unallocated:  {SafetyPolicy.FormatBytes(d.UnallocatedBytes)}");
            sb.AppendLine($"  Style:        {d.PartitionStyle}   Bus: {d.BusType}   Media: {d.MediaType}");
            sb.AppendLine($"  Status:       {(d.IsOnline ? "Online" : "Offline")}   Read-only: {(d.IsReadOnly ? "yes" : "no")}   System: {(d.IsSystem ? "yes" : "no")}");
            sb.AppendLine($"  Partitions ({d.Partitions.Count}):");
            foreach (var p in d.Partitions)
                sb.AppendLine($"    #{p.Number} {p.FileSystem,-6} {(p.DriveLetter is null ? "--" : p.DriveLetter + ":")} {SafetyPolicy.FormatBytes(p.SizeBytes),12}  {p.Label}");
            if (d.Smart.IsSupported)
            {
                sb.AppendLine($"  SMART: {d.Smart.Status}  Temp: {(d.Smart.TemperatureCelsius?.ToString() ?? "n/a")}°C  " +
                              $"POH: {(d.Smart.PowerOnHours?.ToString() ?? "n/a")}  Wear: {(d.Smart.WearLevelPercent?.ToString() ?? "n/a")}%");
            }
            else sb.AppendLine("  SMART: not reported by this device.");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string ToCsv(IReadOnlyList<PhysicalDisk> disks)
    {
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder();
        sb.AppendLine("Level,Disk,Partition,Model,Serial,SizeBytes,FileSystem,Letter,Label,Bus,Style,Online,ReadOnly");
        foreach (var d in disks)
        {
            sb.AppendLine($"disk,{d.Number},,{Q(d.Model)},{Q(d.SerialNumber)},{d.SizeBytes},,,,{d.BusType},{d.PartitionStyle},{d.IsOnline},{d.IsReadOnly}");
            foreach (var p in d.Partitions)
                sb.AppendLine($"partition,{d.Number},{p.Number},,,{p.SizeBytes},{Q(p.FileSystem)},{p.DriveLetter},{Q(p.Label)},,,,");
        }
        return sb.ToString();
    }
}
