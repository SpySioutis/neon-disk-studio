using System.Text.Json;

namespace NeonDiskStudio.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON. A missing, unreadable or
/// corrupt file falls back to defaults (never an exception at startup), and
/// saves are atomic (temp file + rename) so a crash cannot leave half a file.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NeonDiskStudio", "settings.json");

    public SettingsStore(string? path = null) => Path = path ?? DefaultPath;

    public string Path { get; }

    /// <summary>Why the last <see cref="Load"/> or <see cref="Save"/> fell back or failed; null on success.</summary>
    public string? LastError { get; private set; }

    public AppSettings Load()
    {
        LastError = null;
        try
        {
            if (!File.Exists(Path)) return new AppSettings();
            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path), JsonOptions);
            if (loaded is null)
            {
                LastError = "Settings file is empty; using defaults.";
                return new AppSettings();
            }
            return loaded.Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            LastError = $"Settings file could not be read ({ex.Message}); using defaults.";
            return new AppSettings();
        }
    }

    public bool Save(AppSettings settings)
    {
        LastError = null;
        // Unique temp name: two instances (e.g. during the elevated relaunch) must not
        // interleave writes into the same temp file before the atomic rename.
        var tmp = $"{Path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings.Clone().Normalize(), JsonOptions));
            File.Move(tmp, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LastError = $"Settings could not be saved: {ex.Message}";
            try { File.Delete(tmp); } catch { /* best effort */ }
            return false;
        }
    }
}
