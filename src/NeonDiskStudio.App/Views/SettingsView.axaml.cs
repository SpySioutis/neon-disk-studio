using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Localization;
using NeonDiskStudio.Core.Privilege;
using NeonDiskStudio.Operations;

namespace NeonDiskStudio.App.Views;

public partial class SettingsView : UserControl
{
    private static readonly (string Name, string Hex)[] Accents =
    [
        ("Purple", "#8B5CF6"), ("Cyan", "#22D3EE"), ("Blue", "#3B82F6"),
        ("Pink", "#EC4899"), ("Green", "#34D399"), ("Amber", "#FBBF24"),
    ];

    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Bind()
    {
        if (DataContext is not MainViewModel vm) return;
        var app = Application.Current!;
        this.FindControl<Button>("DarkBtn")!.Click += (_, __) => app.RequestedThemeVariant = ThemeVariant.Dark;
        this.FindControl<Button>("LightBtn")!.Click += (_, __) => app.RequestedThemeVariant = ThemeVariant.Light;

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
            b.Click += (_, __) => ApplyAccent(hex);
            panel.Children.Add(b);
        }

        this.FindControl<Button>("EnBtn")!.Click += (_, __) => { vm.Strings.Language = AppLanguage.English; Lang(); };
        this.FindControl<Button>("ElBtn")!.Click += (_, __) => { vm.Strings.Language = AppLanguage.Greek; Lang(); };
        void Lang() => this.FindControl<TextBlock>("LangText")!.Text =
            vm.Strings.Language == AppLanguage.Greek ? "Επιλεγμένη γλώσσα: Ελληνικά" : "Selected language: English";

        this.FindControl<Button>("ExpTxt")!.Click += async (_, __) => await ExportAsync("txt");
        this.FindControl<Button>("ExpCsv")!.Click += async (_, __) => await ExportAsync("csv");
        this.FindControl<Button>("ElevateBtn")!.Click += (_, __) => DiskOperationEngine.RelaunchElevated();

        this.FindControl<TextBlock>("PrivText")!.Text =
            $"Administrator: {(vm.IsAdmin ? "YES" : "NO")} · {PrivilegeChecker.ElevationHint}";
    }

    private async Task ExportAsync(string kind)
    {
        var vm = (MainViewModel)DataContext!;
        var owner = TopLevel.GetTopLevel(this) as Window;
        var dlg = new SaveFileDialog
        {
            Title = "Export disk report",
            DefaultExtension = kind,
            Filters = [new FileDialogFilter { Name = kind.ToUpper(), Extensions = [kind] }],
        };
        var path = await dlg.ShowAsync(owner!);
        if (string.IsNullOrWhiteSpace(path)) return;
        var content = kind == "csv" ? DiskReportExporter.ToCsv(vm.Disks) : DiskReportExporter.ToTxt(vm.Disks);
        await File.WriteAllTextAsync(path, content);
        this.FindControl<TextBlock>("ExportPathText")!.Text = $"Saved to {path}";
        vm.Log.Success($"Disk report exported ({kind.ToUpper()})", path);
    }

    private static void ApplyAccent(string hex)
    {
        var app = Application.Current!;
        var brush = new SolidColorBrush(Color.Parse(hex));
        app.Resources["NeonPurpleBrush"] = brush;
    }
}
