using System.Collections.ObjectModel;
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

    public ReadOnlyObservableCollection<ActivityEntry> Entries { get; }

    public ActivityLog()
    {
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
        lock (_gate)
        {
            _entries.Add(entry);
            while (_entries.Count > 2000)
                _entries.RemoveAt(0);
        }
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeonDiskStudio", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, $"activity-{DateTime.Now:yyyy-MM-dd}.log"),
                $"[{entry.Timestamp:HH:mm:ss}] [{category.ToUpper()}] {message} {details}{Environment.NewLine}");
        }
        catch { /* logging must never crash the app */ }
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
                _entries.Select(e => $"[{e.Timestamp:yyyy-MM-dd HH:mm:ss}] [{e.Category.ToUpper()}] {(e.Success ? "OK" : "FAIL")} — {e.Message} {e.Details}".Trim()));
        }
    }

    public string ExportCsv()
    {
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        lock (_gate)
        {
            var lines = new List<string> { "Timestamp,Category,Success,Message,Details" };
            lines.AddRange(_entries.Select(e =>
                $"{e.Timestamp:O},{Q(e.Category)},{e.Success},{Q(e.Message)},{Q(e.Details)}"));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
