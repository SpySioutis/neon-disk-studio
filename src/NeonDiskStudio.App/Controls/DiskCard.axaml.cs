using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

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
            (d.IsSystem ? " · ⚠ SYSTEM DISK" : "") +
            (d.IsRemovable ? " · USB/removable" : "");
        var status = El<TextBlock>("StatusText");
        var pill = El<Border>("StatusPill");
        status.Text = d.IsOnline ? "● Online" : "○ Offline";
        pill.Background = d.IsOnline
            ? new SolidColorBrush(Color.Parse("#12362B"))
            : new SolidColorBrush(Color.Parse("#3A2A16"));
        status.Foreground = d.IsOnline
            ? new SolidColorBrush(Color.Parse("#34D399"))
            : new SolidColorBrush(Color.Parse("#FBBF24"));
        El<TextBlock>("IconText").Text = d.BusType switch
        {
            BusType.USB => "🔌",
            BusType.NVMe => "⚡",
            _ => "💾",
        };

        // Horizontal proportional disk map.
        var map = El<StackPanel>("MapPanel");
        map.Children.Clear();
        if (d.SizeBytes == 0) return;
        double total = d.SizeBytes;
        int ci = 0;
        foreach (var p in d.Partitions)
        {
            double frac = Math.Max(p.SizeBytes / total, 0.015);
            var seg = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.Parse(Palette[ci++ % Palette.Length])),
                Opacity = 0.9,
                Margin = new Thickness(0, 0, 3, 0),
                Width = Math.Max(14, 560 * frac),
            };
            ToolTip.SetTip(seg, $"Partition {p.Number} · {p.FileSystem} · {SafetyPolicy.FormatBytes(p.SizeBytes)}");
            map.Children.Add(seg);
        }
        if (d.UnallocatedBytes > 0)
        {
            double frac = Math.Max((double)d.UnallocatedBytes / d.SizeBytes, 0.015);
            var free = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.Parse("#2A2E3F")),
                BorderBrush = new SolidColorBrush(Color.Parse("#3D4358")),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 3, 0),
                Width = Math.Max(14, 560 * frac),
            };
            ToolTip.SetTip(free, $"Unallocated · {SafetyPolicy.FormatBytes(d.UnallocatedBytes)}");
            map.Children.Add(free);
        }

        El<TextBlock>("UsageText").Text =
            $"{d.PartitionCount} partition(s) · {d.PartitionStyle}";
        El<TextBlock>("FreeText").Text =
            $"{SafetyPolicy.FormatBytes(d.UnallocatedBytes)} free";
        El<ProgressBar>("UsageBar").Value = d.UsedPercent;

        var meta = El<WrapPanel>("MetaPanel");
        meta.Children.Clear();
        foreach (var (label, value) in MetaItems(d))
        {
            meta.Children.Add(new Border
            {
                Classes = { "pill" },
                Background = new SolidColorBrush(Color.Parse("#1C1F2E")),
                Margin = new Thickness(0, 0, 6, 6),
                Child = new TextBlock
                {
                    Text = $"{label}: {value}",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.Parse("#C7CCDD")),
                }
            });
        }
    }

    private static IEnumerable<(string, string)> MetaItems(PhysicalDisk d)
    {
        yield return ("Capacity", SafetyPolicy.FormatBytes(d.SizeBytes));
        yield return ("Free", SafetyPolicy.FormatBytes(d.UnallocatedBytes));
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
