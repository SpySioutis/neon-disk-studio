# SAFETY.md — the safety model

Disk tools can destroy data. Neon Disk Studio treats safety as a feature:

1. **Privilege transparency.** The sidebar always shows `🛡 Administrator` or
   `⚠ Not elevated` (`Environment.IsPrivilegedProcess`: an elevated token on
   Windows, root/sudo on Linux). Non-elevated executions fail fast with the
   elevation hint.
2. **No implicit targets.** Destructive builders require an explicit disk object.
   `SafetyPolicy.ValidateTarget` rejects null/invalid selections, and the view
   model runs it both when an operation is previewed and again right before it
   executes — the target must be a disk the last scan actually found. Discovery
   never invents a disk number: a disk record without one is dropped.
3. **System-disk guard.** Any disk reporting `IsSystem` **or** `IsBoot` is
   blocked from destructive workflows unless explicitly acknowledged: the
   confirm dialog shows a red system-disk warning and keeps **Execute**
   disabled until the acknowledgement checkbox is ticked. The format wizard
   also flags volumes that live on the system/boot disk.
4. **Typed confirmation.** Every destructive kind — `clean`, `clean all`,
   format, delete-partition, delete-all, convert, shrink **and initialize**
   (it overwrites the start and end of a disk that Windows merely *shows* as
   RAW — a Linux filesystem or a damaged table can still hold data) — requires
   typing exactly `ERASE DISK`. `RequiresTypedConfirmation` is derived from the
   severity classification, so the two cannot drift apart. `Enter` never
   triggers Execute; `Esc` cancels.
