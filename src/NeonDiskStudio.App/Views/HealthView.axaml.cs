using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using NeonDiskStudio.App.Services;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.App.Views;

public partial class HealthView : UserControl
{
    public HealthView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private MainViewModel? _bound;

    private void Bind()
    {
        if (DataContext is not MainViewModel vm || ReferenceEquals(vm, _bound)) return;
        _bound = vm;
        this.FindControl<TextBlock>("SourceText")!.Text = OperatingSystem.IsWindows()
            ? "SMART readings come straight from Windows (reliability counters + MSStorageDriver failure prediction). Anything the device does not report is shown as “not reported” — never invented."
            : "SMART readings come from smartctl (smartmontools 7.0+), which usually needs root on Linux. Anything the device does not report is shown as “not reported” — never invented.";
        // SMART is read only while this page is on screen (each read starts PowerShell
        // or smartctl): on selection changes while visible, and when the page is shown.
        vm.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedDisk) && IsOnScreen) await RenderAsync(vm);
        };
        AttachedToVisualTree += async (_, __) => await RenderAsync(vm);
        vm.HealthLoaded += disk => { if (IsOnScreen && ReferenceEquals(disk, vm.SelectedDisk)) Render(vm); };
        this.FindControl<Button>("RefreshBtn")!.Click += async (_, __) => await RenderAsync(vm, force: true);
    }

    private bool IsOnScreen => VisualRoot is not null;

    private static string NA<T>(T? v, string suffix = "") where T : struct =>
        v is null ? "not reported by device" : $"{v}{suffix}";

    private async Task RenderAsync(MainViewModel vm, bool force = false)
    {
        Render(vm);
        var d = vm.SelectedDisk;
        if (d is null || (!force && d.Smart.Status != HealthStatus.Unknown)) return;
        this.FindControl<TextBlock>("LoadingText")!.Text = "Reading SMART data…";
        await vm.LoadHealthAsync(d); // HealthLoaded re-renders when it finishes
    }

    private void Render(MainViewModel vm)
    {
        var d = vm.SelectedDisk;
        this.FindControl<Border>("Card")!.IsVisible = d is not null;
        this.FindControl<TextBlock>("HintText")!.IsVisible = d is null;
        if (d is null) return;
        this.FindControl<TextBlock>("TitleText")!.Text = d.DisplayName;
        var s = d.Smart;
        this.FindControl<TextBlock>("LoadingText")!.Text = s.Status == HealthStatus.Unknown ? "Reading SMART data…" : "";

        var status = this.FindControl<TextBlock>("StatusText")!;
        string brushKey;
        (status.Text, brushKey) = s.Status switch
        {
            HealthStatus.Healthy => ("● Healthy", "OkTextBrush"),
            HealthStatus.Warning => ("● Warning — keep a current backup and watch this disk", "WarnTextBrush"),
            HealthStatus.Critical => ("● CRITICAL — back up immediately", "DangerTextBrush"),
            HealthStatus.Unknown => ("○ Not read yet", "MutedBrush"),
            _ => ("○ Unsupported / not reported", "MutedBrush"),
        };
        status.Themed(TextBlock.ForegroundProperty, brushKey);

        var findings = this.FindControl<TextBlock>("FindingsText")!;
        findings.IsVisible = s.Findings.Count > 0;
        findings.Text = string.Join("\n", s.Findings.Select(f => "• " + f));

        this.FindControl<TextBlock>("TempText")!.Text = NA(s.TemperatureCelsius, " °C");
        this.FindControl<TextBlock>("PohText")!.Text = NA(s.PowerOnHours, " h");
        this.FindControl<TextBlock>("CycText")!.Text = NA(s.PowerCycleCount);
        this.FindControl<TextBlock>("WearText")!.Text = NA(s.WearLevelPercent, " %");
        this.FindControl<TextBlock>("SectorsText")!.Text =
            s.ReallocatedSectors is null && s.PendingSectors is null && s.UncorrectableSectors is null
                ? "not reported by device"
                : $"reallocated {s.ReallocatedSectors?.ToString() ?? "n/a"} · pending {s.PendingSectors?.ToString() ?? "n/a"} · uncorrectable {s.UncorrectableSectors?.ToString() ?? "n/a"}";
        this.FindControl<TextBlock>("ErrorsText")!.Text = NA(s.MediaErrors);
        this.FindControl<TextBlock>("FailText")!.Text = s.FailurePredicted is null ? "not reported by device" : (s.FailurePredicted.Value ? "YES" : "no");
        this.FindControl<TextBlock>("ReadingSourceText")!.Text = s.Source.Length > 0 ? s.Source : "—";
        this.FindControl<TextBlock>("NoteText")!.Text = string.IsNullOrWhiteSpace(s.Note)
            ? "Missing values mean the device or controller does not expose them — not a failure."
            : s.Note;
    }
}
