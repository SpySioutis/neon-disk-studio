using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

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
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Disks)) Fill();
        };
        Fill();
        this.FindControl<Button>("QuickBtn")!.Click += (_, __) => Go(true);
        this.FindControl<Button>("FullBtn")!.Click += (_, __) => Go(false);
    }

    private sealed record VolItem(char Letter, string Fs, ulong Size, string Label, int Disk);

    private void Fill()
    {
        var vm = (MainViewModel)DataContext!;
        var box = this.FindControl<ComboBox>("VolumeBox")!;
        var items = new List<object>();
        foreach (var d in vm.Disks)
            foreach (var p in d.Partitions.Where(p => p.DriveLetter.HasValue))
                items.Add(new ComboBoxItem
                {
                    Content = $"{p.DriveLetter}:  · {p.FileSystem} · {SafetyPolicy.FormatBytes(p.SizeBytes)} · Disk {d.Number}",
                    Tag = new VolItem(p.DriveLetter!.Value, p.FileSystem, p.SizeBytes, p.Label, d.Number),
                });
        box.ItemsSource = items;
        box.SelectionChanged += (_, __) =>
        {
            var info = this.FindControl<TextBlock>("VolumeInfo")!;
            if (box.SelectedItem is ComboBoxItem ci && ci.Tag is VolItem v)
            {
                info.Text = $"Volume {v.Letter}: on Disk {v.Disk} · {SafetyPolicy.FormatBytes(v.Size)} · current FS {v.Fs}" +
                            (v.Disk == 0 ? " · ⚠ careful: low disk numbers need extra attention — verify the model" : "");
                var fs = this.FindControl<ComboBox>("FsBox")!;
                var lbl = this.FindControl<TextBox>("LabelBox")!;
                if (string.IsNullOrWhiteSpace(lbl.Text)) lbl.Text = v.Label is { Length: > 0 } ? v.Label : "USB";
            }
            else info.Text = "";
        };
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