5. **Parameter whitelist.** Values that end up inside PowerShell/DiskPart
   scripts are validated by `SafetyPolicy.ValidateParameters` before any plan
   is built (the planner, the engine and the CLI all refuse otherwise): drive
   ASCII letters `A–Z`, sizes like `500MB`/`50GB`/`1.5TB` (ASCII digits only,
   no surrounding whitespace — look-alikes such as full-width digits or the
   Kelvin sign are refused), filesystems `FAT32/exFAT/NTFS/ReFS`, partition
   style `GPT/MBR`, labels ≤ 32 chars without control characters, volume ids
   of the form `\\?\Volume{GUID}\`, and the recorded target identity (below). Labels are passed as PowerShell single-quoted
   literals with straight *and* typographic quotes escaped
   (`OperationPlanner.PsQuote`).
6. **Preview before execution — with the exact commands.** Every operation is
   queued as a `PendingOperation` with a human-readable consequence string
   (`DescribeConsequences`: model, capacity, bus type, serial; for formats the
   volume letter, filesystem, label and quick/full). `OperationPlanner` turns
   it into an `OperationPlan` — the ordered DiskPart/PowerShell scripts — and
   the confirm dialog shows that plan verbatim (**Show exact commands**, with
   Copy). `DiskOperationEngine` executes the *same* plan object, so what you
   read is what runs. `nds plan` prints the same plan in a terminal.
7. **The confirmed disk is the disk that gets changed.** Disk numbers and drive
   letters are reassigned when devices come and go (swap two USB sticks and the
   new one can inherit “Disk 2” and “E:”). So the identity of the disk shown in
   the preview — exact size and the OS device id (Get-Disk `UniqueId`) — is
   recorded with the operation and checked three times: when the confirm
   dialog opens (it shows the recorded disk, never whatever now has that
   number), again in the view model right before execution (together with the
   system/boot check on *that* disk, using the acknowledgement the user really
   gave), and finally as **step 1 of the plan** in PowerShell, immediately
   before anything changes: the disk must still have that size and id, and a
   volume addressed by letter must still be on that disk. Otherwise the
   operation stops with “nothing was changed — re-scan and start again”.
8. **Preview-only backends.** On a read-only backend (Linux) the confirm dialog
   has no Execute button and no phrase box; the engine additionally refuses
   every privileged operation off Windows.
9. **Quick vs full is explicit.** Separate buttons, separate descriptions; full
   format warns it rewrites every sector.
10. **Verified success.** A plan succeeds only if **every** step succeeds:
   - PowerShell steps run with `$ErrorActionPreference = 'Stop'`, so any cmdlet
     error or `throw` gives a non-zero exit code. Each one ends with a
     post-condition re-query (after `Update-HostStorageCache`) that throws on
     mismatch: online/offline/read-only flags, partition style after
     initialize, the new volume's filesystem after create, the deleted
     partition's offset gone, partition size grew/shrank, letter
     assigned/removed, filesystem after format, label after relabel.
   - DiskPart steps (clean, clean all, convert, active) must exit 0 with no
     error marker in the output, and are always followed by a PowerShell
     verification step (disk still present, uninitialized and without
     partitions / partition style / partition active). DiskPart's prose is localized, so the positive confirmation comes
     from that locale-independent re-query, not from English words like
     “succeeded”. (Rescan, which changes nothing, is judged by its exit code.)
   - A failure reports which step failed, its exit code and the raw output.
   - Steps whose real work runs inside Windows' storage service (clean all,
     format, create, extend, shrink) have **no deadline**: killing the script
     would not stop that work, so a timeout would misreport a running
     operation. If a shorter step does time out, the result says the outcome
     is *unknown* and that Windows may still be working — never a plain failure.
   - If formatting a newly created partition fails (e.g. FAT32 over 32 GB, ReFS
     unsupported), the new, empty partition is removed again. The dialogs
     refuse FAT32 above 32 GB up front.
11. **Readable output.** PowerShell steps force UTF-8 output and DiskPart output
    is decoded with the console's OEM code page, so localized error text and
    non-ASCII labels reach the user intact.
12. **No script tampering, no PATH hijack.** The app runs elevated, so nothing it
    executes may be modifiable by the non-elevated user:
    - PowerShell is started by absolute path (`%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe`,
      else PowerShell 7 under Program Files) — never a bare `powershell`/`pwsh`
      resolved through PATH.
    - PowerShell scripts are passed with `-EncodedCommand`: there is no script
      file that another process could rewrite before it runs, and a
      Group-Policy execution policy cannot block them.
    - DiskPart needs a script file: when elevated it is written into a fresh
      folder under `%SystemRoot%\Temp` created with an ACL that admits only
      Administrators and SYSTEM (in the user's `%TEMP%`, a same-user process
      could swap `select disk 2` for `select disk 0` before DiskPart reads it).
13. **One operation at a time.** A second execution while one is running is
    refused, so is a hardware rescan; the re-scan after an operation is never
    dropped (if a scan is already running, another one follows it).
14. **Health is never invented.** SMART readings the device does not report
    stay empty (“not reported”). The status comes from a fixed, documented
    rule set (`HealthAssessor`):
    - *Critical* — the device's own SMART self-assessment predicts failure, or
      an NVMe critical-warning bit other than temperature is set (spare below
      threshold, reliability degraded, read-only media, backup device failed).
    - *Warning* — any reallocated, pending or uncorrectable sector; any media /
      uncorrected error; ≥ 90 % of rated endurance used; NVMe temperature bit;
      temperature ≥ 55 °C on rotational disks or ≥ 70 °C otherwise.
    - *Healthy* — at least one reading reported and none of the above.
    - *Unsupported* — nothing reported.

    A query that could not run at all (no root/elevation, `smartctl` missing,
    timeout) is flagged as a **read failure** with the reason — it is never
    presented as “this device has no SMART”, and `nds health` exits with 1.
15. **Read-only CLI.** `nds` lists, reports, reads health and prints plans; it
    has no command that executes an operation.
16. **Audit trail.** `ActivityLog` records every step and mirrors to
    `%LocalAppData%/NeonDiskStudio/logs/activity-YYYY-MM-DD.log`
    (the CLI and the tests keep their log in memory only).
17. **Recovery honesty.** The app offers rescan/relist guidance after deletions
    but never claims data is recoverable.

## Confirmation phrase

```
ERASE DISK
```
