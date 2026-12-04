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

        // While the view itself swaps ItemsSource or re-applies the VM's selection,
        // the ListBox's own SelectionChanged must not overwrite SelectedDisk: swapping
        // the source clears the list selection, which would deselect the disk on every
        // search keystroke.
        var syncing = false;
        list.SelectionChanged += (_, __) =>
        {
            if (!syncing) vm.SelectedDisk = list.SelectedItem as Core.Models.PhysicalDisk;
        };
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(MainViewModel.VisibleDisks) or nameof(MainViewModel.SelectedDisk))) return;
            syncing = true;
            try
            {
                if (e.PropertyName == nameof(MainViewModel.VisibleDisks) && !ReferenceEquals(list.ItemsSource, vm.VisibleDisks))
                    list.ItemsSource = vm.VisibleDisks;
                // A disk hidden by the search stays selected in the VM (Inspector keeps it),
                // the list just shows no highlight.
                var wanted = vm.SelectedDisk is { } d && vm.VisibleDisks.Contains(d) ? d : null;
                if (!ReferenceEquals(list.SelectedItem, wanted)) list.SelectedItem = wanted;
            }
            finally { syncing = false; }
        };
        this.FindControl<Button>("RescanBtn")!.Click += async (_, __) => await vm.RescanHardwareAsync();
        void ApplyLanguage()
        {
            this.FindControl<TextBlock>("TitleText")!.Text = vm.Strings["dashboard.title"];
            this.FindControl<Button>("RescanBtn")!.Content = vm.Strings["dashboard.rescanHardware"];
        }
        ApplyLanguage();
        vm.SettingsChanged += _ => ApplyLanguage();
        UpdateEmpty();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.VisibleDisks)) UpdateEmpty();
        };
        vm.Disks.CollectionChanged += (_, __) => UpdateEmpty();
    }

    private void UpdateEmpty()
    {
        if (DataContext is MainViewModel vm)
            this.FindControl<TextBlock>("EmptyText")!.IsVisible = vm.VisibleDisks.Count == 0;
    }
}
