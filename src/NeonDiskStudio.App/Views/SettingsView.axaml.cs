using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using NeonDiskStudio.App.Services;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Privilege;
using NeonDiskStudio.Core.Settings;

namespace NeonDiskStudio.App.Views;

public partial class SettingsView : UserControl
{
    private static readonly (string Name, string Hex)[] Accents =
    [
        ("Purple", ThemeService.DefaultAccent), ("Cyan", "#22D3EE"), ("Blue", "#3B82F6"),
        ("Pink", "#EC4899"), ("Green", "#34D399"), ("Amber", "#FBBF24"),
    ];

    public SettingsView()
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

        // Every change goes through the view model, which saves it and raises
        // SettingsChanged (App applies theme/accent from there).
        this.FindControl<Button>("DarkBtn")!.Click += (_, __) => vm.UpdateSettings(s => s.Theme = AppSettings.DarkTheme);
        this.FindControl<Button>("LightBtn")!.Click += (_, __) => vm.UpdateSettings(s => s.Theme = AppSettings.LightTheme);

        var panel = this.FindControl<StackPanel>("AccentPanel")!;
        panel.Children.Clear();
        foreach (var (name, hex) in Accents)
        {
            var b = new Button
            {
                Content = "●",
                Foreground = new SolidColorBrush(Color.Parse(hex)),
                FontSize = 22,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
            };
            ToolTip.SetTip(b, name);
            b.Click += (_, __) => vm.UpdateSettings(s => s.AccentColor = hex);
            panel.Children.Add(b);
        }

        this.FindControl<Button>("TourBtn")!.Click += (_, __) => vm.ShowOnboardingAgain();
        this.FindControl<Button>("ResetBtn")!.Click += (_, __) => vm.ResetSettings();
        this.FindControl<Button>("EnBtn")!.Click += (_, __) => vm.UpdateSettings(s => s.Language = "English");
        this.FindControl<Button>("ElBtn")!.Click += (_, __) => vm.UpdateSettings(s => s.Language = "Greek");

        this.FindControl<Button>("ExpTxt")!.Click += (_, __) => vm.RequestExport("txt");
        this.FindControl<Button>("ExpCsv")!.Click += (_, __) => vm.RequestExport("csv");
        this.FindControl<Button>("ExpJson")!.Click += (_, __) => vm.RequestExport("json");
        this.FindControl<Button>("ElevateBtn")!.Click += (_, __) => vm.RestartAsAdministrator();

        this.FindControl<TextBlock>("PrivText")!.Text =
            $"Administrator: {(vm.IsAdmin ? "YES" : "NO")} · {PrivilegeChecker.ElevationHint}";
        this.FindControl<TextBlock>("SettingsPathText")!.Text = "Saved automatically to " + vm.SettingsPath;

        vm.SettingsChanged += _ => ShowState(vm);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.LastExportPath))
                this.FindControl<TextBlock>("ExportPathText")!.Text = $"Last export: {vm.LastExportPath}";
        };
        ShowState(vm);
    }

    private void ShowState(MainViewModel vm)
    {
        var s = vm.Settings;
        var accentName = Accents.FirstOrDefault(a => a.Hex.Equals(s.AccentColor ?? ThemeService.DefaultAccent, StringComparison.OrdinalIgnoreCase)).Name ?? s.AccentColor;
        this.FindControl<TextBlock>("AppearanceText")!.Text = $"Current: {s.Theme} theme · {accentName} accent";
        this.FindControl<TextBlock>("LangText")!.Text = s.Language == "Greek"
            ? "Επιλεγμένη γλώσσα: Ελληνικά (μενού, οδηγός καλωσορίσματος και βασικές ετικέτες)"
            : "Selected language: English";
    }
}
