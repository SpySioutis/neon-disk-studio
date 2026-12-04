# MANUAL — Neon Disk Studio user guide

**NEON DISK STUDIO — Your disks. Your control. Zero command-line hassle.**

A graphical alternative to DiskPart for Windows: browse every drive, create /
delete / extend / shrink partitions, format volumes, convert MBR↔GPT, monitor
SMART health — all through a modern interface, with every dangerous action
gated behind a preview that shows the exact commands, plus typed confirmation.

---

## 1. Requirements

| Need | Details |
|---|---|
| OS (full power) | Windows 10 / 11, 64-bit |
| OS (demo / browse) | Linux works with a read-only backend (`lsblk`); macOS builds but has no `lsblk`, so it finds no disks |
| Runtime to build | .NET 8 SDK ([download](https://dotnet.microsoft.com/download)) |
| Rights | Administrator on Windows for anything that writes to a disk |
| Shell | PowerShell 5.1+ on Windows (preinstalled) |
| Linux health (optional) | `smartctl` from smartmontools 7.0+, usually run as root |

> No installer yet: you run from source or from a `publish-*` folder.
> See `BUILD.md` for SDK setup including machines without root/ICU.

## 2. Starting the app

| System | Action |
|---|---|
| Linux / macOS terminal | `./start.sh` |
| macOS Finder | double-click `start.command` |
| Windows | double-click `start.bat` |
| Windows, full power | right-click `start.bat` → **Run as administrator** |
| Any terminal, no GUI | `nds …` command line (see [section 6](#6-command-line-nds)) |

First launch shows a one-screen welcome tour; once you close it, it stays
closed (Settings → **Show welcome tour** brings it back). The sidebar always
tells the truth about privileges: `🛡 Administrator` or `⚠ Not elevated`, plus
which backend is active (Windows Storage API vs. Linux block devices).

![First-launch tutorial](docs/screenshots/onboarding.png)

Useful flags (all three launchers):

- `--build-only` — compile everything, don't open the GUI
- `--check` — build + run the automated safety/test suite

## 3. Tour

### 3.1 Dashboard
The home screen lists every physical disk as a card: disk number, model,
capacity, partition count, partition style (MBR/GPT), bus type
(USB/SATA/NVMe…), media (HDD/SSD), online/offline and read-only state.
Each card has a **proportional disk map**: every colored segment is a real
partition sized to scale, and the **solid part of a segment is how full that
volume is** (as reported by the OS; partitions without a mounted filesystem
are drawn plain). The grey segment is unallocated space. Hover a segment for
the exact numbers. The line under the map shows the free space in mounted
volumes and the unallocated space on the disk.

Click a card to select that disk (it gets an accent border). The search box
filters by model, serial, bus, device path and also by partition label,
filesystem, drive letter or mount point (e.g. `/home`, `E:`). `⟳ Rescan`
re-enumerates the hardware buses.

![Dashboard](docs/screenshots/dashboard.png)

### 3.2 Inspector (click a disk, then Inspector)
Full detail: model, serial, firmware, logical/physical sector sizes, device
path, and a partition table with drive letter or mount point, filesystem,
size, **offset**, label and **used/free space**. A partition whose offset is
not a multiple of 4 KiB (or of the physical sector size) is flagged
`⚠ not 4K-aligned` — that costs performance on SSDs and Advanced Format disks.
Every action:

- **Disk:** bring online / take offline, set / clear read-only, convert to
  GPT / MBR, clean, CLEAN ALL, initialize (only offered for uninitialized
  disks — and treated as destructive, because a disk Windows cannot read, such
  as a Linux disk, also looks uninitialized), copy details to clipboard.
- **Partition** (select one first): new partition, extend into all of the
  free space directly following it, shrink to a size you type (e.g. `50GB`,
  `500MB`, `1.5TB`), delete, assign / remove drive letter, mark active (MBR only).
  Partitions without a filesystem show their type (e.g. `[BIOS boot]`).

Sizes, drive letters and labels are checked as you enter them; invalid input
is rejected with a hint before anything is queued (including FAT32 above 32 GB,
which Windows cannot format — pick exFAT or NTFS). Your partition selection is
kept across re-scans. Nothing runs immediately: every action opens the
confirm dialog (3.8).

![Disk inspector](docs/screenshots/inspector.png)

### 3.3 Format wizard (`⚡ Format wizard`)
Three steps: pick the target volume (each entry shows its label, filesystem,
size and how full it is) → file system (FAT32 / exFAT / NTFS / ReFS) + label
(max 32 characters) → **Quick** or **Full** format. Volumes on the system/boot
disk are flagged in red. Quick resets file tables in seconds; Full rewrites
every sector and takes much longer. Only volumes with a drive letter are
listed, so on the Linux backend the list is empty.

![Format wizard](docs/screenshots/format-wizard.png)

### 3.4 Health (`💚 Health`)
Temperature, power-on hours, power cycles, wear (share of rated endurance
used), bad sectors (reallocated / pending / uncorrectable), media errors and
the device's own failure prediction — **only what the device actually
reports.** Anything missing shows as “not reported by device”, which is *not*
a failure.

- **Windows:** reliability counters (`Get-StorageReliabilityCounter`) and WMI
  failure prediction (`MSStorageDriver_FailurePredictStatus`) for that disk.
- **Linux:** `smartctl -j -a /dev/…` (smartmontools 7.0+). Reading SMART
  usually needs root; without it the page says so instead of showing values.

SMART is read when the Health page is open (it starts PowerShell or smartctl,
so it is not done on every click elsewhere); **Refresh health** reads again.
If the query itself fails (no Administrator/root rights, smartctl missing,
timeout) the page says exactly that — it is not presented as “this device has
no SMART”.

The status is decided by a documented rule set (also shown on the page):

| Status | When |
|---|---|
| **Critical — back up immediately** | the device predicts its own failure (including smartctl's “DISK FAILING” and attributes failing *now*), or an NVMe drive reports low spare capacity, degraded reliability, read-only media or a failed backup device |
| **Warning** | any reallocated, pending or uncorrectable sector; any media error; ≥ 90 % of rated endurance used; temperature ≥ 55 °C (hard disks) or ≥ 70 °C (SSDs); NVMe temperature warning |
| **Healthy** | readings were reported and none of the above applies |
| **Unsupported** | the device reports nothing (common for USB bridges, SD cards) |

The reasons behind a Warning/Critical status are listed under it.

![Device health](docs/screenshots/health.png)

### 3.5 Activity (`📝 Activity`)
Every scan, preview, execution and failure, with timestamps — also mirrored to
daily log files. The list scrolls and opens at the newest entry. Copy the
whole log as TXT or CSV for support tickets.

### 3.6 Settings (`⚙️ Settings`)
Dark / light theme, accent color dots, English / Ελληνικά, **Show welcome
tour**, **Reset appearance**, TXT/CSV/JSON report export, elevation helper,
and the safety recap. Appearance, language and the welcome-tour state are
**saved automatically** (path shown on the page):

- Windows: `%LocalAppData%\NeonDiskStudio\settings.json`
- Linux: `~/.local/share/NeonDiskStudio/settings.json`

A missing or damaged settings file is ignored (defaults are used), never fatal.
Greek translates the navigation, the header, the welcome tour and the
dashboard title; other pages stay in English.

### 3.7 Command palette (`Ctrl+K` or `⌘K`)
Type what you want in plain words: `Format USB`, `Convert to GPT`, `Rescan`,
`Remove drive letter`, `Export disk report (JSON)`, `Show welcome tour`…
`Enter` runs the highlighted (or first) result, `Esc` closes.

### 3.8 Confirm dialog and exact commands
Every operation goes through one dialog that shows:

1. the exact target (model, capacity, bus, serial) and the consequences,
2. a severity badge (CATASTROPHIC / DESTRUCTIVE / Reversible),
3. **Show exact commands** — the DiskPart and PowerShell scripts that will run,
   in order, exactly as the engine will execute them. Step 1 is always a
   **safety check** that the disk is still the one you are looking at (same
   size and device id — numbers and letters change when devices are plugged
   in or out); the last steps re-query the disk to verify the result.
   **Copy commands** puts them on the clipboard,
4. for destructive actions (clean, CLEAN ALL, convert, delete, format,
   shrink, initialize): a box where you must type exactly `ERASE DISK`,
5. on the system/boot disk: an acknowledgement checkbox — **Execute** stays
   disabled until both are done. `Esc` cancels; `Enter` never executes.

On the Linux backend the dialog is **preview only**: you can read and copy the
commands (they are what would run on Windows), but there is no Execute button.

## 4. Safety model (short version)

Full rules: [`docs/SAFETY.md`](docs/SAFETY.md). The essentials:

1. Nothing is ever pre-selected for destruction; the system/boot disk is
   blocked unless you explicitly acknowledge it.
2. Destructive actions need typed `ERASE DISK`; all inputs are validated
   before they reach Windows, and you can read the exact commands first.
3. Success is reported **only when Windows confirms it**: every step must pass,
   including a re-query of the disk after the change. Anything else is shown as
   failure with the raw error and the step that failed.
4. Quick format ≠ full format; CLEAN ALL zeroes the entire disk.
5. One operation runs at a time.
6. Recovery is never promised — see [`docs/RECOVERY.md`](docs/RECOVERY.md)
   if something was deleted by accident (first rule: stop writing to it).

## 5. Exporting reports

Settings → Export, or palette → `Export disk report`:

| Format | Use |
|---|---|
| TXT | human-readable: disks, partitions, usage, health (if loaded) |
| CSV | spreadsheets — one row per disk and per partition; text that looks like a formula is neutralized |
| JSON | scripts/tools — `schemaVersion: 1`, stable field names, unknown values are `null` |

Inspector → Copy details copies one disk's TXT report. The same reports are
available headlessly via `nds report`.

## 6. Command line (`nds`)

`nds` is a **read-only** companion for terminals, scripts and support tickets.
It never changes a disk — there is deliberately no command that executes an
operation.

```text
nds list                                   table of all disks
nds show <disk>                            one disk + partitions (usage, mount points)
nds report [--format txt|csv|json] [--output FILE]
nds health <disk>                          SMART readings + assessment
nds plan <operation> [options]             print the exact scripts (dry run)
nds help | version
```

`nds plan` uses the same planner as the app, so it prints exactly what the
confirm dialog would show, for example:

```bash
nds plan clean --disk 2
nds plan format --letter E --fs exFAT --label "MY USB" --full
nds plan shrink --disk 1 --partition 2 --size 40GB
```

Exit codes: `0` ok · `1` error (including “SMART could not be read”, e.g. not
root) · `2` usage error (including refused parameters) · `3` health warning ·
`4` health critical — so `nds health 0 || echo "check disk 0"` works in
scripts. `nds plan` has no target to check, so its plans start without the
safety-check step the app adds. Ctrl+C cancels cleanly (exit 1). Run it with
`dotnet run --project src/NeonDiskStudio.Cli -- <args>` or use the published
`nds` / `nds.exe` (see BUILD.md). On Linux, `sudo nds health <disk>` reads SMART.

## 7. Troubleshooting

| Symptom | Fix |
|---|---|
| `Couldn't find a valid ICU package` (Linux) | launchers handle it automatically; manual builds: `export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` |
| `No devices found` on Windows | run elevated; check `Get-Disk` works in PowerShell |
| “Discovery failed: lsblk … not found” | Linux backend needs util-linux `lsblk`; macOS has none |
| Operation fails with access error | restart as Administrator (`net session` test in `start.bat` tells you) |
| A failure names a “Verify” step | the tool reported success but the re-query did not confirm the change — rescan and check the disk before retrying |
| “Safety check failed: Disk N is no longer the disk you confirmed” / “The target disk changed…” | a device was plugged in or out and numbers/letters moved; nothing was changed — re-scan, re-select the disk, start again |
| “…the outcome is UNKNOWN and Windows may still be working” | a step ran out of time; Windows may still be busy with the disk — wait, then re-scan before doing anything else |
| “Formatting the new partition failed, so it was removed again” | the filesystem was refused (e.g. FAT32 over 32 GB, ReFS unsupported); the disk is as before — pick another filesystem |
| Shrink fails | unmovable system files or size too small — free space, defragment, retry smaller |
| Convert fails | disk must usually be empty (clean) first; back up, then clean |
| Extend fails “nothing to extend” | no unallocated space directly *after* the partition — Windows can only grow into following space |
| “Another operation is still running” | wait for the current operation to finish; only one runs at a time |
| ReFS format fails | device/Windows doesn't support it — pick NTFS or exFAT |
| SMART shows “not reported” | normal for many USB enclosures/controllers, not a fault |
| Linux health: “smartctl … not installed” / “needs root” | install smartmontools 7.0+; run `sudo nds health <disk>` |
| Windows health: “Windows refused the SMART queries” | restart the app as Administrator |
| Theme/accent not remembered | the settings file could not be written — see the warning in the Activity log |
| GUI won't start headless | it needs a desktop session (`DISPLAY`/`WAYLAND_DISPLAY`); use `nds` instead |

## 8. FAQ

- **Is this a DiskPart replacement?** It's a graphical alternative covering
  the everyday DiskPart workflows — mapping in [`docs/DISKPART-MAP.md`](docs/DISKPART-MAP.md).
- **Can I see what it will actually run?** Yes — **Show exact commands** in
  every confirm dialog, or `nds plan …` in a terminal.
- **Can I run it on Linux/macOS?** Linux: yes for browsing, health and
  previews (real `lsblk`/`smartctl` data); operations are Windows-only and
  open as previews. macOS: builds and starts, but finds no disks.
- **Will it touch Disk 0 by itself?** No. No destructive flow has an implicit
  target, and the system disk is guarded even when explicitly chosen.
- **Where are logs and settings?** Windows: `%LocalAppData%/NeonDiskStudio/`
  (`logs/`, `settings.json`); Linux: `~/.local/share/NeonDiskStudio/`.
