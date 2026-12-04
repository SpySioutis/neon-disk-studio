using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using NeonDiskStudio.Core.Settings;

namespace NeonDiskStudio.App.Services;

/// <summary>
/// Applies persisted appearance settings. Accent colours live in
/// <see cref="Application.Resources"/> and are consumed via DynamicResource, so
/// changes take effect immediately: <c>AccentBrush</c> for the app's own styles
/// and Fluent's <c>SystemAccentColor*</c> family for built-in controls
/// (selection, focus, progress bars).
/// </summary>
public static class ThemeService
{
    public const string DefaultAccent = "#8B5CF6";

    public static void Apply(AppSettings settings)
    {
        ApplyTheme(settings.Theme);
        ApplyAccent(settings.AccentColor);
    }

    public static void ApplyTheme(string theme)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = theme == AppSettings.LightTheme ? ThemeVariant.Light : ThemeVariant.Dark;
    }

    public static void ApplyAccent(string? hex)
    {
        if (Application.Current is not { } app) return;
        var color = Color.Parse(AppSettings.IsValidAccent(hex) ? hex! : DefaultAccent);
        app.Resources["AccentColor"] = color;
        app.Resources["AccentBrush"] = new SolidColorBrush(color);
        app.Resources["SystemAccentColor"] = color;
        app.Resources["SystemAccentColorDark1"] = Shade(color, -0.15);
        app.Resources["SystemAccentColorDark2"] = Shade(color, -0.30);
        app.Resources["SystemAccentColorDark3"] = Shade(color, -0.45);
        app.Resources["SystemAccentColorLight1"] = Shade(color, 0.15);
        app.Resources["SystemAccentColorLight2"] = Shade(color, 0.30);
        app.Resources["SystemAccentColorLight3"] = Shade(color, 0.45);
    }

    /// <summary>Mixes towards white (amount &gt; 0) or black (amount &lt; 0).</summary>
    private static Color Shade(Color c, double amount)
    {
        byte Mix(byte v) => amount >= 0
            ? (byte)Math.Round(v + (255 - v) * amount)
            : (byte)Math.Round(v * (1 + amount));
        return Color.FromArgb(c.A, Mix(c.R), Mix(c.G), Mix(c.B));
    }
}
