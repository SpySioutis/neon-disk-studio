using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.Services;
using NeonDiskStudio.App.ViewModels;

namespace NeonDiskStudio.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel();
            // Persisted theme/accent before the first frame, so there is no flash of defaults.
            ThemeService.Apply(vm.Settings);
            vm.SettingsChanged += ThemeService.Apply;
            desktop.MainWindow = new MainWindow(vm);
            // Fire-and-forget initial scan (async, never blocks UI).
            _ = vm.RefreshAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
