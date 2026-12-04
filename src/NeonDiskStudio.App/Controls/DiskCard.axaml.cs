using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using NeonDiskStudio.App.Services;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;
using NeonDiskStudio.Operations;

namespace NeonDiskStudio.App.Controls;

public partial class DiskCard : UserControl
{
    public static readonly StyledProperty<PhysicalDisk?> DiskProperty =
        AvaloniaProperty.Register<DiskCard, PhysicalDisk?>(nameof(Disk));

    private static readonly string[] Palette =
        ["#8B5CF6", "#22D3EE", "#3B82F6", "#EC4899", "#34D399", "#FBBF24", "#A78BFA", "#60A5FA"];

    public PhysicalDisk? Disk
    {
        get => GetValue(DiskProperty);
        set => SetValue(DiskProperty, value);
    }

    public DiskCard()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == DiskProperty) Render();
        };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private T El<T>(string name) where T : Control =>
        this.FindControl<T>(name) ?? throw new InvalidOperationException("Missing control: " + name);

    private void Render()
    {
        var d = Disk;
        if (d is null) return;
        El<TextBlock>("TitleText").Text = d.DisplayName;
        El<TextBlock>("SubText").Text =
            $"{SafetyPolicy.FormatBytes(d.SizeBytes)} · {d.PartitionStyle} · {d.BusType} · " +
            $"{(string.IsNullOrWhiteSpace(d.Model) ? d.MediaType : d.Model)}" +
            (d.IsSystem || d.IsBoot ? " · ⚠ SYSTEM/BOOT DISK" : "") +
            (d.IsRemovable ? " · USB/removable" : "");
        var status = El<TextBlock>("StatusText");
        var pill = El<Border>("StatusPill");
        status.Text = d.IsOnline ? "● Online" : "○ Offline";
        pill.Themed(Border.BackgroundProperty, d.IsOnline ? "OnlinePillBrush" : "OfflinePillBrush");
        status.Themed(TextBlock.ForegroundProperty, d.IsOnline ? "OkTextBrush" : "WarnTextBrush");
        El<TextBlock>("IconText").Text = d.BusType switch
        {
            BusType.USB => "🔌",
            BusType.NVMe => "⚡",
            _ => "💾",
        };

        BuildMap(d);

        var withUsage = d.Partitions.Where(p => p.HasUsage).ToList();
        El<TextBlock>("UsageText").Text =
            $"{d.PartitionCount} partition(s) · {d.PartitionStyle}" +
            (withUsage.Count > 0
                ? $" · {SafetyPolicy.FormatBytes((ulong)withUsage.Sum(p => (double)p.VolumeFreeBytes!.Value))} free in mounted volumes"
                : "");
        El<TextBlock>("FreeText").Text =
            $"{SafetyPolicy.FormatBytes(d.UnallocatedBytes)} unallocated";
        El<ProgressBar>("UsageBar").Value = d.UsedPercent;

        var meta = El<WrapPanel>("MetaPanel");
        meta.Children.Clear();
        foreach (var (label, value) in MetaItems(d))
        {
            meta.Children.Add(new Border
            {
                Classes = { "pill" },
                Margin = new Thickness(0, 0, 6, 6),
                Child = new TextBlock { Text = $"{label}: {value}", FontSize = 11 }
                    .Themed(TextBlock.ForegroundProperty, "PillTextBrush"),
            }.Themed(Border.BackgroundProperty, "PillBrush"));
        }
    }

    /// <summary>
    /// Horizontal proportional disk map. Each partition shows how full its
    /// filesystem is (solid part) when the OS reports usage.
    /// </summary>
    private void BuildMap(PhysicalDisk d)
    {
        var map = El<StackPanel>("MapPanel");
        map.Children.Clear();
        if (d.SizeBytes == 0) return;
        double total = d.SizeBytes;
        int ci = 0;
        foreach (var p in d.Partitions)
        {
            double frac = Math.Max(p.SizeBytes / total, 0.015);
            var width = Math.Max(14, 560 * frac);
            var color = Color.Parse(Palette[ci++ % Palette.Length]);
            var seg = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(color, 0.45),
                Margin = new Thickness(0, 0, 3, 0),
                Width = width,
                ClipToBounds = true,
            };
            if (p.VolumeUsedPercent is { } used)
                seg.Child = new Border
                {
                    Background = new SolidColorBrush(color),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                    Width = width * Math.Clamp(used / 100.0, 0, 1),
                };
            else
                seg.Background = new SolidColorBrush(color, 0.9);
            var usage = DiskReportExporter.DescribeUsage(p);
            ToolTip.SetTip(seg,
                $"Partition {p.Number} · {DiskReportExporter.Location(p)} · {(p.FileSystem.Length > 0 ? p.FileSystem : "no filesystem")} · {SafetyPolicy.FormatBytes(p.SizeBytes)}" +
                (usage.Length > 0 ? $"\n{usage}" : ""));
            map.Children.Add(seg);
        }
        if (d.UnallocatedBytes > 0)
        {
            double frac = Math.Max((double)d.UnallocatedBytes / d.SizeBytes, 0.015);
            var free = new Border
            {
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 3, 0),
                Width = Math.Max(14, 560 * frac),
            }
            .Themed(Border.BackgroundProperty, "UnallocatedBrush")
            .Themed(Border.BorderBrushProperty, "UnallocatedBorderBrush");
            ToolTip.SetTip(free, $"Unallocated · {SafetyPolicy.FormatBytes(d.UnallocatedBytes)}");
            map.Children.Add(free);
        }
    }

    private static IEnumerable<(string, string)> MetaItems(PhysicalDisk d)
    {
        yield return ("Capacity", SafetyPolicy.FormatBytes(d.SizeBytes));
        yield return ("Unallocated", SafetyPolicy.FormatBytes(d.UnallocatedBytes));
        yield return ("Style", d.PartitionStyle.ToString());
        yield return ("Bus", d.BusType.ToString());
        if (!string.IsNullOrWhiteSpace(d.MediaType)) yield return ("Media", d.MediaType);
        yield return ("Read-only", d.IsReadOnly ? "yes" : "no");
        if (!string.IsNullOrWhiteSpace(d.SerialNumber)) yield return ("S/N", d.SerialNumber);
        if (d.IsSystem) yield return ("System", "YES — protected");
        if (!string.IsNullOrWhiteSpace(d.FileSystemSummary())) yield return ("FS", d.FileSystemSummary());
    }
}

internal static class DiskCardExtensions
{
    public static string FileSystemSummary(this PhysicalDisk d)
    {
        var fs = d.Partitions.Select(p => p.FileSystem).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct();
        return string.Join("+", fs);
    }
}
