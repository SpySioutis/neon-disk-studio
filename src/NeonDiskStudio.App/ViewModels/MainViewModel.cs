using System.Collections.ObjectModel;
using NeonDiskStudio.Core.Localization;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Privilege;
using NeonDiskStudio.Core.Safety;
using NeonDiskStudio.Core.Settings;
using NeonDiskStudio.Operations;
using NeonDiskStudio.Storage;

namespace NeonDiskStudio.App.ViewModels;

public sealed class PaletteCommand
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Hint { get; set; } = "";
    public Func<Task>? Run { get; set; }
}

public sealed class MainViewModel : ViewModelBase
{
    private readonly IDiskDiscoveryService _discovery;
    private readonly DiskOperationEngine _engine;
    private readonly IDeviceHealthService? _health;
    private readonly SettingsStore _settingsStore;

    public IActivityLog Log { get; }
    public Localizer Strings { get; } = new();

    /// <summary>Persisted preferences; change them through <see cref="UpdateSettings"/>.</summary>
    public AppSettings Settings { get; private set; }

    /// <summary>Where <see cref="Settings"/> are saved.</summary>
    public string SettingsPath => _settingsStore.Path;

    public ObservableCollection<PhysicalDisk> Disks { get; } = new();
    public ObservableCollection<PendingOperation> PendingQueue { get; } = new();
    public ObservableCollection<PaletteCommand> PaletteResults { get; } = new();

    private PhysicalDisk? _selectedDisk;
    public PhysicalDisk? SelectedDisk
    {
        get => _selectedDisk;
        set
        {
            if (Set(ref _selectedDisk, value))
            {
                Raise(nameof(SelectedDiskStats));
                Raise(nameof(HasSelection));
                Raise(nameof(CanActOnSelection));
            }
        }
    }

