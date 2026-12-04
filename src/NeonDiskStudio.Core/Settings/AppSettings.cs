using System.Text.RegularExpressions;

namespace NeonDiskStudio.Core.Settings;

/// <summary>
/// User preferences persisted between launches by <see cref="SettingsStore"/>.
/// Values read from disk are never trusted: <see cref="Normalize"/> replaces
/// anything unexpected with the default.
/// </summary>
public sealed class AppSettings
{
    public const string DarkTheme = "Dark";
    public const string LightTheme = "Light";

    public int Version { get; set; } = 1;

    /// <summary><see cref="DarkTheme"/> or <see cref="LightTheme"/>.</summary>
    public string Theme { get; set; } = DarkTheme;

    /// <summary>Accent colour as <c>#RRGGBB</c>; null means the built-in purple.</summary>
    public string? AccentColor { get; set; }

    /// <summary><c>English</c> or <c>Greek</c> (names of <c>AppLanguage</c>).</summary>
    public string Language { get; set; } = "English";

    /// <summary>True once the user has closed the welcome tour.</summary>
    public bool OnboardingDismissed { get; set; }

    private static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant);

    public static bool IsValidAccent(string? hex) => hex is not null && HexColor.IsMatch(hex);

    /// <summary>Replaces invalid values with defaults (in place) and returns this instance.</summary>
    public AppSettings Normalize()
    {
        Version = 1;
        Theme = string.Equals(Theme, LightTheme, StringComparison.OrdinalIgnoreCase) ? LightTheme : DarkTheme;
        if (!IsValidAccent(AccentColor)) AccentColor = null;
        Language = string.Equals(Language, "Greek", StringComparison.OrdinalIgnoreCase) ? "Greek" : "English";
        return this;
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
