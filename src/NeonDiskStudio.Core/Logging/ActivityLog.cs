using System.Collections.ObjectModel;
using NeonDiskStudio.Core.Formatting;
using NeonDiskStudio.Core.Models;

namespace NeonDiskStudio.Core.Logging;

public interface IActivityLog
{
    ReadOnlyObservableCollection<ActivityEntry> Entries { get; }
    void Info(string message, string details = "");
    void Success(string message, string details = "");
    void Warning(string message, string details = "");
    void Error(string message, string details = "");
    string ExportTxt();
    string ExportCsv();
}

public sealed class ActivityLog : IActivityLog
{
    private readonly ObservableCollection<ActivityEntry> _entries = new();
    private readonly object _gate = new();
    private readonly string? _logDirectory;

    public ReadOnlyObservableCollection<ActivityEntry> Entries { get; }

    public static string DefaultLogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonDiskStudio", "logs");

    /// <summary>Logs in memory and mirrors every entry to a daily file in <see cref="DefaultLogDirectory"/>.</summary>
    public ActivityLog() : this(DefaultLogDirectory) { }

    /// <param name="logDirectory">Where daily log files go; null keeps the log in memory only
    /// (tests, CLI).</param>
    public ActivityLog(string? logDirectory)
    {
        _logDirectory = logDirectory;
        Entries = new ReadOnlyObservableCollection<ActivityEntry>(_entries);
    }

    private void Add(string category, string message, string details, bool success)
    {
        var entry = new ActivityEntry
        {
            Timestamp = DateTime.Now,
            Category = category,
            Message = message,
            Details = details,
            Success = success
        };
        // Collection change events are raised on the calling thread; the GUI binds
        // Entries, so the app logs from the UI thread only (all its callers do).
        lock (_gate)
        {
            _entries.Add(entry);
            while (_entries.Count > 2000)
                _entries.RemoveAt(0);

            if (_logDirectory is null) return;
            try
            {
                // Inside the lock: concurrent appends to the same file would hit sharing violations.
                Directory.CreateDirectory(_logDirectory);
                File.AppendAllText(Path.Combine(_logDirectory, $"activity-{entry.Timestamp:yyyy-MM-dd}.log"),
                    $"[{entry.Timestamp:HH:mm:ss}] [{category.ToUpperInvariant()}] {message} {details}{Environment.NewLine}");
            }
            catch { /* logging must never crash the app */ }
        }
    }

    public void Info(string message, string details = "") => Add("info", message, details, true);
    public void Success(string message, string details = "") => Add("success", message, details, true);
    public void Warning(string message, string details = "") => Add("warning", message, details, true);
    public void Error(string message, string details = "") => Add("error", message, details, false);

    public string ExportTxt()
    {
        lock (_gate)
        {
            return string.Join(Environment.NewLine,
                _entries.Select(e => $"[{e.Timestamp:yyyy-MM-dd HH:mm:ss}] [{e.Category.ToUpperInvariant()}] {(e.Success ? "OK" : "FAIL")} — {e.Message} {e.Details}".Trim()));
        }
    }

    public string ExportCsv()
    {
        lock (_gate)
        {
            var lines = new List<string> { "Timestamp,Category,Success,Message,Details" };
            lines.AddRange(_entries.Select(e =>
                $"{e.Timestamp:O},{Csv.Field(e.Category)},{e.Success},{Csv.Field(e.Message)},{Csv.Field(e.Details)}"));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
