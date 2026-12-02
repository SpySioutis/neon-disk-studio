# NEON DISK STUDIO — Your disks. Your control. Zero command-line hassle.

A premium, Gen Z-inspired graphical alternative to DiskPart for Windows, built with
C# / .NET 8 / Avalonia UI. Every operation executes against **real Windows storage
APIs** (PowerShell Storage module, WMI `Win32_DiskDrive`, `MSStorageDriver` SMART,
DiskPart for converts/cleans). Nothing is simulated: success is only reported when
Windows confirms it.

On non-Windows machines the app runs with a **read-only Linux backend**
(`lsblk` + `/sys/block`) so the UI can be built, run and reviewed anywhere;
privileged operations are disabled there and clearly labeled.

## Screenshots

Real screenshots of the running app (Linux read-only backend):

![Dashboard with proportional disk maps](docs/screenshots/dashboard.png)

| Inspector | Format wizard |
|---|---|
| ![Disk inspector](docs/screenshots/inspector.png) | ![Format wizard](docs/screenshots/format-wizard.png) |

| First-launch tutorial | Device health |
|---|---|
| ![Onboarding](docs/screenshots/onboarding.png) | ![Health](docs/screenshots/health.png) |

Deep-charcoal premium theme, electric purple/cyan accents, glassmorphism cards,
proportional disk maps, command palette (`Ctrl+K`), dark/light mode, custom accent
colors, English + Greek localization.

## Projects

| Project | Layer |
|---|---|
| `src/NeonDiskStudio.Core` | Models, safety policy, privilege checks, logging, localization |
| `src/NeonDiskStudio.Storage` | Discovery: Windows (PS Storage + WMI + SMART) / Linux (lsblk) |
| `src/NeonDiskStudio.Operations` | Operation engine (DiskPart + Storage PS, verified), builders, exporters |
| `src/NeonDiskStudio.App` | Avalonia UI: dashboard, inspector, format wizard, health, activity, settings |
| `tests/NeonDiskStudio.Tests` | Console test harness (safety gates, parsers, exporters) |

## Honest scope notes

- **Tested here:** full solution build, 27 automated checks (safety gates,
  DiskPart output verifier, JSON parsers, exporters), live Linux discovery
  (4 real block devices found via `lsblk`), and a real GUI boot with a
  successful 4-disk scan. Windows-only paths (DiskPart/PowerShell/WMI) are
  implemented against the real APIs but can only light up on Windows —
  run `scripts/publish-win.ps1` there and execute as Administrator.
- **Drag-and-drop:** partition bars are visual and clickable, but drag-to-resize
  is deliberately *not* a direct-execution gesture (too easy to destroy data
  with a slip). Resize intent goes through Extend/Shrink actions with preview +
  confirmation instead.
- **SMART:** shown only when Windows reports it; missing values are labeled
  “not reported by device”, never invented.
- **ReFS:** offered as a target; if Windows or the device refuses, the real
  error text is shown instead of a fake success.

## Quick start

```bash
./start.sh            # Linux/macOS: build and run
./start.sh --check    # build + run tests
```
Windows: double-click `start.bat` (right-click → Run as administrator for
real disk operations). macOS Finder: double-click `start.command`.
Full user guide: [MANUAL.md](MANUAL.md). Agent guide: [LLM.md](LLM.md).

## Prerequisites

- .NET 8 SDK (build) — Linux/macOS fine for building; Windows needed for real ops
- Windows 10/11 + PowerShell 5.1+ for the full backend
- Administrator rights for any privileged operation

## Build

```bash
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1   # only if libicu is missing
dotnet build NeonDiskStudio.sln -c Release
```

## Run

```bash
dotnet run --project src/NeonDiskStudio.App -c Release
```

Self-contained Windows executable:

```powershell
dotnet publish src/NeonDiskStudio.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -o .\publish
```

See [BUILD.md](BUILD.md) for details and [docs/SAFETY.md](docs/SAFETY.md) for the
safety model. DiskPart equivalence is documented in [docs/DISKPART-MAP.md](docs/DISKPART-MAP.md).
