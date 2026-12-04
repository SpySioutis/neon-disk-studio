# BUILD.md — building & running Neon Disk Studio

## 1. Install the .NET 8 SDK

Windows / macOS: download from https://dotnet.microsoft.com/download.

Linux without root (user-local):

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
chmod +x /tmp/dotnet-install.sh
/tmp/dotnet-install.sh --channel 8.0 --install-dir $HOME/.dotnet
export PATH="$HOME/.dotnet:$PATH"
```

If `dotnet --info` complains about missing ICU (`libicu`), either install it
with your package manager or build with invariant globalization:

```bash
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
```

## 2. Restore, build, test

```bash
cd neon-disk-studio                             # the repository root
export PATH="$HOME/.dotnet:$PATH"               # if user-local install
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1  # only if ICU missing
dotnet restore NeonDiskStudio.sln
dotnet build NeonDiskStudio.sln -c Release
dotnet run --project tests/NeonDiskStudio.Tests -c Release
```

Expected: `All tests passed (N).` — the harness runs every test group even
after a failure, lists all failures at the end and exits with code 1 if any
failed. It never executes a real disk operation (not even elevated on
Windows): the engine is only exercised with inputs it must refuse.

> First build downloads Avalonia packages from NuGet (~30 MB). Requires network.

## 3. Run the app

```bash
dotnet run --project src/NeonDiskStudio.App -c Release
```

- On **Windows**: full backend (real disks, real SMART, real operations as admin).
- On **Linux**: read-only `lsblk` backend; every action opens as a preview of
  the exact commands, with no Execute button. Health needs `smartctl`
  (smartmontools 7.0+), usually as root.
- On **macOS**: builds and starts, but there is no `lsblk`, so no disks are found.

## 4. Run the command line (`nds`)

```bash
dotnet run --project src/NeonDiskStudio.Cli -c Release -- list
dotnet run --project src/NeonDiskStudio.Cli -c Release -- report --format json --output disks.json
dotnet run --project src/NeonDiskStudio.Cli -c Release -- plan clean --disk 2
```

`nds` is read-only: it never executes an operation. See MANUAL.md §6.

## 5. Publish for Windows (run on Windows)

```powershell
.\scripts\publish-win.ps1
.\publish-win\NeonDiskStudio.App.exe
.\publish-win\nds.exe list
```

The script publishes self-contained single-file builds of the GUI and of `nds`
into `publish-win\` and stops with an error if either `dotnet publish` fails.
Right-click the app → **Run as administrator** for disk operations.

## 6. Publish Linux (demo build)

```bash
scripts/publish-linux.sh
./publish-linux/NeonDiskStudio.App
./publish-linux/nds list
```

Framework-dependent builds: the .NET 8 runtime must be installed. If it lives
in a non-standard place (e.g. `~/.dotnet`), set `DOTNET_ROOT` to that folder.

## 7. Troubleshooting

| Symptom | Fix |
|---|---|
| `Couldn't find a valid ICU package` | `export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` |
| NuGet unreachable | set `http_proxy/https_proxy` or use an internal feed |
| `You must install .NET to run this application` (published Linux build) | install the .NET 8 runtime or `export DOTNET_ROOT=$HOME/.dotnet` |
| `No devices found` on Windows | run elevated; check `Get-Disk` works in PowerShell |
| Format/ReFS fails | ReFS unsupported on the device — the error text says so; pick NTFS/exFAT |
| `start.bat` labels/`goto` misbehave after editing | keep CRLF line endings (enforced by `.gitattributes`) |
