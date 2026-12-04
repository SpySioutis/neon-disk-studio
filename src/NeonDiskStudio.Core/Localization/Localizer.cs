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

    // Greek covers the app shell (navigation, header, welcome tour, dashboard
    // title); the inner pages are English. Keep both columns in sync.
    private static readonly Dictionary<string, (string En, string El)> Strings = new()
    {
        ["app.title"] = ("NEON DISK STUDIO", "NEON DISK STUDIO"),
        ["app.tagline"] = ("Your disks. Your control. Zero command-line hassle.", "Οι δίσκοι σου. Ο έλεγχός σου. Χωρίς γραμμή εντολών."),
        ["nav.dashboard"] = ("Dashboard", "Πίνακας"),
        ["nav.inspector"] = ("Inspector", "Επιθεώρηση"),
        ["nav.format"] = ("Format wizard", "Οδηγός διαμόρφωσης"),
        ["nav.health"] = ("Health", "Υγεία"),
        ["nav.activity"] = ("Activity", "Δραστηριότητα"),
        ["nav.settings"] = ("Settings", "Ρυθμίσεις"),
        ["nav.paletteHint"] = ("Ctrl+K — command palette", "Ctrl+K — παλέτα εντολών"),
        ["header.search"] = ("🔍 Search disks…  (Ctrl+K for commands)", "🔍 Αναζήτηση δίσκων…  (Ctrl+K για εντολές)"),
        ["header.commands"] = ("⌘K Commands", "⌘K Εντολές"),
        ["header.rescan"] = ("⟳ Rescan", "⟳ Σάρωση"),
        ["badge.admin"] = ("🛡 Administrator", "🛡 Διαχειριστής"),
        ["badge.notElevated"] = ("⚠ Not elevated", "⚠ Χωρίς δικαιώματα διαχειριστή"),
        ["dashboard.title"] = ("Storage devices", "Συσκευές αποθήκευσης"),
        ["dashboard.rescanHardware"] = ("⟳  Rescan hardware", "⟳  Επανασάρωση υλικού"),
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
        ["onboarding.title"] = ("✨ Welcome to NEON DISK STUDIO", "✨ Καλώς ήρθατε στο NEON DISK STUDIO"),
        ["onboarding.body"] = (
            "1 · Browse every drive on the Dashboard — click a disk to inspect it.  " +
            "2 · Every action opens a preview first, with the exact commands it will run; destructive ones need you to type ERASE DISK.  " +
            "3 · Press Ctrl+K and type what you want — “Format USB”, “Convert to GPT”…  " +
            "Safety first: the system disk is protected, nothing is pre-selected, and success is only reported when Windows confirms it.",
            "1 · Δείτε κάθε δίσκο στον Πίνακα — κάντε κλικ σε έναν δίσκο για να τον επιθεωρήσετε.  " +
            "2 · Κάθε ενέργεια ανοίγει πρώτα προεπισκόπηση με τις ακριβείς εντολές που θα εκτελεστούν· οι καταστροφικές απαιτούν να πληκτρολογήσετε ERASE DISK.  " +
            "3 · Πατήστε Ctrl+K και γράψτε τι θέλετε — «Format USB», «Convert to GPT»…  " +
            "Πρώτα η ασφάλεια: ο δίσκος συστήματος προστατεύεται, τίποτα δεν είναι προεπιλεγμένο και η επιτυχία αναφέρεται μόνο όταν την επιβεβαιώσουν τα Windows."),
        ["onboarding.start"] = ("Explore my disks  →", "Εξερεύνηση δίσκων  →"),
        ["onboarding.admin"] = ("Running as Administrator — full power unlocked.", "Εκτέλεση ως διαχειριστής — πλήρης πρόσβαση."),
        ["onboarding.tipWindows"] = (
            "Tip: disk operations need Administrator rights — restart Neon Disk Studio as Administrator (right-click → Run as administrator).",
            "Συμβουλή: οι λειτουργίες δίσκου απαιτούν δικαιώματα διαχειριστή — επανεκκινήστε το Neon Disk Studio ως διαχειριστής (δεξί κλικ → Εκτέλεση ως διαχειριστής)."),
        ["onboarding.tipLinux"] = (
            "Tip: on Linux the app is read-only — you can browse disks and preview every operation's exact commands; SMART health via smartctl usually needs root.",
            "Συμβουλή: στο Linux η εφαρμογή είναι μόνο για ανάγνωση — μπορείτε να δείτε τους δίσκους και τις ακριβείς εντολές κάθε λειτουργίας· η υγεία SMART μέσω smartctl συνήθως απαιτεί root."),
    };

    /// <summary>Keys known to the localizer (for tests: every key has both languages).</summary>
    public static IEnumerable<string> Keys => Strings.Keys;

    public string Get(string key)
    {
        if (Strings.TryGetValue(key, out var v))
            return _language == AppLanguage.Greek ? v.El : v.En;
        return key;
    }

    public string this[string key] => Get(key);
}
