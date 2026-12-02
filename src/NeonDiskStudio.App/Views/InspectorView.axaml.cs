using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Operations;

namespace NeonDiskStudio.App.Views;

public partial class InspectorView : UserControl
{
    public InspectorView()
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
            if (e.PropertyName is nameof(MainViewModel.SelectedDisk)) Render();
        };
        Render();

        Btn("BtnOnline").Click += (_, __) => vm.QueueOnline();
        Btn("BtnOffline").Click += (_, __) => vm.QueueOffline();
        Btn("BtnInitGpt").Click += (_, __) => QueueInit("GPT");
        Btn("BtnInitMbr").Click += (_, __) => QueueInit("MBR");
        Btn("BtnClearRo").Click += (_, __) => vm.QueueReadOnly(false);
        Btn("BtnSetRo").Click += (_, __) => vm.QueueReadOnly(true);
        Btn("BtnGpt").Click += (_, __) => vm.QueueConvert(true);
        Btn("BtnMbr").Click += (_, __) => vm.QueueConvert(false);
        Btn("BtnClean").Click += (_, __) => vm.QueueClean(false);
        Btn("BtnCleanAll").Click += (_, __) => vm.QueueClean(true);
        Btn("BtnCopy").Click += (_, __) =>
        {
            if (vm.SelectedDisk is not null)
            {
                var text = Operations.DiskReportExporter.ToTxt(new[] { vm.SelectedDisk });
                TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(text);
                vm.Log.Info("Disk details copied to clipboard.", vm.SelectedDisk.DisplayName);
            }
        };
        Btn("BtnNewPart").Click += async (_, __) =>
        {
            if (vm.SelectedDisk is null || TopLevel.GetTopLevel(this) is not Window owner) return;
            var op = await Dialogs.CreatePartitionDialog.ShowAsync(owner, vm.SelectedDisk);
            if (op is not null) vm.Preview(op);
        };
        Btn("BtnExtend").Click += (_, __) =>
        {
            if (vm.SelectedDisk is not null && Part() is { } p)
            {
                vm.Preview(new PendingOperation
                {
                    Kind = OperationKind.ExtendPartition,
                    Title = $"Extend partition {p.Number} on Disk {vm.SelectedDisk.Number}",
                    Description = $"Partition {p.Number} will grow into immediately following contiguous free space. Only possible where free space directly follows the partition.",
                    DiskNumber = vm.SelectedDisk.Number,
                    PartitionNumber = p.Number,
                    Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.ExtendPartition),
                    Parameters = p.DriveLetter is null ? new() : new() { ["letter"] = p.DriveLetter.ToString()! },
                });
            }
        };
        Btn("BtnShrink").Click += (_, __) => SizeDialog("Shrink partition to…", "New size, e.g. 50GB", size =>
        {
            if (vm.SelectedDisk is not null && Part() is { } p)
            {
                vm.Preview(new PendingOperation
                {
                    Kind = OperationKind.ShrinkPartition,
                    Title = $"Shrink partition {p.Number} to {size}",
                    Description = $"Partition {p.Number} on Disk {vm.SelectedDisk.Number} will shrink to {size}, freeing the remainder. Requires movable file layout; fails safely otherwise.",
                    DiskNumber = vm.SelectedDisk.Number,
                    PartitionNumber = p.Number,
                    Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.ShrinkPartition),
                    RequiresTypedConfirmation = true,
                    Parameters = p.DriveLetter is null
                        ? new() { ["size"] = size }
                        : new() { ["size"] = size, ["letter"] = p.DriveLetter.ToString()! },
                });
            }
            return Task.CompletedTask;
        });
        Btn("BtnDelPart").Click += (_, __) =>
        {
            if (vm.SelectedDisk is not null && Part() is { } p)
                vm.Preview(OperationBuilder.DeletePartition(vm.SelectedDisk, p));
        };
        Btn("BtnAssign").Click += (_, __) => LetterDialog("Assign drive letter", async letter =>
        {
            if (vm.SelectedDisk is not null && Part() is { } p)
            {
                vm.Preview(new PendingOperation
                {
                    Kind = OperationKind.AssignLetter,
                    Title = $"Assign letter {letter} to partition {p.Number}",
                    Description = $"Partition {p.Number} on Disk {vm.SelectedDisk.Number} will be mounted as {letter}:.",
                    DiskNumber = vm.SelectedDisk.Number,
                    PartitionNumber = p.Number,
                    Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.AssignLetter),
                    Parameters = new() { ["letter"] = letter },
                });
            }
            await Task.CompletedTask;
        });
        Btn("BtnUnletter").Click += (_, __) =>
        {
            if (vm.SelectedDisk is not null && Part() is { } p)
                vm.Preview(new PendingOperation
                {
                    Kind = OperationKind.RemoveLetter,
                    Title = $"Remove drive letter from partition {p.Number}",
                    Description = "The partition stays intact; only its mount letter is removed. Data is preserved.",
                    DiskNumber = vm.SelectedDisk.Number,
                    PartitionNumber = p.Number,
                    Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.RemoveLetter),
                    Parameters = p.DriveLetter is null ? new() : new() { ["letter"] = p.DriveLetter.ToString()! },
                });
        };
        Btn("BtnActive").Click += (_, __) =>
        {
            if (vm.SelectedDisk is not null && Part() is { } p)
                vm.Preview(new PendingOperation
                {
                    Kind = OperationKind.SetActivePartition,
                    Title = $"Mark partition {p.Number} active",
                    Description = "Only valid on MBR disks. The BIOS will boot from this partition.",
                    DiskNumber = vm.SelectedDisk.Number,
                    PartitionNumber = p.Number,
                    Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.SetActivePartition),
                });
        };
    }

    private Button Btn(string n) => this.FindControl<Button>(n)!;

    private void QueueInit(string style)
    {
        var vm = (MainViewModel)DataContext!;
        if (vm.SelectedDisk is null) return;
        vm.Preview(new PendingOperation
        {
            Kind = OperationKind.InitializeDisk,
            Title = $"Initialize Disk {vm.SelectedDisk.Number} as {style}",
            Description = $"Disk {vm.SelectedDisk.Number} ({vm.SelectedDisk.Model}) will be initialized with a {style} partition table. Required before first use of a brand-new disk.",
            DiskNumber = vm.SelectedDisk.Number,
            Severity = Core.Safety.SafetyPolicy.Classify(OperationKind.InitializeDisk),
            Parameters = new() { ["style"] = style },
        });
    }

    private void Render()
    {
        var vm = (MainViewModel)DataContext!;
        var d = vm.SelectedDisk;
        this.FindControl<Border>("DetailCard")!.IsVisible = d is not null;
        this.FindControl<TextBlock>("HintText")!.IsVisible = d is null;
        if (d is null) return;
        var needsInit = d.PartitionStyle is Core.Models.PartitionStyle.RAW or Core.Models.PartitionStyle.Unknown;
        this.FindControl<StackPanel>("InitRow")!.IsVisible = needsInit;
        this.FindControl<TextBlock>("TitleText")!.Text = d.DisplayName;
        this.FindControl<TextBlock>("MetaText")!.Text =
            $"Model {d.Model} · S/N {(string.IsNullOrWhiteSpace(d.SerialNumber) ? "n/a" : d.SerialNumber)} · " +
            $"FW {d.FirmwareVersion} · {Core.Safety.SafetyPolicy.FormatBytes(d.SizeBytes)} · {d.PartitionStyle} · {d.BusType} · " +
            $"{(d.IsOnline ? "Online" : "Offline")} · Read-only {(d.IsReadOnly ? "YES" : "no")}" +
            (d.IsSystem ? " · ⚠ SYSTEM DISK — destructive workflows blocked" : "");
        var list = this.FindControl<ListBox>("PartList")!;
        list.ItemsSource = d.Partitions.Select(p =>
            $"#{p.Number}  {(p.DriveLetter is null ? "—" : p.DriveLetter + ":")}  {p.FileSystem,-6}  " +
            $"{Core.Safety.SafetyPolicy.FormatBytes(p.SizeBytes),10}  off {p.OffsetBytes / 1024}K  {p.Label}" +
            (p.IsSystem ? "  [system]" : "") + (p.IsBoot ? "  [boot]" : "")).ToList();
        // keep parallel reference for actions
        list.Tag = d.Partitions;
        // Rebind selection mapping: store partitions on Tag, resolve in Part()
        this.FindControl<TextBlock>("PrivText")!.Text = vm.SupportsPrivilegedOps
            ? (vm.IsAdmin ? "Running elevated — operations can execute." : "⚠ Not elevated: operations will fail until you restart as Administrator.")
            : "Read-only backend (non-Windows): privileged operations are disabled here. On Windows all actions below execute for real.";
    }

    // Resolve the selected partition via the Tag list (display strings are bound, not objects).
    private PartitionInfo? Part()
    {
        var list = this.FindControl<ListBox>("PartList")!;
        if (list.Tag is List<PartitionInfo> parts && list.SelectedIndex >= 0 && list.SelectedIndex < parts.Count)
            return parts[list.SelectedIndex];
        return null;
    }

    private void SizeDialog(string title, string watermark, Func<string, Task> onOk)
    {
        var owner = TopLevel.GetTopLevel(this) as Window;
        var dlg = new Window
        {
            Title = title, Width = 340, Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var box = new TextBox { Watermark = watermark, Margin = new Avalonia.Thickness(0, 8, 0, 8) };
        var ok = new Button { Content = "Continue", Classes = { "primary" } };
        ok.Click += async (_, __) =>
        {
            var size = box.Text?.Trim() ?? "";
            if (size.Length >= 2) { dlg.Close(); await onOk(size); }
            else box.Watermark = "Enter a size like 50GB, 500MB";
        };
        dlg.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 6,
            Children = { new TextBlock { Text = title, Classes = { "h2" } }, box, ok }
        };
        dlg.ShowDialog(owner!);
    }

    private void LetterDialog(string title, Func<string, Task> onOk)
    {
        var owner = TopLevel.GetTopLevel(this) as Window;
        var dlg = new Window
        {
            Title = title, Width = 340, Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var box = new TextBox { Watermark = "Letter, e.g. E", MaxLength = 1, Margin = new Avalonia.Thickness(0, 8, 0, 8) };
        var ok = new Button { Content = "Continue", Classes = { "primary" } };
        ok.Click += async (_, __) =>
        {
            var letter = box.Text?.Trim().ToUpperInvariant();
            if (letter?.Length == 1 && char.IsLetter(letter[0])) { dlg.Close(); await onOk(letter); }
            else box.Watermark = "Enter a single letter A–Z";
        };
        dlg.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 6,
            Children = { new TextBlock { Text = title, Classes = { "h2" } }, box, ok }
        };
        dlg.ShowDialog(owner!);
    }
}
