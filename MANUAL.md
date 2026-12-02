# MANUAL — Neon Disk Studio user guide

**NEON DISK STUDIO — Your disks. Your control. Zero command-line hassle.**

A graphical alternative to DiskPart for Windows: browse every drive, create /
delete / extend / shrink partitions, format volumes, convert MBR↔GPT, monitor
SMART health — all through a modern interface, with every dangerous action
gated behind preview + typed confirmation.

---

## 1. Requirements

| Need | Details |
|---|---|
| OS (full power) | Windows 10 / 11, 64-bit |
| OS (demo / browse) | Linux or macOS work with a read-only backend |
| Runtime to build | .NET 8 SDK ([download](https://dotnet.microsoft.com/download)) |
| Rights | Administrator on Windows for anything that writes to a disk |
| Shell | PowerShell 5.1+ on Windows (preinstalled) |

> No installer yet: you run from source or from a `publish-*` folder.
> See `BUILD.md` for SDK setup including machines without root/ICU.

## 2. Starting the app

| System | Action |
|---|---|
| Linux / macOS terminal | `./start.sh` |
| macOS Finder | double-click `start.command` |
| Windows | double-click `start.bat` |
| Windows, full power | right-click `start.bat` → **Run as administrator** |

First launch shows a one-screen tutorial. The sidebar always tells the truth
about privileges: `🛡 Administrator` or `⚠ Not elevated`, plus which backend is
active (Windows Storage API vs. Linux block devices).

![First-launch tutorial](docs/screenshots/onboarding.png)

Useful flags (all three launchers):

- `--build-only` — compile everything, don't open the GUI
- `--check` — build + run the automated safety/test suite

## 3. Tour

### 3.1 Dashboard
The home screen lists every physical disk as a card: disk number, model,
manufacturer, capacity, used/free space, partition count, partition style
(MBR/GPT), bus type (USB/SATA/NVMe…), online/offline and read-only state.
Each card has a **proportional disk map** — every colored segment is a real
partition sized to scale; the hatched segment is unallocated space. Hover a
segment for details. Click a card to select that disk, use the search box to
filter, `⟳ Rescan` re-enumerates the hardware buses.

![Dashboard](docs/screenshots/dashboard.png)

### 3.2 Inspector (click a disk, then Inspector)
Full detail: serial number, firmware, sector sizes, partition table with
**offsets** (useful to check alignment — healthy offsets are multiples of
4 KiB / 1 MiB), and every action:

- **Disk:** bring online / take offline, set / clear read-only, convert to
  GPT / MBR, clean, CLEAN ALL, initialize (only offered for blank disks),
  copy details to clipboard.
- **Partition** (select one first): new partition, extend into following free
  space, shrink to a size you type, delete, assign / remove drive letter,
  mark active (MBR only).

Nothing runs immediately: each button opens a **preview dialog** describing
the exact target (model, capacity, bus, serial) and consequences. Destructive
ones require typing exactly `ERASE DISK` (and an extra checkbox for the
system disk, which is blocked from ordinary workflows anyway).

![Disk inspector](docs/screenshots/inspector.png)

### 3.3 Format wizard (`⚡ Format wizard`)
Three steps: pick the target volume → file system (FAT32 / exFAT / NTFS /
ReFS) + label → **Quick** or **Full** format. Quick resets file tables in
seconds; Full rewrites every sector and takes much longer. The preview warns
you the volume is mounted — close all apps/files using it first.

![Format wizard](docs/screenshots/format-wizard.png)

### 3.4 Health (`💚 Health`)
Temperature, power-on hours, power cycles, wear level, failure prediction —
**only what Windows actually reports.** Anything missing shows as “not
reported by device”, which is *not* a failure. A `CRITICAL` state means back
up immediately.

![Device health](docs/screenshots/health.png)

### 3.5 Activity (`📝 Activity`)
Every scan, preview, execution and failure, with timestamps — also mirrored to
daily log files. Copy the whole log as TXT or CSV for support tickets.

### 3.6 Settings (`⚙️ Settings`)
Dark / light mode, accent color dots, English / Ελληνικά, TXT/CSV report
export, elevation helper, and the safety recap.

### 3.7 Command palette (`Ctrl+K` or `⌘K`)
Type what you want in plain words: `Format USB`, `Convert to GPT`, `Rescan`,
`Remove drive letter`, `Export disk report`… `Enter` runs, `Esc` closes.

## 4. Safety model (short version)

Full rules: [`docs/SAFETY.md`](docs/SAFETY.md). The essentials:

1. Nothing is ever pre-selected for destruction; the system disk is blocked.
2. Destructive actions need typed `ERASE DISK`.
3. Success is reported **only when Windows confirms it** (exit code + output
   scan + state re-query). Anything else is shown as failure with the raw error.
4. Quick format ≠ full format; CLEAN ALL zeroes the entire disk.
5. Recovery is never promised — see [`docs/RECOVERY.md`](docs/RECOVERY.md)
   if something was deleted by accident (first rule: stop writing to it).

## 5. Exporting reports

Settings → Export, or palette → `Export disk report`: TXT (human-readable) or
CSV (spreadsheet). Inspector → Copy details copies one disk's report.

## 6. Troubleshooting

| Symptom | Fix |
|---|---|
| `Couldn't find a valid ICU package` (Linux) | launchers handle it automatically; manual builds: `export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` |
| `No devices found` on Windows | run elevated; check `Get-Disk` works in PowerShell |
| Operation fails with access error | restart as Administrator (`net session` test in `start.bat` tells you) |
| Shrink fails | unmovable system files or size too small — free space, defragment, retry smaller |
| Convert fails | disk must usually be empty (clean) first; back up, then clean |
| ReFS format fails | device/Windows doesn't support it — pick NTFS or exFAT |
| SMART shows “not reported” | normal for many USB enclosures/controllers, not a fault |
| GUI won't start headless | it needs a desktop session (`DISPLAY`/`WAYLAND_DISPLAY`) |

## 7. FAQ

- **Is this a DiskPart replacement?** It's a graphical alternative covering
  the everyday DiskPart workflows — mapping in [`docs/DISKPART-MAP.md`](docs/DISKPART-MAP.md).
- **Can I run it on Linux/macOS?** Yes for browsing (real `lsblk` data);
  privileged operations are Windows-only and clearly labeled as disabled.
- **Will it touch Disk 0 by itself?** No. No destructive flow has an implicit
  target, and the system disk is guarded even when explicitly chosen.
- **Where are logs?** Windows: `%LocalAppData%/NeonDiskStudio/logs/`;
  Linux: `~/.local/share/NeonDiskStudio/logs/`.
