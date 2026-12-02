using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using NeonDiskStudio.App.Dialogs;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.App.Views;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Privilege;

namespace NeonDiskStudio.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Dictionary<string, UserControl> _pages = new();
    private DispatcherTimer? _toastTimer;

    public MainWindow() : this(new MainViewModel()) { }

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        BuildPages();
        Wire();
        ShowPage("dashboard");
        UpdateNav();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private T El<T>(string name) where T : Control =>
        this.FindControl<T>(name) ?? throw new InvalidOperationException("Missing: " + name);

    private void BuildPages()
    {
        _pages["dashboard"] = new DashboardView { DataContext = _vm };
        _pages["inspector"] = new InspectorView { DataContext = _vm };
        _pages["format"] = new FormatWizardView { DataContext = _vm };
        _pages["health"] = new HealthView { DataContext = _vm };
        _pages["activity"] = new ActivityView { DataContext = _vm };
        _pages["settings"] = new SettingsView { DataContext = _vm };
    }

    private void Wire()
    {
        El<Button>("NavDashboard").Click += (_, __) => ShowPage("dashboard");
        El<Button>("NavInspector").Click += (_, __) => ShowPage("inspector");
        El<Button>("NavFormat").Click += (_, __) => ShowPage("format");
        El<Button>("NavHealth").Click += (_, __) => ShowPage("health");
        El<Button>("NavActivity").Click += (_, __) => ShowPage("activity");
        El<Button>("NavSettings").Click += (_, __) => ShowPage("settings");
        El<Button>("RescanBtn").Click += async (_, __) => await _vm.RescanHardwareAsync();
        El<Button>("PaletteBtn").Click += (_, __) => OpenPalette();
        El<Button>("OnboardStart").Click += (_, __) => _vm.ShowOnboarding = false;

        var search = El<TextBox>("SearchBox");
        search.TextChanged += (_, __) => _vm.Search = search.Text ?? "";

        El<TextBox>("PaletteBox").TextChanged += (_, __) =>
        {
            _vm.PaletteQuery = El<TextBox>("PaletteBox").Text ?? "";
            El<ListBox>("PaletteList").ItemsSource = _vm.PaletteResults;
        };
        El<ListBox>("PaletteList").DoubleTapped += async (_, __) => await RunPaletteSelectionAsync();
        El<ListBox>("PaletteList").KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) await RunPaletteSelectionAsync();
        };
        El<Border>("PaletteOverlay").PointerPressed += (_, e) =>
        {
            if (e.Source == El<Border>("PaletteOverlay")) ClosePalette();
        };

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentPage)) ShowPage(_vm.CurrentPage);
            if (e.PropertyName == nameof(MainViewModel.ShowOnboarding))
                El<Border>("OnboardingOverlay").IsVisible = _vm.ShowOnboarding;
            if (e.PropertyName == nameof(MainViewModel.PaletteOpen) && !_vm.PaletteOpen) ClosePalette();
        };
        _vm.RequestConfirm += op => Dispatcher.UIThread.Post(async () => await ConfirmAndRunAsync(op));
        _vm.Notify += (msg, ok) => Dispatcher.UIThread.Post(() => Toast(msg, ok));
        _vm.ExportRequested += kind => Dispatcher.UIThread.Post(async () => await QuickExportAsync(kind));
        _vm.PendingQueue.CollectionChanged += (_, __) => Dispatcher.UIThread.Post(UpdateQueueBar);
        UpdateQueueBar();

        El<Border>("OnboardingOverlay").IsVisible = _vm.ShowOnboarding;
        El<TextBlock>("OnboardPriv").Text = _vm.IsAdmin
            ? "Running as Administrator — full power unlocked."
            : "Tip: " + PrivilegeChecker.ElevationHint;
        El<TextBlock>("AdminBadge").Text = _vm.IsAdmin ? "🛡 Administrator" : "⚠ Not elevated";
        El<TextBlock>("AdminBadge").Foreground = _vm.IsAdmin
            ? new SolidColorBrush(Color.Parse("#34D399"))
            : new SolidColorBrush(Color.Parse("#FBBF24"));
        El<TextBlock>("BackendBadge").Text = _vm.BackendName + " · " + _vm.BackendDetails;

        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                OpenPalette();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && El<Border>("PaletteOverlay").IsVisible)
                ClosePalette();
            else if (e.Key == Key.Enter && El<Border>("PaletteOverlay").IsVisible)
                await RunPaletteSelectionAsync();
        };
    }

    private void ShowPage(string page)
    {
        if (!_pages.TryGetValue(page, out var view)) page = "dashboard";
        _vm.CurrentPage = page;
        El<ContentControl>("PageHost").Content = _pages[page];
        UpdateNav();
    }

    private void UpdateNav()
    {
        foreach (var (key, btn) in new[]
                 {
                     ("dashboard", "NavDashboard"), ("inspector", "NavInspector"), ("format", "NavFormat"),
                     ("health", "NavHealth"), ("activity", "NavActivity"), ("settings", "NavSettings"),
                 })
        {
            var b = El<Button>(btn);
            if (key == _vm.CurrentPage) b.Classes.Add("active");
            else b.Classes.Remove("active");
        }
    }

    private void OpenPalette()
    {
        El<Border>("PaletteOverlay").IsVisible = true;
        El<ListBox>("PaletteList").ItemsSource = _vm.PaletteResults;
        var box = El<TextBox>("PaletteBox");
        box.Text = "";
        box.Focus();
    }

    private void ClosePalette() => El<Border>("PaletteOverlay").IsVisible = false;

    private async Task RunPaletteSelectionAsync()
    {
        if (El<ListBox>("PaletteList").SelectedItem is PaletteCommand cmd)
        {
            ClosePalette();
            await _vm.RunPaletteCommandAsync(cmd);
            ShowPage(_vm.CurrentPage);
        }
    }

    private void UpdateQueueBar()
    {
        var bar = El<Border>("QueueBar");
        bar.IsVisible = _vm.PendingQueue.Count > 0;
        if (_vm.PendingQueue.Count > 0)
            El<TextBlock>("QueueText").Text =
                string.Join("  ·  ", _vm.PendingQueue.Select(q => q.Title)) +
                "  — confirm or cancel in the dialog.";
    }

    private async Task ConfirmAndRunAsync(PendingOperation op)
    {
        var disk = _vm.Disks.FirstOrDefault(d => d.Number == op.DiskNumber);
        var ok = await ConfirmDialog.ShowAsync(this, op, disk);
        if (!ok) { _vm.Discard(op); return; }
        await _vm.ExecuteAsync(op);
    }

    private async Task QuickExportAsync(string kind)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export disk report",
            DefaultExtension = kind,
            Filters = [new FileDialogFilter { Name = kind.ToUpper(), Extensions = [kind] }],
        };
        var path = await dlg.ShowAsync(this);
        if (string.IsNullOrWhiteSpace(path)) return;
        var content = kind == "csv"
            ? Operations.DiskReportExporter.ToCsv(_vm.Disks)
            : Operations.DiskReportExporter.ToTxt(_vm.Disks);
        await File.WriteAllTextAsync(path, content);
        _vm.Log.Success($"Disk report exported ({kind.ToUpper()})", path);
        Toast($"Report saved to {path}", true);
    }

    private void Toast(string message, bool ok)
    {
        El<TextBlock>("ToastText").Text = (ok ? "✓ " : "✕ ") + message;
        El<Border>("ToastBar").IsVisible = true;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _toastTimer.Tick += (_, __) => { El<Border>("ToastBar").IsVisible = false; _toastTimer?.Stop(); };
        _toastTimer.Start();
    }
}
