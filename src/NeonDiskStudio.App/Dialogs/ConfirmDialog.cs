using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.App.Dialogs;

/// <summary>
/// Destructive-operation gate: shows the exact target + consequences and, for
/// destructive operations, requires typing ERASE DISK. System-disk targets get
/// an extra explicit acknowledgement checkbox.
/// </summary>
public sealed class ConfirmDialog : Window
{
    private ConfirmDialog(PendingOperation op, PhysicalDisk? disk, bool isSystemTarget)
    {
        Title = "Confirm — " + op.Title;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;

        var accent = op.Severity == OperationSeverity.Catastrophic ? "#F87171" : "#FBBF24";
        var root = new StackPanel { Spacing = 12, Margin = new Thickness(24) };

        root.Children.Add(new TextBlock { Text = op.Title, Classes = { "h2" }, TextWrapping = TextWrapping.Wrap });
        var sev = new Border
        {
            Classes = { "pill" },
            Background = new SolidColorBrush(Color.Parse("#2A1F33")),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = op.Severity switch
                {
                    OperationSeverity.Catastrophic => "⛔ CATASTROPHIC — data will be destroyed",
                    OperationSeverity.Destructive => "⚠ DESTRUCTIVE — data will be destroyed",
                    _ => "ℹ " + op.Severity,
                },
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.Parse(accent)),
                FontWeight = FontWeight.SemiBold,
            }
        };
        root.Children.Add(sev);
        root.Children.Add(new TextBlock { Text = SafetyPolicy.DescribeConsequences(op, disk), TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        if (isSystemTarget)
            root.Children.Add(new TextBlock
            {
                Text = "⛔ This looks like the Windows SYSTEM disk. Continuing can make your PC unbootable.",
                Foreground = new SolidColorBrush(Color.Parse("#F87171")),
                FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap,
            });

        CheckBox? sysCheck = null;
        if (isSystemTarget)
        {
            sysCheck = new CheckBox { Content = "I understand this targets the system disk" };
            root.Children.Add(sysCheck);
        }

        TextBox? phraseBox = null;
        if (op.RequiresTypedConfirmation)
        {
            root.Children.Add(new TextBlock { Text = "Type ERASE DISK to enable execution:", Classes = { "muted" }, FontSize = 12 });
            phraseBox = new TextBox { Watermark = "ERASE DISK" };
            root.Children.Add(phraseBox);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", Classes = { "ghost" } };
        var go = new Button { Content = "Execute", Classes = { "danger" }, IsEnabled = !op.RequiresTypedConfirmation && !isSystemTarget };
        cancel.Click += (_, __) => Close(false);
        go.Click += (_, __) => Close(true);
        buttons.Children.Add(cancel);
        buttons.Children.Add(go);
        root.Children.Add(buttons);
        Content = root;

        void Refresh()
        {
            bool phraseOk = phraseBox is null || phraseBox.Text?.Trim() == SafetyPolicy.TypedConfirmationPhrase;
            bool sysOk = sysCheck is null || sysCheck.IsChecked == true;
            go.IsEnabled = phraseOk && sysOk;
        }
        phraseBox?.AddHandler(TextBox.TextChangedEvent, (_, __) => Refresh());
        if (sysCheck is not null) sysCheck.IsCheckedChanged += (_, __) => Refresh();
    }

    public static Task<bool> ShowAsync(Window owner, PendingOperation op, PhysicalDisk? disk)
    {
        bool isSystem = disk?.IsSystem == true || disk?.IsBoot == true;
        var dlg = new ConfirmDialog(op, disk, isSystem);
        return dlg.ShowDialog<bool>(owner);
    }
}
