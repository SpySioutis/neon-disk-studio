# LLM.md — agent operating guide for this repo

Read this before modifying Neon Disk Studio. It records architecture,
hard-won build lessons, and safety invariants that must not be broken.

## 1. What this is

C# / .NET 8 / Avalonia 11 desktop app — a graphical DiskPart alternative.
Real Windows storage backend (PowerShell Storage module + WMI + DiskPart);
read-only `lsblk` backend on Linux/macOS so it builds/runs anywhere.

## 2. Layout

```
NeonDiskStudio.sln
src/NeonDiskStudio.Core/        Models, SafetyPolicy, PrivilegeChecker, ActivityLog, Localizer
src/NeonDiskStudio.Storage/     IDiskDiscoveryService, DiscoveryFactory,
                                Windows/{ProcessRunner,DiskPart,WindowsDiskDiscoveryService},
                                Linux/LinuxDiskDiscoveryService
src/NeonDiskStudio.Operations/  DiskOperationEngine, OperationBuilder, DiskReportExporter
src/NeonDiskStudio.App/         Program, App.axaml(.cs), MainWindow.axaml(.cs),
                                Styles/NeonTheme.axaml, ViewModels/, Views/, Controls/, Dialogs/
tests/NeonDiskStudio.Tests/     Console harness, Program.Main is async Task<int>
docs/  scripts/  MANUAL.md  BUILD.md  start.{sh,bat,command}
```

**Dependency direction (do not invert):**
`Core` ← `Storage` ← `Operations`; `App` → all three.
`Storage` must NEVER reference `Operations` (diskpart runner lives in
`Storage.Windows.DiskPart`; the engine delegates to it).
`Core` must stay UI-free and (except runtime-guarded P/Invoke-style .NET APIs)
platform-neutral.

## 3. Build / test / run

```bash
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
dotnet build NeonDiskStudio.sln -c Release
dotnet run --project tests/NeonDiskStudio.Tests -c Release
```

- `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` is required on images without ICU.
- First build needs network (Avalonia NuGet packages).
- Full check: `./start.sh --check`. GUI: `./start.sh` (needs a display).
- Solution builds with **0 errors**; a few `CA1416` + `SaveFileDialog`-obsolete
  warnings are known and accepted (Windows-only APIs behind runtime guards).

## 4. Safety invariants (load-bearing — never relax)

1. **Never simulate success.** `DiskOperationEngine.ExecuteAsync` reports
   success only after exit code 0 + output scan + state re-query.
2. `DiskPartSucceeded`: exit≠0 → fail; any fatal marker
   (`failed|access is denied|invalid|not valid|cannot|...`) → fail even if a
   success word is present; else require `succeed`/`success` (or the explicit
   `mustContain` marker, e.g. `active` → `"marked"`).
3. Destructive kinds (`Clean/CleanAll/Format/Delete*/Convert*`) require
   `SafetyPolicy.RequiresTypedConfirmation == true` → UI demands `ERASE DISK`.
4. `SafetyPolicy.ValidateTarget` rejects null targets and blocks
   `IsSystem/IsBoot` disks from ordinary flows. No destructive flow may invent
   or default a target (never assume Disk 0).
5. SMART/health: missing data stays null and renders as “not reported” —
   never fabricate readings to fill a UI.
6. Off-Windows, the engine must refuse privileged ops (`IsWindows` gate).
   Linux backend sets `SupportsPrivilegedOperations == false`.

## 5. Avalonia 11 pitfalls already hit (don't reintroduce)

- `FluentTheme` has **no** `Mode` property → set
  `RequestedThemeVariant="Dark"` on `<Application>` and use bare `<FluentTheme/>`.
- No `Control.ToolTip` property → use `ToolTip.SetTip(control, text)`.
- No bare `Find<T>()` → use `this.FindControl<T>(name)!`.
- XAML `x:Name` generates fields: never name an element the same as a member
  (e.g. a `Border x:Name="Toast"` collides with a `Toast()` method).
- `SaveFileDialog`/`FileDialogFilter` are obsolete (warnings OK); for new code
  prefer `TopLevel.StorageProvider`.
- App.csproj must NOT set `AvaloniaUseCompiledBindingsByDefault`; plain
  `{Binding}` is used throughout.
- `DiskCard.Disk` is a `StyledProperty` rebuilt in code-behind `Render()`;
  `InspectorView` maps list rows to partitions via `ListBox.Tag`, not
  `SelectedItem` (rows are display strings).
- `MainWindow` owns page-switching, palette open/close, confirm-dialog flow
  (`RequestConfirm → ConfirmDialog → ExecuteAsync/Discard`), toasts, and the
  pending-queue banner. Keep dialog ownership there.

## 6. Adding a new disk operation (checklist)

1. Add `OperationKind` + classify severity in `SafetyPolicy` (destructive ⇒
   typed confirmation) + consequences text in `DescribeConsequences`.
2. Implement in `DiskOperationEngine` via `RunStoragePowerShellAsync` or
   `RunDiskPartAsync`; verify (exit code, output scan, re-query) before `Ok()`.
3. Add an `OperationBuilder` factory (preview text, parameters).
4. Wire UI (Inspector/wizard/palette) → `vm.Preview(op)`; never call the
   engine directly from a click handler.
5. Add tests: safety classification, success/failure output samples,
   parser/exporter coverage. Run full suite.

## 7. Verification bar (before claiming done)

`dotnet build` 0 errors + tests all PASS + (if UI touched) app boots and
scans without exceptions. Windows-only paths can't execute on Linux — say so
explicitly instead of claiming they were tested.
