using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;
using NeonDiskStudio.Core.Privilege;

namespace NeonDiskStudio.App.Views;

public partial class OnboardingView : UserControl
{
    public OnboardingView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Bind()
    {
        if (DataContext is not MainViewModel vm) return;
        this.FindControl<TextBlock>("PrivText")!.Text = vm.IsAdmin
            ? "Running as Administrator — full power unlocked."
            : "Tip: " + PrivilegeChecker.ElevationHint;
        this.FindControl<Button>("StartBtn")!.Click += (_, __) => vm.ShowOnboarding = false;
    }
}
