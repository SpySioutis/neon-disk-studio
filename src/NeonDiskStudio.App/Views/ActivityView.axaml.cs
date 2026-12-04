using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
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

    private MainViewModel? _bound;

    private void Bind()
    {
        if (DataContext is not MainViewModel vm || ReferenceEquals(vm, _bound)) return;
        _bound = vm;
        var list = this.FindControl<ListBox>("LogList")!;
        list.ItemsSource = vm.Log.Entries;
        // Keep the newest entry (usually the last operation's result) in view: when one
        // is added while the page is shown, and whenever the page is opened (entries
        // added while it was off-screen could not be scrolled to then).
        void ScrollToNewest()
        {
            if (vm.Log.Entries.Count > 0) list.ScrollIntoView(vm.Log.Entries[^1]);
        }
        ((INotifyCollectionChanged)vm.Log.Entries).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && VisualRoot is not null)
                Dispatcher.UIThread.Post(ScrollToNewest, DispatcherPriority.Background);
        };
        AttachedToVisualTree += (_, __) => Dispatcher.UIThread.Post(ScrollToNewest, DispatcherPriority.Background);
        this.FindControl<Button>("TxtBtn")!.Click += async (_, __) => await CopyAsync(vm.Log.ExportTxt(), "TXT");
        this.FindControl<Button>("CsvBtn")!.Click += async (_, __) => await CopyAsync(vm.Log.ExportCsv(), "CSV");
    }

    private async Task CopyAsync(string text, string format)
    {
        var status = this.FindControl<TextBlock>("CopyStatus")!;
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            {
                status.Text = "No clipboard available.";
                return;
            }
            await clipboard.SetTextAsync(text);
            status.Text = $"Log copied to the clipboard as {format}.";
        }
        catch (Exception ex)
        {
            status.Text = "Copy failed: " + ex.Message;
        }
    }
}
