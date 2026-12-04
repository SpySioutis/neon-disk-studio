using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NeonDiskStudio.App.Dialogs;
using NeonDiskStudio.App.Services;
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
        El<Button>("OnboardStart").Click += (_, __) => _vm.DismissOnboarding();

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
        _vm.ExportRequested += kind => Dispatcher.UIThread.Post(async () => await ExportReportAsync(kind));
        _vm.ShutdownRequested += () => Dispatcher.UIThread.Post(Close);
        _vm.PendingQueue.CollectionChanged += (_, __) => Dispatcher.UIThread.Post(UpdateQueueBar);
        UpdateQueueBar();

        El<Border>("OnboardingOverlay").IsVisible = _vm.ShowOnboarding;
        El<TextBlock>("AdminBadge").Themed(TextBlock.ForegroundProperty, _vm.IsAdmin ? "OkTextBrush" : "WarnTextBrush");
        ApplyLanguage();
        _vm.SettingsChanged += _ => ApplyLanguage();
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

    /// <summary>Shell texts (navigation, header, welcome tour) in the selected language.</summary>
    private void ApplyLanguage()
    {
        var t = _vm.Strings;
        El<TextBlock>("NavDashboardText").Text = t["nav.dashboard"];
        El<TextBlock>("NavInspectorText").Text = t["nav.inspector"];
        El<TextBlock>("NavFormatText").Text = t["nav.format"];
        El<TextBlock>("NavHealthText").Text = t["nav.health"];
        El<TextBlock>("NavActivityText").Text = t["nav.activity"];
        El<TextBlock>("NavSettingsText").Text = t["nav.settings"];
        El<TextBlock>("PaletteHintText").Text = t["nav.paletteHint"];
        El<TextBox>("SearchBox").Watermark = t["header.search"];
        El<Button>("PaletteBtn").Content = t["header.commands"];
        El<Button>("RescanBtn").Content = t["header.rescan"];
        El<TextBox>("PaletteBox").Watermark = t["cmd.paletteHint"];
        El<TextBlock>("AdminBadge").Text = t[_vm.IsAdmin ? "badge.admin" : "badge.notElevated"];
        El<TextBlock>("OnboardTitle").Text = t["onboarding.title"];
        El<TextBlock>("OnboardTagline").Text = t["app.tagline"];
        El<TextBlock>("OnboardBody").Text = t["onboarding.body"];
        El<Button>("OnboardStart").Content = t["onboarding.start"];
        El<TextBlock>("OnboardPriv").Text = _vm.IsAdmin
            ? t["onboarding.admin"]
            : t[OperatingSystem.IsWindows() ? "onboarding.tipWindows" : "onboarding.tipLinux"];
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
        // Enter after typing a query runs the highlighted result, else the first match.
        if ((El<ListBox>("PaletteList").SelectedItem as PaletteCommand ?? _vm.PaletteResults.FirstOrDefault()) is { } cmd)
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
        // Show the disk recorded at preview — never whatever now carries that number.
        var disk = _vm.TargetFor(op);
        if (disk is null && op.DiskNumber >= 0)
        {
            _vm.Discard(op, "The target disk changed before the confirmation opened (re-numbered or replaced). Nothing was done — re-scan and start again.");
            return;
        }
        var result = await ConfirmDialog.ShowAsync(this, op, disk, _vm.RenderPlan(op), _vm.CanExecuteOperations);
        if (!result.Confirmed) { _vm.Discard(op); return; }
        // Pass what was really acknowledged: ExecuteAsync re-checks the (possibly
        // re-scanned) target, so a disk that only *now* is the system disk is refused.
        await _vm.ExecuteAsync(op, result.SystemDiskAcknowledged);
    }

    /// <summary>The single export path for the palette and Settings (save dialog → write → toast).</summary>
    private async Task ExportReportAsync(string format)
    {
        IStorageFile? file;
        try
        {
            file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export disk report",
                SuggestedFileName = $"disk-report-{DateTime.Now:yyyyMMdd-HHmm}.{format}",
                DefaultExtension = format,
                ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType(format.ToUpperInvariant() + " report") { Patterns = ["*." + format] }],
            });
        }
        catch (Exception ex)
        {
            _vm.ReportExportFailed(ex.Message);
            return;
        }
        if (file is null) return; // cancelled

        var path = file.TryGetLocalPath() ?? file.Name;
        try
        {
            var content = _vm.BuildReport(format);
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek) stream.SetLength(0); // never leave a tail of an older, longer file
            await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await writer.WriteAsync(content);
        }
        catch (Exception ex)
        {
            _vm.ReportExportFailed(ex.Message);
            return;
        }
        finally
        {
            file.Dispose();
        }
        _vm.ReportExported(format, path);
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