    private string _search = "";
    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) ApplyFilter(); }
    }

    private ObservableCollection<PhysicalDisk> _visible = new();
    public ObservableCollection<PhysicalDisk> VisibleDisks
    {
        get => _visible;
        private set => Set(ref _visible, value);
    }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }

    private string _status = "Ready";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private string _currentPage = "dashboard";
    public string CurrentPage { get => _currentPage; set => Set(ref _currentPage, value); }

    private bool _showOnboarding;
    public bool ShowOnboarding { get => _showOnboarding; set => Set(ref _showOnboarding, value); }

    private bool _paletteOpen;
    public bool PaletteOpen { get => _paletteOpen; set => Set(ref _paletteOpen, value); }

    private string _paletteQuery = "";
    public string PaletteQuery
    {
        get => _paletteQuery;
        set { if (Set(ref _paletteQuery, value)) FilterPalette(); }
    }

    private string _lastExportPath = "";
    public string LastExportPath { get => _lastExportPath; private set => Set(ref _lastExportPath, value); }

    public bool IsAdmin { get; } = PrivilegeChecker.IsAdministrator();
    public string BackendName { get; }
    public string BackendDetails { get; }
    public bool SupportsPrivilegedOps { get; }

    /// <summary>Whether confirmed operations can actually run here (Windows backend on Windows).</summary>
    public bool CanExecuteOperations => SupportsPrivilegedOps && DiskOperationEngine.IsWindows;

    public string SelectedDiskStats =>
        SelectedDisk is null ? "" :
        $"{SafetyPolicy.FormatBytes(SelectedDisk.SizeBytes)} · {SelectedDisk.PartitionStyle} · {SelectedDisk.BusType} · {SelectedDisk.PartitionCount} partitions";

    public bool HasSelection => SelectedDisk is not null;
    public bool CanActOnSelection => SelectedDisk is not null && SupportsPrivilegedOps;

    public event Action<string, bool>? Notify;
    public event Action<PendingOperation>? RequestConfirm;
    public event Action<string>? ExportRequested;
    public event Action? ShutdownRequested;

    /// <summary>Raised after <see cref="Settings"/> changed and was applied/saved.</summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>Raised when a disk's SMART data was (re)loaded.</summary>
    public event Action<PhysicalDisk>? HealthLoaded;

    public MainViewModel() : this(new ActivityLog()) { }

    /// <param name="settingsStore">Defaults to the per-user settings file.</param>
    /// <param name="discovery">Defaults to the backend for this OS (injectable for tests and previews).</param>
    public MainViewModel(IActivityLog log, SettingsStore? settingsStore = null, IDiskDiscoveryService? discovery = null)
    {
        Log = log;
        _settingsStore = settingsStore ?? new SettingsStore();
        Settings = _settingsStore.Load();
        if (_settingsStore.LastError is { } settingsError) Log.Warning("Settings", settingsError);
        Strings.Language = Settings.Language == "Greek" ? AppLanguage.Greek : AppLanguage.English;
        ShowOnboarding = !Settings.OnboardingDismissed;

        _discovery = discovery ?? DiscoveryFactory.Create(log);
        _engine = new DiskOperationEngine(log);
        _health = _discovery as IDeviceHealthService;
        BackendName = _discovery.BackendName;
        BackendDetails = _discovery.BackendDetails;
        SupportsPrivilegedOps = _discovery.SupportsPrivilegedOperations;
        VisibleDisks = Disks;
        Log.Info($"Neon Disk Studio started. Backend: {BackendName}. Admin: {IsAdmin}.");
        if (!IsAdmin) Log.Warning("Not running as administrator.", PrivilegeChecker.ElevationHint);
        BuildPalette();
    }

    // ---------- Settings ----------

    /// <summary>Applies a change to the persisted settings and saves them.</summary>
    public void UpdateSettings(Action<AppSettings> change)
    {
        var next = Settings.Clone();
        change(next);
        Settings = next.Normalize();
        Strings.Language = Settings.Language == "Greek" ? AppLanguage.Greek : AppLanguage.English;
        if (!_settingsStore.Save(Settings))
            Log.Warning("Settings not saved", _settingsStore.LastError ?? "");
        SettingsChanged?.Invoke(Settings);
    }

    public void ResetSettings() => UpdateSettings(s =>
    {
        var d = new AppSettings();
        s.Theme = d.Theme;
        s.AccentColor = d.AccentColor;
        s.Language = d.Language;
        // Keep OnboardingDismissed: resetting appearance should not re-open the tour.
    });

    public void DismissOnboarding()
    {
        ShowOnboarding = false;
        if (!Settings.OnboardingDismissed) UpdateSettings(s => s.OnboardingDismissed = true);
    }

    public void ShowOnboardingAgain() => ShowOnboarding = true;

    // ---------- Discovery ----------

    private bool _refreshRequested;

    /// <summary>
    /// Re-reads all disks. A request that arrives while a scan is running is not
    /// dropped: one more scan runs right after (an operation's follow-up refresh
    /// must reflect the state after the operation).
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (IsBusy)
        {
            _refreshRequested = true;
            return;
        }
        IsBusy = true;
        try
        {
            do
            {
                _refreshRequested = false;
                await ScanOnceAsync(ct);
            } while (_refreshRequested && !ct.IsCancellationRequested);
        }
        finally { IsBusy = false; }
    }

    private async Task ScanOnceAsync(CancellationToken ct)
    {
        Status = "Scanning storage devices…";
        try
        {
            var disks = await _discovery.DiscoverAsync(ct);
            // Clearing the bound list resets the ListBox selection (and with it
            // SelectedDisk). Restore it by identity, not number: numbers change on
            // hot-plug (on Linux they are just list positions).
            var keep = SelectedDisk?.IdentityKey;
            Disks.Clear();
            foreach (var d in disks) Disks.Add(d);
            ApplyFilter();
            SelectedDisk = keep is null ? null : Disks.FirstOrDefault(d => d.IdentityKey == keep);
            Status = $"{Disks.Count} device(s) · {BackendName}";
            Log.Success($"Discovery finished: {Disks.Count} disk(s).");
        }
        catch (Exception ex)
        {
            Status = "Discovery failed: " + ex.Message;
            Log.Error("Discovery failed", ex.Message);
            Notify?.Invoke("Discovery failed: " + ex.Message, false);
        }
    }

    public async Task RescanHardwareAsync()
    {
        if (_executing)
        {
            Notify?.Invoke("An operation is running — rescan after it finishes.", false);
            return;
        }
        Status = "Rescanning hardware buses…";
        try
        {
            await _discovery.RescanAsync();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Rescan failed", ex.Message);
            Notify?.Invoke("Rescan failed: " + ex.Message, false);
        }
    }

    /// <summary>
    /// Loads SMART data for <paramref name="disk"/>. Concurrent requests for the
    /// same disk share one query (selection changes and Refresh clicks can overlap).
    /// </summary>
    public Task LoadHealthAsync(PhysicalDisk disk)
    {
        lock (_healthLoads)
        {
            if (_healthLoads.TryGetValue(disk, out var running)) return running;
            var task = LoadHealthCoreAsync(disk);
            // A load that finished synchronously (e.g. "smartctl not installed") must not
            // be cached: its finally already ran, so nothing would ever remove it again.
            if (!task.IsCompleted) _healthLoads[disk] = task;
            return task;
        }
    }

    private readonly Dictionary<PhysicalDisk, Task> _healthLoads = new(ReferenceEqualityComparer.Instance);

    private async Task LoadHealthCoreAsync(PhysicalDisk disk)
    {
        try
        {
            disk.Smart = _health is null
                ? new SmartData { IsSupported = false, Status = HealthStatus.Unsupported, Note = Strings["health.unsupported"] }
                : await _health.GetHealthAsync(disk);
        }
        catch (Exception ex)
        {
            disk.Smart = new SmartData { IsSupported = false, Status = HealthStatus.Unsupported, Note = "Health query failed: " + ex.Message };
        }
        finally
        {
            lock (_healthLoads) _healthLoads.Remove(disk);
        }
        if (disk.Smart.Status is HealthStatus.Warning or HealthStatus.Critical)
            Log.Warning($"Health {disk.Smart.Status}: {disk.DisplayName}", string.Join(" ", disk.Smart.Findings));
        HealthLoaded?.Invoke(disk);
    }

    private void ApplyFilter()
    {
        if (string.IsNullOrWhiteSpace(_search))
        {
            if (!ReferenceEquals(VisibleDisks, Disks)) VisibleDisks = Disks;
            Raise(nameof(VisibleDisks));
            return;
        }
        var q = _search.Trim();
        var filtered = new ObservableCollection<PhysicalDisk>(Disks.Where(d =>
            new[] { d.FriendlyName, d.Model, d.Manufacturer, d.Number.ToString(), d.BusType.ToString(), d.SerialNumber, d.DevicePath }
                .Concat(d.Partitions.SelectMany(p => new[] { p.Label, p.FileSystem, p.MountPoint, p.DriveLetter is { } l ? l + ":" : "" }))
                .Any(field => field.Contains(q, StringComparison.OrdinalIgnoreCase))));
        VisibleDisks = filtered;
    }

    // ---------- Operations pipeline: preview -> confirm -> execute ----------

    private PhysicalDisk? DiskFor(PendingOperation op) =>
        op.DiskNumber < 0 ? null : Disks.FirstOrDefault(d => d.Number == op.DiskNumber);

    /// <summary>
    /// Pre-flight checks shared by preview and execution: parameters are
    /// whitelisted, and every disk-scoped operation must name a disk that the
    /// last scan actually found (never an invented or defaulted target).
    /// </summary>
    private (bool Ok, string Reason) Check(PendingOperation op, bool systemDiskAcknowledged)
    {
        var (valid, reason) = SafetyPolicy.ValidateParameters(op);
        if (!valid) return (false, reason);
        if (op.Kind == OperationKind.Rescan) return (true, "OK");
        return SafetyPolicy.ValidateTarget(DiskFor(op), op.Kind, systemDiskAcknowledged);
    }

    /// <summary>
    /// The disk an operation targets, only if it is still the disk recorded at preview
    /// (null when it was re-numbered/replaced, or for operations without a disk).
    /// </summary>
    public PhysicalDisk? TargetFor(PendingOperation op) =>
        DiskFor(op) is { } disk && SafetyPolicy.TargetIdentityMatches(op, disk) ? disk : null;

    /// <summary>The exact scripts the operation will run, for the confirm dialog.</summary>
    public string RenderPlan(PendingOperation op) =>
        OperationPlanner.TryBuild(op, out var plan, out var error) ? plan!.Render() : "Refused: " + error;

    public void Preview(PendingOperation op)
    {
        op.Severity = SafetyPolicy.Classify(op.Kind);
        op.RequiresTypedConfirmation = SafetyPolicy.RequiresTypedConfirmation(op.Kind);
        // System/boot disks are acknowledged in the confirm dialog, so only the
        // other checks apply here. The planner check catches anything the
        // parameter whitelist allows but no script can express.
        var (ok, reason) = Check(op, systemDiskAcknowledged: true);
        if (ok && !OperationPlanner.TryBuild(op, out _, out var planError))
            (ok, reason) = (false, planError);
        if (!ok)
        {
            Log.Warning("Refused: " + op.Title, reason);
            Notify?.Invoke(reason, false);
            return;
        }
        // Remember exactly which disk the user is about to confirm (size + device id).
        // ExecuteAsync and the plan's first step refuse if disk N is a different disk by then.
        if (op.Kind != OperationKind.Rescan && DiskFor(op) is { } target)
            SafetyPolicy.RecordTargetIdentity(op, target);
        PendingQueue.Add(op);
        Log.Info("Queued: " + op.Title, op.Description);
        RequestConfirm?.Invoke(op);
    }

    private bool _executing;

    /// <param name="systemDiskAcknowledged">True only when the user ticked the
    /// system-disk acknowledgement in the confirm dialog.</param>
    public async Task ExecuteAsync(PendingOperation op, bool systemDiskAcknowledged, CancellationToken ct = default)
    {
        PendingQueue.Remove(op);
        if (_executing)
        {
            Notify?.Invoke("Another operation is still running. Wait for it to finish.", false);
            Log.Warning("Refused (busy): " + op.Title);
            return;
        }
        // The disk list may have been re-scanned while the dialog was open: disk N must
        // still be the disk the user saw (the system/boot check below then applies to it).
        if (op.Kind != OperationKind.Rescan && !SafetyPolicy.TargetIdentityMatches(op, DiskFor(op)))
        {
            const string changed = "The target disk changed since you confirmed (re-numbered or replaced). Nothing was done — re-scan and start again.";
            Log.Error("Refused: " + op.Title, changed);
            Notify?.Invoke(changed, false);
            return;
        }
        var (ok, reason) = Check(op, systemDiskAcknowledged);
        if (!ok)
        {
            Log.Error("Refused: " + op.Title, reason);
            Notify?.Invoke(reason, false);
            return;
        }

        _executing = true;
        try
        {
            Status = "Executing: " + op.Title;
            var result = await _engine.ExecuteAsync(op, ct);
            Status = result.Message;
            Notify?.Invoke(result.Message, result.Success);
        }
        finally { _executing = false; }
        await RefreshAsync(ct);
    }

    /// <summary>Relaunches elevated via UAC and closes this instance on success.</summary>
    public void RestartAsAdministrator()
    {
        try
        {
            DiskOperationEngine.RelaunchElevated();
            ShutdownRequested?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warning("Elevation failed", ex.Message);
            Notify?.Invoke(ex.Message, false);
        }
    }

    public void Discard(PendingOperation op, string? reason = null)
    {
        PendingQueue.Remove(op);
        if (reason is null)
        {
            Log.Info("Discarded: " + op.Title);
            return;
        }
        Log.Warning("Discarded: " + op.Title, reason);
        Notify?.Invoke(reason, false);
    }

    public void QueueRescan() => Preview(OperationBuilder.Rescan());
    public void QueueOnline() { if (SelectedDisk is not null) Preview(OperationBuilder.OnlineDisk(SelectedDisk)); }
    public void QueueOffline() { if (SelectedDisk is not null) Preview(OperationBuilder.OfflineDisk(SelectedDisk)); }
    public void QueueReadOnly(bool on) { if (SelectedDisk is not null) Preview(OperationBuilder.SetReadOnly(SelectedDisk, on)); }
    public void QueueClean(bool full) { if (SelectedDisk is not null) Preview(OperationBuilder.Clean(SelectedDisk, full)); }
    public void QueueConvert(bool toGpt) { if (SelectedDisk is not null) Preview(OperationBuilder.Convert(SelectedDisk, toGpt)); }

    // ---------- Reports ----------

    /// <summary>Asks the window to show a save dialog for a report in <paramref name="format"/>.</summary>
    public void RequestExport(string format) => ExportRequested?.Invoke(format);

    public string BuildReport(string format) => DiskReportExporter.Export(Disks, format);

    public void ReportExported(string format, string path)
    {
        LastExportPath = path;
        Log.Success($"Disk report exported ({format.ToUpperInvariant()})", path);
        Notify?.Invoke($"Report saved to {path}", true);
    }

    public void ReportExportFailed(string message)
    {
        Log.Error("Disk report export failed", message);
        Notify?.Invoke("Export failed: " + message, false);
    }

    // ---------- Command palette ----------

    private List<PaletteCommand> _allCommands = new();

    private void BuildPalette()
    {
        Task Go(string page) { CurrentPage = page; return Task.CompletedTask; }
        _allCommands = new List<PaletteCommand>
        {
            new() { Id = "rescan", Title = "Rescan storage devices", Hint = "DiskPart RESCAN", Run = async () => await RescanHardwareAsync() },
            new() { Id = "refresh", Title = "Refresh dashboard", Hint = "Re-read disks", Run = async () => await RefreshAsync() },
            new() { Id = "format", Title = "Format USB…", Hint = "Quick-format wizard", Run = () => Go("format") },
            new() { Id = "create", Title = "Create new partition…", Hint = "On selected disk", Run = () => Go("inspector") },
            new() { Id = "gpt", Title = "Convert to GPT", Hint = "Selected disk", Run = () => { QueueConvert(true); return Task.CompletedTask; } },
            new() { Id = "mbr", Title = "Convert to MBR", Hint = "Selected disk", Run = () => { QueueConvert(false); return Task.CompletedTask; } },
            new() { Id = "remove-letter", Title = "Remove drive letter…", Hint = "Selected partition", Run = () => Go("inspector") },
            new() { Id = "health", Title = "Show disk health (SMART)", Hint = "Health page", Run = () => Go("health") },
            new() { Id = "export-txt", Title = "Export disk report (TXT)", Hint = "Save report", Run = () => { RequestExport("txt"); return Task.CompletedTask; } },
            new() { Id = "export-csv", Title = "Export disk report (CSV)", Hint = "Save report", Run = () => { RequestExport("csv"); return Task.CompletedTask; } },
            new() { Id = "export-json", Title = "Export disk report (JSON)", Hint = "Machine-readable report", Run = () => { RequestExport("json"); return Task.CompletedTask; } },
            new() { Id = "goto-dash", Title = "Go to Dashboard", Run = () => Go("dashboard") },
            new() { Id = "goto-activity", Title = "Go to Activity log", Run = () => Go("activity") },
            new() { Id = "goto-settings", Title = "Go to Settings", Run = () => Go("settings") },
            new() { Id = "tour", Title = "Show welcome tour", Hint = "Onboarding", Run = () => { ShowOnboardingAgain(); return Task.CompletedTask; } },
            new() { Id = "elevate", Title = "Restart as Administrator", Hint = "UAC elevation", Run = () => { RestartAsAdministrator(); return Task.CompletedTask; } },
        };
        FilterPalette();
    }

    private void FilterPalette()
    {
        PaletteResults.Clear();
        var q = (_paletteQuery ?? "").Trim();
        foreach (var c in _allCommands.Where(c =>
                     q.Length == 0 || c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Hint.Contains(q, StringComparison.OrdinalIgnoreCase)))
            PaletteResults.Add(c);
    }

    public async Task RunPaletteCommandAsync(PaletteCommand cmd)
    {
        PaletteOpen = false;
        PaletteQuery = "";
        if (cmd.Run is null) return;
        try { await cmd.Run(); }
        catch (Exception ex)
        {
            Log.Error($"Command “{cmd.Title}” failed", ex.Message);
            Notify?.Invoke($"{cmd.Title} failed: {ex.Message}", false);
        }
    }
}
