namespace NeonDiskStudio.Core.Localization;

public enum AppLanguage { English, Greek }

public sealed class Localizer
{
    private AppLanguage _language = AppLanguage.English;

    public AppLanguage Language
    {
        get => _language;
        set { _language = value; Changed?.Invoke(this, EventArgs.Empty); }
    }

    public event EventHandler? Changed;

    private static readonly Dictionary<string, (string En, string El)> Strings = new()
    {
        ["app.title"] = ("NEON DISK STUDIO", "NEON DISK STUDIO"),
        ["app.tagline"] = ("Your disks. Your control. Zero command-line hassle.", "Οι δίσκοι σου. Ο έλεγχός σου. Χωρίς γραμμή εντολών."),
        ["nav.dashboard"] = ("Dashboard", "Πίνακας"),
        ["nav.health"] = ("Health", "Υγεία"),
        ["nav.activity"] = ("Activity", "Δραστηριότητα"),
        ["nav.settings"] = ("Settings", "Ρυθμίσεις"),
        ["dashboard.title"] = ("Storage devices", "Συσκευές αποθήκευσης"),
        ["dashboard.rescan"] = ("Rescan", "Επανάληψη σάρωσης"),
        ["dashboard.search"] = ("Search disks…", "Αναζήτηση δίσκων…"),
        ["disk.online"] = ("Online", "Συνδεδεμένος"),
        ["disk.offline"] = ("Offline", "Αποσυνδεδεμένος"),
        ["disk.unallocated"] = ("Unallocated", "Μη κατανεμημένος"),
        ["op.preview"] = ("Preview operation", "Προεπισκόπηση λειτουργίας"),
        ["op.execute"] = ("Execute", "Εκτέλεση"),
        ["op.cancel"] = ("Cancel", "Ακύρωση"),
        ["safety.typeToConfirm"] = ("Type ERASE DISK to confirm", "Πληκτρολογήστε ERASE DISK για επιβεβαίωση"),
        ["format.quick"] = ("Quick format", "Γρήγορη διαμόρφωση"),
        ["format.full"] = ("Full format", "Πλήρης διαμόρφωση"),
        ["cmd.paletteHint"] = ("Type a command… e.g. “Format USB”", "Πληκτρολογήστε εντολή… π.χ. «Format USB»"),
        ["health.unsupported"] = ("Not reported by this device — not a failure.", "Δεν αναφέρεται από τη συσκευή — δεν είναι βλάβη."),
        ["onboarding.start"] = ("Explore my disks", "Εξερεύνηση δίσκων"),
    };

    public string Get(string key)
    {
        if (Strings.TryGetValue(key, out var v))
            return _language == AppLanguage.Greek ? v.El : v.En;
        return key;
    }

    public string this[string key] => Get(key);
}
