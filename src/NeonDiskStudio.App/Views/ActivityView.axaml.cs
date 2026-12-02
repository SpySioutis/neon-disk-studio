using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NeonDiskStudio.App.ViewModels;

namespace NeonDiskStudio.App.Views;

public partial class ActivityView : UserControl
{
    public ActivityView()
    {
        InitializeComponent();
        DataContextChanged += (_, __) => Bind();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void Bind()
    {
        if (DataContext is not MainViewModel vm) return;
        this.FindControl<ListBox>("LogList")!.ItemsSource = vm.Log.Entries;
        this.FindControl<Button>("TxtBtn")!.Click += (_, __) => Copy(vm.Log.ExportTxt());
        this.FindControl<Button>("CsvBtn")!.Click += (_, __) => Copy(vm.Log.ExportCsv());
    }

    private void Copy(string text)
    {
        var top = TopLevel.GetTopLevel(this);
        top?.Clipboard?.SetTextAsync(text);
    }
}
