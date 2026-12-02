using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;

namespace NeonDiskStudio.App.Views;

public partial class DashboardView : UserControl
{
    private MainViewModel Vm => (MainViewModel)DataContext!;

    public DashboardView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Bind()
    {
        if (DataContext is not MainViewModel vm) return;
        this.FindControl<TextBlock>("BackendText")!.Text =
            $"{vm.BackendName} — {vm.BackendDetails}";
        var list = this.FindControl<ListBox>("DiskList")!;
        list.ItemsSource = vm.VisibleDisks;
        list.SelectionChanged += (_, __) =>
        {
            vm.SelectedDisk = list.SelectedItem as Core.Models.PhysicalDisk;
            if (vm.SelectedDisk is not null && vm.CurrentPage == "dashboard")
            {
                // keep browsing; inspector reachable via nav
            }
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.VisibleDisks))
                list.ItemsSource = vm.VisibleDisks;
        };
        this.FindControl<Button>("RescanBtn")!.Click += async (_, __) => await vm.RescanHardwareAsync();
        UpdateEmpty();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.VisibleDisks)) UpdateEmpty();
        };
    }

    private void UpdateEmpty()
    {
        if (DataContext is MainViewModel vm)
            this.FindControl<TextBlock>("EmptyText")!.IsVisible = vm.VisibleDisks.Count == 0;
    }
}
