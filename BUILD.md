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
cd NeonDiskStudio
export PATH="$HOME/.dotnet:$PATH"          # if user-local install
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1  # only if ICU missing
dotnet restore NeonDiskStudio.sln
dotnet build NeonDiskStudio.sln -c Release
dotnet run --project tests/NeonDiskStudio.Tests -c Release
```

Expected: `All tests passed.`

> First build downloads Avalonia packages from NuGet (~30 MB). Requires network.

## 3. Run the app

```bash
dotnet run --project src/NeonDiskStudio.App -c Release
```

- On **Windows**: full backend (real disks, real SMART, real operations as admin).
- On **Linux/macOS**: read-only `lsblk` backend; privileged buttons explain they
  need Windows and are disabled.

## 4. Publish a Windows .exe (run on Windows)

```powershell
dotnet publish src/NeonDiskStudio.App -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -o .\publish
.\publish\NeonDiskStudio.App.exe
```

Right-click → **Run as administrator** for disk operations.

## 5. Publish Linux (demo build)

```bash
dotnet publish src/NeonDiskStudio.App -c Release -r linux-x64 --self-contained false -o ./publish-linux
./publish-linux/NeonDiskStudio.App
```

## 6. Troubleshooting

| Symptom | Fix |
|---|---|
| `Couldn't find a valid ICU package` | `export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` |
| NuGet unreachable | set `http_proxy/https_proxy` or use an internal feed |
| `No devices found` on Windows | run elevated; check `Get-Disk` works in PowerShell |
| Format/ReFS fails | ReFS unsupported on the device — the error text says so; pick NTFS/exFAT |
