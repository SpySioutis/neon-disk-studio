using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.App.Dialogs;

public sealed class CreatePartitionDialog : Window
{
    public string SizeText { get; private set; } = "";
    public string Letter { get; private set; } = "";
    public string Label { get; private set; } = "Volume";
    public string FileSystem { get; private set; } = "NTFS";

    private CreatePartitionDialog(PhysicalDisk disk)
    {
        var diskNumber = disk.Number;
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
        // ItemsSource before SelectedIndex: an index set on an empty list does not stick.
        var fs = new ComboBox { ItemsSource = SafetyPolicy.SupportedFileSystems };
        fs.SelectedIndex = 2; // NTFS
        var error = new TextBlock { Foreground = Avalonia.Media.Brushes.OrangeRed, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };
        root.Children.Add(size); root.Children.Add(letter); root.Children.Add(label); root.Children.Add(fs); root.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", Classes = { "ghost" } };
        var go = new Button { Content = "Preview", Classes = { "primary" } };
        cancel.Click += (_, __) => Close(false);
        go.Click += (_, __) =>
        {
            var sizeText = (size.Text?.Trim() ?? "").ToUpperInvariant();
            var letterText = letter.Text?.Trim().ToUpperInvariant() ?? "";
            var labelText = string.IsNullOrWhiteSpace(label.Text) ? "Volume" : label.Text.Trim();
            var fsText = fs.SelectedItem?.ToString() ?? "NTFS";
            // Empty size = all unallocated space (an upper bound for the new partition).
            var plannedBytes = SafetyPolicy.TryParseSizeBytes(sizeText, out var parsed) ? parsed : disk.UnallocatedBytes;
            string? problem =
                sizeText.Length > 0 && !SafetyPolicy.IsValidSizeText(sizeText) ? "Size must be a number with a unit, e.g. 500MB, 50GB, 1.5TB — or empty for maximum." :
                fsText == "FAT32" && plannedBytes > SafetyPolicy.Fat32MaxFormatBytes ? "Windows formats FAT32 only up to 32 GB — choose exFAT or NTFS, or enter a size of 32GB or less." :
                letterText.Length > 0 && !SafetyPolicy.IsValidDriveLetter(letterText) ? "Drive letter must be a single letter A–Z." :
                !SafetyPolicy.IsValidLabel(labelText) ? "Label must be at most 32 characters." :
                null;
            if (problem is not null)
            {
                error.Text = problem;
                error.IsVisible = true;
                return;
            }
            SizeText = sizeText;
            Letter = letterText;
            Label = labelText;
            FileSystem = fsText;
            Close(true);
        };
        buttons.Children.Add(cancel); buttons.Children.Add(go);
        root.Children.Add(buttons);
        Content = root;
    }

    public static async Task<PendingOperation?> ShowAsync(Window owner, PhysicalDisk disk)
    {
        var dlg = new CreatePartitionDialog(disk);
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
