using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;
using NeonDiskStudio.Operations;

namespace NeonDiskStudio.App.Views;

public partial class FormatWizardView : UserControl
{
    public FormatWizardView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Bind()
    {
        if (DataContext is not MainViewModel vm) return;
        // Disks is a single ObservableCollection refilled on every scan, so
        // listen to the collection itself (the property never changes).
        vm.Disks.CollectionChanged += (_, __) => Fill();
        this.FindControl<ComboBox>("VolumeBox")!.SelectionChanged += (_, __) => UpdateInfo();
        Fill();
        this.FindControl<Button>("QuickBtn")!.Click += (_, __) => Go(true);
        this.FindControl<Button>("FullBtn")!.Click += (_, __) => Go(false);
    }

    private sealed record VolItem(char Letter, string Fs, ulong Size, string Label, int Disk);

    private void Fill()
    {
        var vm = (MainViewModel)DataContext!;
        var box = this.FindControl<ComboBox>("VolumeBox")!;
        // Keep the chosen volume across re-scans (by drive letter + disk).
        var previous = box.SelectedItem is ComboBoxItem { Tag: VolItem prev } ? prev : null;
        var items = new List<object>();
        foreach (var d in vm.Disks)
            foreach (var p in d.Partitions.Where(p => p.DriveLetter.HasValue))
            {
                var usage = DiskReportExporter.DescribeUsage(p);
                items.Add(new ComboBoxItem
                {
                    Content = $"{p.DriveLetter}:  · {(p.Label.Length > 0 ? p.Label + " · " : "")}{p.FileSystem} · {SafetyPolicy.FormatBytes(p.SizeBytes)} · Disk {d.Number}" +
                              (usage.Length > 0 ? $" · {usage}" : ""),
                    Tag = new VolItem(p.DriveLetter!.Value, p.FileSystem, p.SizeBytes, p.Label, d.Number),
                });
            }
        box.ItemsSource = items;
        if (previous is not null)
            box.SelectedItem = items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => i.Tag is VolItem v && v.Letter == previous.Letter && v.Disk == previous.Disk);
        UpdateInfo();
        if (items.Count == 0)
            this.FindControl<TextBlock>("VolumeInfo")!.Text = vm.Disks.Count == 0
                ? "No disks scanned yet."
                : "No volumes with a drive letter were found. On Windows every lettered volume appears here; the Linux backend has no drive letters, so there is nothing to pick.";
    }

    private void UpdateInfo()
    {
        var vm = (MainViewModel)DataContext!;
        var box = this.FindControl<ComboBox>("VolumeBox")!;
        var info = this.FindControl<TextBlock>("VolumeInfo")!;
        if (box.SelectedItem is ComboBoxItem ci && ci.Tag is VolItem v)
        {
            var disk = vm.Disks.FirstOrDefault(d => d.Number == v.Disk);
            info.Text = $"Volume {v.Letter}: on Disk {v.Disk} · {SafetyPolicy.FormatBytes(v.Size)} · current FS {v.Fs}" +
                        (disk is { IsSystem: true } or { IsBoot: true }
                            ? " · ⛔ this is on the SYSTEM/BOOT disk — formatting it can make the PC unbootable"
                            : "");
            var lbl = this.FindControl<TextBox>("LabelBox")!;
            if (string.IsNullOrWhiteSpace(lbl.Text)) lbl.Text = v.Label is { Length: > 0 } ? v.Label : "USB";
        }
        else info.Text = "";
    }

    private void Go(bool quick)
    {
        var vm = (MainViewModel)DataContext!;
        var box = this.FindControl<ComboBox>("VolumeBox")!;
        if (box.SelectedItem is not ComboBoxItem ci || ci.Tag is not VolItem v)
        {
            this.FindControl<TextBlock>("VolumeInfo")!.Text = "Pick a target volume first.";
            return;
        }
        var fs = (this.FindControl<ComboBox>("FsBox")!.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "NTFS";
        if (fs == "FAT32" && v.Size > SafetyPolicy.Fat32MaxFormatBytes)
        {
            this.FindControl<TextBlock>("VolumeInfo")!.Text =
                $"Windows formats FAT32 only up to 32 GB; this volume is {SafetyPolicy.FormatBytes(v.Size)}. Choose exFAT (best for USB) or NTFS.";
            return;
        }
        var label = this.FindControl<TextBox>("LabelBox")!.Text?.Trim();
        if (string.IsNullOrWhiteSpace(label)) label = "Volume";
        var disk = vm.Disks.FirstOrDefault(dd => dd.Number == v.Disk);
        var mountedWarning = $" The volume is currently mounted as {v.Letter}: — close all apps and files using it before executing.";
        vm.Preview(new PendingOperation
        {
            Kind = OperationKind.FormatVolume,
            Title = $"{(quick ? "Quick" : "Full")} format {v.Letter}: as {fs}",
            Description = SafetyPolicy.DescribeConsequences(new PendingOperation
            {
                Kind = OperationKind.FormatVolume,
                Parameters = new() { ["filesystem"] = fs, ["quick"] = quick ? "true" : "false" },
            }, disk) + $" Label “{label}”." + mountedWarning,
            DiskNumber = v.Disk,
            Severity = OperationSeverity.Destructive,
            RequiresTypedConfirmation = true,
            Parameters = new()
            {
                ["letter"] = v.Letter.ToString(),
                ["filesystem"] = fs,
                ["label"] = label,
                ["quick"] = quick ? "true" : "false",
            },
        });
    }
}
