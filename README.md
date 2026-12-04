# NEON DISK STUDIO — Your disks. Your control. Zero command-line hassle.

A premium, Gen Z-inspired graphical alternative to DiskPart for Windows, built with
C# / .NET 8 / Avalonia UI. Every operation executes against **real Windows storage
APIs** (PowerShell Storage module, WMI `Win32_DiskDrive`, `MSStorageDriver` SMART,
DiskPart for converts/cleans). Nothing is simulated: success is only reported when
Windows confirms it — every operation re-queries the disk afterwards.

On non-Windows machines the app runs with a **read-only Linux backend**
(`lsblk` + `/sys/class/block` + `smartctl`) so the UI can be built, run and reviewed
anywhere; there, every operation opens as a **preview** (exact commands shown,
nothing executed) and this is clearly labeled.

## Features

- **Dashboard** of every physical disk with proportional partition maps that also
  show how full each volume is.
- **Inspector**: disk and partition details (offsets, sector sizes, 4K-alignment
  warning, used/free space, mount points) and every DiskPart-style action.
- **Exact command preview**: every confirm dialog shows — and lets you copy — the
  exact DiskPart/PowerShell scripts that will run, including the verification
  steps. The engine executes that same plan.
- **Safety gates**: preview → typed `ERASE DISK` for destructive actions, explicit
  acknowledgement for the system/boot disk, a re-check right before execution
  that the disk is still the one you confirmed (numbers and letters move when
  USB devices come and go), strict parameter whitelist (no script injection),
  tamper-proof script launching when elevated, one operation at a time.
- **Health**: SMART readings on Windows (reliability counters + failure
  prediction) and Linux (`smartctl`), with a documented assessment
  (temperature, wear, bad sectors, media errors) — missing readings are never
  invented.
- **Format wizard** for USB sticks, **command palette** (`Ctrl+K`), activity log,
  TXT/CSV/JSON reports.
- **Remembers your preferences**: dark/light theme, accent colour, language
  (English/Greek for navigation, header and welcome tour) and the welcome tour.
- **`nds` command line**: read-only `list`, `show`, `report`, `health` and a
  dry-run `plan` that prints an operation's exact scripts. It never executes.

## Screenshots

Real screenshots of the running app (Linux read-only backend; taken before the
volume-usage, health and theming updates):

![Dashboard with proportional disk maps](docs/screenshots/dashboard.png)

| Inspector | Format wizard |
|---|---|
| ![Disk inspector](docs/screenshots/inspector.png) | ![Format wizard](docs/screenshots/format-wizard.png) |

| First-launch tutorial | Device health |
|---|---|
| ![Onboarding](docs/screenshots/onboarding.png) | ![Health](docs/screenshots/health.png) |

Deep-charcoal premium theme (plus a light theme), electric purple/cyan accents,
glassmorphism cards, proportional disk maps, command palette (`Ctrl+K`), custom
accent colors.

## Projects

| Project | Layer |
|---|---|
| `src/NeonDiskStudio.Core` | Models, safety policy, health assessment, settings store, privilege checks, logging, localization |
| `src/NeonDiskStudio.Storage` | Discovery + health: Windows (PS Storage + WMI + SMART) / Linux (lsblk + smartctl) |
| `src/NeonDiskStudio.Operations` | Operation planner (exact scripts) + engine (DiskPart + Storage PS, verified), builders, exporters |
| `src/NeonDiskStudio.App` | Avalonia UI: dashboard, inspector, format wizard, health, activity, settings |
| `src/NeonDiskStudio.Cli` | `nds` — read-only command line (list / show / report / health / plan) |
| `tests/NeonDiskStudio.Tests` | Console test harness (safety gates, planner, parsers, health, settings, exporters, CLI) |

## Honest scope notes

- **Tested here:** full solution build (0 warnings, 0 errors), 48 automated test
  groups with well over a hundred assertions (safety gates, parameter whitelist,
  exact operation scripts incl. the identity safety check, DiskPart output
  verifier, Windows/lsblk/smartctl parsers, health thresholds, settings
  persistence, exporters, CLI, view-model behaviour such as refusing a swapped
  disk, real process cancellation/timeouts), live Linux discovery and the
  published `nds` binary against this machine's disks, and the GUI rendered
  headlessly (Avalonia headless + Skia) in dark and light themes, including the
  confirm dialog's gating. Windows-only paths (DiskPart/PowerShell/WMI)
  are implemented against the real APIs but can only light up on Windows —
  run `scripts/publish-win.ps1` there and execute as Administrator. The test
  harness never executes a real disk operation, even when run elevated on Windows.
- **Drag-and-drop:** partition bars are visual and clickable, but drag-to-resize
  is deliberately *not* a direct-execution gesture (too easy to destroy data
  with a slip). Resize intent goes through Extend/Shrink actions with preview +
  confirmation instead.
- **SMART:** shown only when the OS reports it; missing values are labeled
  “not reported by device”, never invented. On Linux it needs `smartctl`
  (smartmontools 7.0+), usually with root.
- **ReFS:** offered as a target; if Windows or the device refuses, the real
  error text is shown instead of a fake success.
- **Greek:** navigation, header, welcome tour and the dashboard title are
  translated; the remaining pages are English.

## Quick start

```bash
./start.sh            # Linux/macOS: build and run
./start.sh --check    # build + run tests
dotnet run --project src/NeonDiskStudio.Cli -- list    # command line
```
Windows: double-click `start.bat` (right-click → Run as administrator for
real disk operations). macOS Finder: double-click `start.command`.
Full user guide: [MANUAL.md](MANUAL.md). Agent guide: [LLM.md](LLM.md).

## Prerequisites

- .NET 8 SDK (build) — Linux/macOS fine for building; Windows needed for real ops
- Windows 10/11 + PowerShell 5.1+ for the full backend
- Administrator rights for any privileged operation
- Linux health page: `smartctl` from smartmontools 7.0+ (optional)

## Build

```bash
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1   # only if libicu is missing
dotnet build NeonDiskStudio.sln -c Release
```

## Run

```bash
dotnet run --project src/NeonDiskStudio.App -c Release
dotnet run --project src/NeonDiskStudio.Cli -c Release -- help
```

Self-contained Windows executables (GUI + `nds.exe`):

```powershell
.\scripts\publish-win.ps1
```

See [BUILD.md](BUILD.md) for details and [docs/SAFETY.md](docs/SAFETY.md) for the
safety model. DiskPart equivalence (with the matching `nds plan` names) is
documented in [docs/DISKPART-MAP.md](docs/DISKPART-MAP.md).
