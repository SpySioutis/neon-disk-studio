using System.Collections.ObjectModel;
using NeonDiskStudio.Core.Localization;
using NeonDiskStudio.Core.Logging;
using NeonDiskStudio.Core.Models;
using NeonDiskStudio.Core.Privilege;
using NeonDiskStudio.Core.Safety;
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

    public IActivityLog Log { get; }
    public Localizer Strings { get; } = new();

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

    private bool _showOnboarding = true;
    public bool ShowOnboarding { get => _showOnboarding; set => Set(ref _showOnboarding, value); }

    private bool _paletteOpen;
    public bool PaletteOpen { get => _paletteOpen; set => Set(ref _paletteOpen, value); }

    private string _paletteQuery = "";
    public string PaletteQuery
    {
        get => _paletteQuery;
        set { if (Set(ref _paletteQuery, value)) FilterPalette(); }
    }

    public bool IsAdmin => PrivilegeChecker.IsAdministrator();
    public string BackendName { get; private set; } = "";
    public string BackendDetails { get; private set; } = "";
    public bool SupportsPrivilegedOps { get; private set; }

    public string SelectedDiskStats =>
        SelectedDisk is null ? "" :
        $"{SafetyPolicy.FormatBytes(SelectedDisk.SizeBytes)} · {SelectedDisk.PartitionStyle} · {SelectedDisk.BusType} · {SelectedDisk.PartitionCount} partitions";

    public bool HasSelection => SelectedDisk is not null;
    public bool CanActOnSelection => SelectedDisk is not null && SupportsPrivilegedOps;

    public event Action<string, bool>? Notify;
    public event Action<PendingOperation>? RequestConfirm;

    public MainViewModel() : this(new ActivityLog()) { }

    public MainViewModel(IActivityLog log)
    {
        Log = log;
        _discovery = DiscoveryFactory.Create(log);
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

    // ---------- Discovery ----------

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = "Scanning storage devices…";
        try
        {
            var disks = await _discovery.DiscoverAsync(ct);
            Disks.Clear();
            foreach (var d in disks) Disks.Add(d);
            ApplyFilter();
            if (SelectedDisk is not null)
                SelectedDisk = Disks.FirstOrDefault(d => d.Number == SelectedDisk.Number);
            Status = $"{Disks.Count} device(s) · {BackendName}";
            Log.Success($"Discovery finished: {Disks.Count} disk(s).");
        }
        catch (Exception ex)
        {
            Status = "Discovery failed: " + ex.Message;
            Log.Error("Discovery failed", ex.Message);
            Notify?.Invoke("Discovery failed: " + ex.Message, false);
        }
        finally { IsBusy = false; }
    }

    public async Task RescanHardwareAsync()
    {
        Status = "Rescanning hardware buses…";
        try
        {
            await _discovery.RescanAsync();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Notify?.Invoke("Rescan failed: " + ex.Message, false);
        }
    }

    public async Task LoadHealthAsync(PhysicalDisk disk)
    {
        if (_health is null)
        {
            disk.Smart = new SmartData { IsSupported = false, Status = HealthStatus.Unsupported, Note = Strings["health.unsupported"] };
            return;
        }
        try
        {
            disk.Smart = await _health.GetHealthAsync(disk);
            Raise(nameof(SelectedDisk));
        }
        catch (Exception ex)
        {
            disk.Smart = new SmartData { IsSupported = false, Status = HealthStatus.Unsupported, Note = ex.Message };
        }
    }

    private void ApplyFilter()
    {
        if (string.IsNullOrWhiteSpace(_search))
        {
            if (!ReferenceEquals(VisibleDisks, Disks)) VisibleDisks = Disks;
            Raise(nameof(VisibleDisks));
            return;
        }
        var q = _search.Trim().ToLowerInvariant();
        var filtered = new ObservableCollection<PhysicalDisk>(Disks.Where(d =>
            (d.FriendlyName + " " + d.Model + " " + d.Manufacturer + " " + d.Number + " " + d.BusType + " " + d.SerialNumber)
            .ToLowerInvariant().Contains(q)));
        VisibleDisks = filtered;
    }

    // ---------- Operations pipeline: preview -> confirm -> execute ----------

    public void Preview(PendingOperation op)
    {
        op.Severity = SafetyPolicy.Classify(op.Kind);
        op.RequiresTypedConfirmation = SafetyPolicy.RequiresTypedConfirmation(op.Kind);
        PendingQueue.Add(op);
        Log.Info("Queued: " + op.Title, op.Description);
        RequestConfirm?.Invoke(op);
    }

    public async Task ExecuteAsync(PendingOperation op, CancellationToken ct = default)
    {
        PendingQueue.Remove(op);
        Status = "Executing: " + op.Title;
        var result = await _engine.ExecuteAsync(op, ct);
        Status = result.Message;
        Notify?.Invoke(result.Message, result.Success);
        await RefreshAsync(ct);
    }

    public void Discard(PendingOperation op)
    {
        PendingQueue.Remove(op);
        Log.Info("Discarded: " + op.Title);
    }

    public void QueueRescan() => Preview(OperationBuilder.Rescan());
    public void QueueOnline() { if (SelectedDisk is not null) Preview(OperationBuilder.OnlineDisk(SelectedDisk)); }
    public void QueueOffline() { if (SelectedDisk is not null) Preview(OperationBuilder.OfflineDisk(SelectedDisk)); }
    public void QueueReadOnly(bool on) { if (SelectedDisk is not null) Preview(OperationBuilder.SetReadOnly(SelectedDisk, on)); }
    public void QueueClean(bool full) { if (SelectedDisk is not null) Preview(OperationBuilder.Clean(SelectedDisk, full)); }
    public void QueueConvert(bool toGpt) { if (SelectedDisk is not null) Preview(OperationBuilder.Convert(SelectedDisk, toGpt)); }

    // ---------- Command palette ----------

    private List<PaletteCommand> _allCommands = new();

    private void BuildPalette()
    {
        _allCommands = new List<PaletteCommand>
        {
            new() { Id = "rescan", Title = "Rescan storage devices", Hint = "DiskPart RESCAN", Run = async () => await RescanHardwareAsync() },
            new() { Id = "refresh", Title = "Refresh dashboard", Hint = "Re-read disks", Run = async () => await RefreshAsync() },
            new() { Id = "format", Title = "Format USB…", Hint = "Quick-format wizard", Run = () => { CurrentPage = "format"; return Task.CompletedTask; } },
            new() { Id = "create", Title = "Create new partition…", Hint = "On selected disk", Run = () => { CurrentPage = "inspector"; return Task.CompletedTask; } },
            new() { Id = "gpt", Title = "Convert to GPT", Hint = "Selected disk", Run = () => { QueueConvert(true); return Task.CompletedTask; } },
            new() { Id = "mbr", Title = "Convert to MBR", Hint = "Selected disk", Run = () => { QueueConvert(false); return Task.CompletedTask; } },
            new() { Id = "remove-letter", Title = "Remove drive letter…", Hint = "Selected partition", Run = () => { CurrentPage = "inspector"; return Task.CompletedTask; } },
            new() { Id = "health", Title = "Show disk information", Hint = "Health page", Run = () => { CurrentPage = "health"; return Task.CompletedTask; } },
            new() { Id = "export-txt", Title = "Export disk report (TXT)", Hint = "Save report", Run = () => { ExportRequested?.Invoke("txt"); return Task.CompletedTask; } },
            new() { Id = "export-csv", Title = "Export disk report (CSV)", Hint = "Save report", Run = () => { ExportRequested?.Invoke("csv"); return Task.CompletedTask; } },
            new() { Id = "goto-dash", Title = "Go to Dashboard", Run = () => { CurrentPage = "dashboard"; return Task.CompletedTask; } },
            new() { Id = "goto-settings", Title = "Go to Settings", Run = () => { CurrentPage = "settings"; return Task.CompletedTask; } },
            new() { Id = "elevate", Title = "Restart as Administrator", Hint = "UAC elevation", Run = () => { DiskOperationEngine.RelaunchElevated(); return Task.CompletedTask; } },
        };
        FilterPalette();
    }

    public event Action<string>? ExportRequested;

    private void FilterPalette()
    {
        PaletteResults.Clear();
        var q = (_paletteQuery ?? "").Trim().ToLowerInvariant();
        foreach (var c in _allCommands.Where(c =>
                     string.IsNullOrEmpty(q) || c.Title.ToLowerInvariant().Contains(q) || c.Hint.ToLowerInvariant().Contains(q)))
            PaletteResults.Add(c);
    }

    public async Task RunPaletteCommandAsync(PaletteCommand cmd)
    {
        PaletteOpen = false;
        PaletteQuery = "";
        if (cmd.Run is not null) await cmd.Run();
    }
}
