using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NeonDiskStudio.App.Services;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Safety;

namespace NeonDiskStudio.App.Dialogs;

/// <summary>What the user confirmed. Closing the window any other way yields <c>default</c> (nothing).</summary>
public readonly record struct ConfirmResult(bool Confirmed, bool SystemDiskAcknowledged);

/// <summary>
/// Operation gate: shows the exact target, the consequences and the exact
/// scripts that will run; destructive operations require typing ERASE DISK and
/// system/boot-disk targets an extra acknowledgement. On a read-only backend the
/// dialog is a preview only and can never execute.
/// </summary>
public sealed class ConfirmDialog : Window
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    private ConfirmDialog(PendingOperation op, PhysicalDisk? disk, bool isSystemTarget, string script, bool canExecute)
    {
        Title = (canExecute ? "Confirm — " : "Preview — ") + op.Title;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;

        var accentKey = op.Severity == OperationSeverity.Catastrophic ? "DangerTextBrush" : "WarnTextBrush";
        var root = new StackPanel { Spacing = 12, Margin = new Thickness(24) };

        root.Children.Add(new TextBlock { Text = op.Title, Classes = { "h2" }, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(new Border
        {
            Classes = { "pill" },
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock
            {
                Text = op.Severity switch
                {
                    OperationSeverity.Catastrophic => "⛔ CATASTROPHIC — data will be destroyed",
                    OperationSeverity.Destructive => "⚠ DESTRUCTIVE — data can be lost",
                    _ => "ℹ " + op.Severity,
                },
                FontSize = 12,
                FontWeight = FontWeight.SemiBold,
            }.Themed(TextBlock.ForegroundProperty, accentKey),
        }.Themed(Border.BackgroundProperty, "SeverityPillBrush"));
        root.Children.Add(new TextBlock { Text = SafetyPolicy.DescribeConsequences(op, disk), TextWrapping = TextWrapping.Wrap, FontSize = 13 });

        CheckBox? sysCheck = null;
        if (isSystemTarget && canExecute)
        {
            root.Children.Add(new TextBlock
            {
                Text = "⛔ This looks like the Windows SYSTEM/BOOT disk. Continuing can make your PC unbootable.",
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
            }.Themed(TextBlock.ForegroundProperty, "DangerTextBrush"));
            sysCheck = new CheckBox { Content = "I understand this targets the system/boot disk" };
            root.Children.Add(sysCheck);
        }

        // Exact commands (feature: command preview). Read-only + copyable.
        var steps = script.Split("── Step ").Length - 1;
        var scriptBox = new TextBox
        {
            Text = script,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = Mono,
            FontSize = 12,
            MaxHeight = 260,
        };
        var copyStatus = new TextBlock { Classes = { "muted" }, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var copy = new Button { Content = "Copy commands", Classes = { "ghost" } };
        copy.Click += async (_, __) =>
        {
            // async void handler: an exception here (e.g. clipboard busy) would crash the app.
            try
            {
                if (Clipboard is not { } clipboard) { copyStatus.Text = "No clipboard available."; return; }
                await clipboard.SetTextAsync(script);
                copyStatus.Text = "Copied to clipboard.";
            }
            catch (Exception ex)
            {
                copyStatus.Text = "Copy failed: " + ex.Message;
            }
        };
        root.Children.Add(new Expander
        {
            Header = steps > 0 ? $"Show exact commands ({steps} step{(steps == 1 ? "" : "s")})" : "Show exact commands",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    new TextBlock
                    {
                        Text = "These scripts run in order, exactly as shown. Success is reported only if every step — including the verification steps — passes.",
                        Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    },
                    scriptBox,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { copy, copyStatus } },
                },
            },
        });

        TextBox? phraseBox = null;
        if (!canExecute)
        {
            root.Children.Add(new TextBlock
            {
                Text = "Preview only: this backend is read-only, so nothing can run here. On Windows (as Administrator) these exact steps execute after typed confirmation.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
            }.Themed(TextBlock.ForegroundProperty, "InfoTextBrush"));
        }
        else if (op.RequiresTypedConfirmation)
        {
            root.Children.Add(new TextBlock { Text = $"Type {SafetyPolicy.TypedConfirmationPhrase} to enable execution:", Classes = { "muted" }, FontSize = 12 });
            phraseBox = new TextBox { Watermark = SafetyPolicy.TypedConfirmationPhrase };
            root.Children.Add(phraseBox);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = canExecute ? "Cancel" : "Close", Classes = { "ghost" }, IsCancel = true };
        cancel.Click += (_, __) => Close(default(ConfirmResult));
        buttons.Children.Add(cancel);
        Button? go = null;
        if (canExecute)
        {
            // Deliberately not IsDefault: Enter must never execute an operation.
            go = new Button { Content = "Execute", Classes = { "danger" }, IsEnabled = !op.RequiresTypedConfirmation && sysCheck is null };
            go.Click += (_, __) => Close(new ConfirmResult(true, sysCheck?.IsChecked == true));
            buttons.Children.Add(go);
        }
        root.Children.Add(buttons);
        Content = new ScrollViewer { Content = root, MaxHeight = 760 };

        void Refresh()
        {
            if (go is null) return;
            bool phraseOk = phraseBox is null || phraseBox.Text?.Trim() == SafetyPolicy.TypedConfirmationPhrase;
            bool sysOk = sysCheck is null || sysCheck.IsChecked == true;
            go.IsEnabled = phraseOk && sysOk;
        }
        phraseBox?.AddHandler(TextBox.TextChangedEvent, (_, __) => Refresh());
        if (sysCheck is not null) sysCheck.IsCheckedChanged += (_, __) => Refresh();
        Opened += (_, __) => { if (phraseBox is not null) phraseBox.Focus(); else cancel.Focus(); };
    }

    /// <param name="script">Rendered plan (exact scripts) to show.</param>
    /// <param name="canExecute">False on read-only backends: the dialog becomes a preview.</param>
    /// <returns>Confirmed only when the user pressed Execute; SystemDiskAcknowledged only
    /// when the system/boot acknowledgement was shown and ticked.</returns>
    public static Task<ConfirmResult> ShowAsync(Window owner, PendingOperation op, PhysicalDisk? disk, string script, bool canExecute)
    {
        bool isSystem = disk?.IsSystem == true || disk?.IsBoot == true;
        var dlg = new ConfirmDialog(op, disk, isSystem, script, canExecute);
        return dlg.ShowDialog<ConfirmResult>(owner);
    }
}
