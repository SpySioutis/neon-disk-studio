# SAFETY.md — the safety model

Disk tools can destroy data. Neon Disk Studio treats safety as a feature:

1. **Privilege transparency.** The sidebar always shows `🛡 Administrator` or
   `⚠ Not elevated`. Non-elevated executions fail fast with the elevation hint.
2. **No implicit targets.** Destructive builders require an explicit disk object.
   `SafetyPolicy.ValidateTarget` rejects null/invalid selections.
3. **System-disk guard.** Any disk reporting `IsSystem`/`IsBoot` is blocked from
   ordinary destructive workflows. The confirm dialog shows a red system-disk
   warning plus a mandatory acknowledgement checkbox.
4. **Typed confirmation.** `clean`, `clean all`, format, delete-partition,
   convert and delete-all require typing exactly `ERASE DISK`.
5. **Preview before execution.** Every operation is queued as a `PendingOperation`
   with a human-readable consequence string (`DescribeConsequences`) including
   model, capacity, bus type and serial before anything runs.
6. **Quick vs full is explicit.** Separate buttons, separate descriptions; full
   format warns it rewrites every sector.
7. **Verified success.** The engine checks exit codes, scans output for error
   markers, and re-queries state (e.g. `IsOffline` after online/offline) before
   reporting success. Failures return the raw stderr.
8. **Audit trail.** `ActivityLog` records every step and mirrors to
   `%LocalAppData%/NeonDiskStudio/logs/activity-YYYY-MM-DD.log`.
9. **Recovery honesty.** The app offers rescan/relist guidance after deletions
   but never claims data is recoverable.

## Confirmation phrase

```
ERASE DISK
```
