using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.App.Dialogs;

public sealed class CreatePartitionDialog : Window
{
    public string SizeText { get; private set; } = "";
    public string Letter { get; private set; } = "";
    public string Label { get; private set; } = "Volume";
    public string FileSystem { get; private set; } = "NTFS";

    private CreatePartitionDialog(int diskNumber)
    {
        Title = $"Create partition on Disk {diskNumber}";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;

        var root = new StackPanel { Spacing = 10, Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = $"New partition on Disk {diskNumber}", Classes = { "h2" } });
        var size = new TextBox { Watermark = "Size, e.g. 50GB (empty = maximum)" };
        var letter = new TextBox { Watermark = "Drive letter, e.g. E (optional)", MaxLength = 1 };
        var label = new TextBox { Watermark = "Label", Text = "Volume" };
        var fs = new ComboBox { SelectedIndex = 2, ItemsSource = new[] { "FAT32", "exFAT", "NTFS", "ReFS" } };
        root.Children.Add(size); root.Children.Add(letter); root.Children.Add(label); root.Children.Add(fs);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", Classes = { "ghost" } };
        var go = new Button { Content = "Preview", Classes = { "primary" } };
        cancel.Click += (_, __) => Close(false);
        go.Click += (_, __) =>
        {
            SizeText = size.Text?.Trim() ?? "";
            Letter = letter.Text?.Trim().ToUpperInvariant() ?? "";
            Label = string.IsNullOrWhiteSpace(label.Text) ? "Volume" : label.Text.Trim();
            FileSystem = fs.SelectedItem?.ToString() ?? "NTFS";
            Close(true);
        };
        buttons.Children.Add(cancel); buttons.Children.Add(go);
        root.Children.Add(buttons);
        Content = root;
    }

    public static async Task<PendingOperation?> ShowAsync(Window owner, PhysicalDisk disk)
    {
        var dlg = new CreatePartitionDialog(disk.Number);
        var ok = await dlg.ShowDialog<bool>(owner);
        if (!ok) return null;
        return new PendingOperation
        {
            Kind = OperationKind.CreatePartition,
            Title = $"Create partition on Disk {disk.Number}",
            Description = $"A new {dlg.FileSystem} partition{(string.IsNullOrEmpty(dlg.SizeText) ? " using all available space" : $" of {dlg.SizeText}")} will be created on Disk {disk.Number} with label “{dlg.Label}”.",
            DiskNumber = disk.Number,
            Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.CreatePartition),
            Parameters = new()
            {
                ["size"] = dlg.SizeText,
                ["letter"] = dlg.Letter,
                ["label"] = dlg.Label,
                ["filesystem"] = dlg.FileSystem,
            },
        };
    }
}
