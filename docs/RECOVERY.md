# Partition recovery guidance

Neon Disk Studio is honest about recovery: **deleting a partition, cleaning a
disk or formatting a volume makes data inaccessible through normal means, and
recovery is never guaranteed.**

What the app does offer after an accidental deletion:

1. **Rescan hardware** (Dashboard → ⟳ Rescan) — re-enumerates all buses. If a
   partition operation was interrupted, the device sometimes reappears with its
   original layout once Windows re-reads it.
2. **Re-list + compare** — the dashboard re-scans automatically after every
   operation. Compare the current disk map with the activity log
   (`%LocalAppData%/NeonDiskStudio/logs/activity-YYYY-MM-DD.log`) to see
   exactly what changed. If you exported a report *before* the change
   (Settings → Export, or `nds report --format json --output before.json`),
   it records the old partition layout — sizes and **offsets** — which is
   exactly what a recovery tool needs to look for.
3. **Do not write to the affected disk.** Every new write reduces the chance
   that a dedicated recovery tool can reconstruct data. Take the disk offline
   (Inspector → Take offline) until you are ready.
4. **Use a dedicated recovery product** (e.g. a file-carving tool) for the
   actual recovery attempt — that is outside this app's scope, and any tool
   claiming guaranteed recovery should not be trusted.

Prevention (built into the app): exact-command preview, typed `ERASE DISK`
confirmation, system/boot-disk acknowledgement, explicit target
identification, verified-success reporting — and a habit worth keeping:
export a JSON report before any destructive change.
