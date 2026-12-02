using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;

namespace NeonDiskStudio.App.Views;

public partial class HealthView : UserControl
{
    public HealthView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Bind()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.PropertyChanged += async (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.SelectedDisk)) await RenderAsync();
        };
        this.FindControl<Button>("RefreshBtn")!.Click += async (_, __) => await RenderAsync(true);
        _ = RenderAsync();
    }

    private static string NA<T>(T? v, string suffix = "") where T : struct =>
        v is null ? "not reported by device" : $"{v}{suffix}";

    private async Task RenderAsync(bool force = false)
    {
        var vm = (MainViewModel)DataContext!;
        var d = vm.SelectedDisk;
        this.FindControl<Border>("Card")!.IsVisible = d is not null;
        this.FindControl<TextBlock>("HintText")!.IsVisible = d is null;
        if (d is null) return;
        this.FindControl<TextBlock>("TitleText")!.Text = d.DisplayName;
        if (force || (!d.Smart.IsSupported && d.Smart.Status == Core.Models.HealthStatus.Unknown))
            await vm.LoadHealthAsync(d);
        var s = d.Smart;
        var status = this.FindControl<TextBlock>("StatusText")!;
        status.Text = s.Status switch
        {
            Core.Models.HealthStatus.Healthy => "● Healthy",
            Core.Models.HealthStatus.Warning => "● Warning",
            Core.Models.HealthStatus.Critical => "● CRITICAL — back up immediately",
            _ => "○ Unsupported / not reported",
        };
        this.FindControl<TextBlock>("TempText")!.Text = NA(s.TemperatureCelsius, " °C");
        this.FindControl<TextBlock>("PohText")!.Text = NA(s.PowerOnHours, " h");
        this.FindControl<TextBlock>("CycText")!.Text = NA(s.PowerCycleCount);
        this.FindControl<TextBlock>("WearText")!.Text = NA(s.WearLevelPercent, " %");
        this.FindControl<TextBlock>("FailText")!.Text = s.FailurePredicted is null ? "not reported by device" : (s.FailurePredicted.Value ? "YES" : "no");
        this.FindControl<TextBlock>("NoteText")!.Text = string.IsNullOrWhiteSpace(s.Note)
            ? "Values above come from Windows storage APIs. Missing values mean the device or controller does not expose them — not a failure."
            : s.Note;
    }
}
