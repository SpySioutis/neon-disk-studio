# LLM.md — agent operating guide for this repo

Read this before modifying Neon Disk Studio. It records architecture,
hard-won build lessons, and safety invariants that must not be broken.

## 1. What this is

C# / .NET 8 / Avalonia 11 desktop app — a graphical DiskPart alternative —
plus `nds`, a read-only command line.
Real Windows storage backend (PowerShell Storage module + WMI + DiskPart);
read-only `lsblk` + `smartctl` backend on Linux so it builds/runs anywhere
(macOS builds but has no `lsblk`, so it finds no disks).

## 2. Layout

```
NeonDiskStudio.sln
src/NeonDiskStudio.Core/        Models, Safety/SafetyPolicy, Health/HealthAssessor,
                                Settings/{AppSettings,SettingsStore}, Privilege/PrivilegeChecker,
                                Logging/ActivityLog, Localization/Localizer, Formatting/Csv
src/NeonDiskStudio.Storage/     IDiskDiscoveryService, IDeviceHealthService, DiscoveryFactory,
                                Windows/{ProcessRunner,DiskPart,WindowsDiskDiscoveryService},
                                Linux/LinuxDiskDiscoveryService (lsblk + smartctl)
src/NeonDiskStudio.Operations/  OperationPlan.cs (OperationPlanner, OperationPlan, OperationStep),
                                DiskOperationEngine, OperationBuilder, DiskReportExporter
src/NeonDiskStudio.App/         Program, App.axaml(.cs), MainWindow.axaml(.cs),
                                Styles/NeonTheme.axaml, Services/{ThemeService,ThemeResources},
                                ViewModels/, Views/, Controls/, Dialogs/
src/NeonDiskStudio.Cli/         nds: Program.cs + CliApp (list/show/report/health/plan)
tests/NeonDiskStudio.Tests/     Console harness (Program.Main is async Task<int>; references Cli + App
                                for MainViewModel tests — no window is created)
docs/  scripts/  MANUAL.md  BUILD.md  start.{sh,bat,command}  .gitattributes
```

**Dependency direction (do not invert):**
`Core` ← `Storage` ← `Operations`; `App` and `Cli` → all three.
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
dotnet run --project src/NeonDiskStudio.Cli -c Release -- list
```

- `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` is required on images without ICU.
- First build needs network (Avalonia NuGet packages).
- Full check: `./start.sh --check`. GUI: `./start.sh` (needs a display).
- Solution builds with **0 warnings, 0 errors**. Keep it that way (the old
  `CA1416`/`SaveFileDialog` warnings are gone: `Environment.IsPrivilegedProcess`
  and `StorageProvider` replaced them).
- The test harness keeps running after a failure and lists every failure; it
  exits 1 if any failed.
- **No display?** The GUI can still be verified: a scratch project referencing
  `NeonDiskStudio.App` + `Avalonia.Headless` + `Avalonia.Skia` (same version as
  Avalonia), `AppBuilder.Configure<App>().UseSkia().UseHeadless(new() {
  UseHeadlessDrawing = false }).WithInterFont().SetupWithoutStarting()`, set an
  `AvaloniaSynchronizationContext`, construct `MainViewModel(log, store,
  discovery)` + `MainWindow`, pump `Dispatcher.UIThread.RunJobs()`, and save
  `window.CaptureRenderedFrame()` as PNG. Inject a fake `IDiskDiscoveryService`
  and a temp `SettingsStore` so nothing touches the user's profile. Don't add
  this harness to the repo or to README screenshots (sample data ≠ real data).

## 4. Safety invariants (load-bearing — never relax)

1. **Never simulate success.** `DiskOperationEngine.ExecuteAsync` reports
   success only when **every** step of the operation's plan succeeded.
2. **One plan, previewed and executed.** `OperationPlanner.TryBuild` is the only
   place that builds scripts. The confirm dialog (`vm.RenderPlan`) and
   `nds plan` show `plan.Render()`; the engine executes the same steps. Never
   construct a script anywhere else, and never let the preview and the
   executed script diverge.
3. Destructive kinds (`Clean/CleanAll/Format/Delete*/Convert*/Shrink/InitializeDisk`) require
   typed confirmation → UI demands `ERASE DISK`. `RequiresTypedConfirmation`
   is *derived* from `Classify` (`IsDestructive`); classify a new kind, don't
   add a separate list.
4. `SafetyPolicy.ValidateTarget` rejects null targets and blocks
   `IsSystem/IsBoot` disks unless acknowledged. `MainViewModel` calls it (via
   `Check`) in `Preview` and again in `ExecuteAsync` with the acknowledgement
   the dialog really returned (`ConfirmResult.SystemDiskAcknowledged` — never a
   hard-coded `true`). No destructive flow may invent or default a target
   (never assume Disk 0 — Windows discovery drops a disk record without a
   `Number` instead of defaulting it).
4a. **Target identity.** Disk numbers/letters move on hot-plug. `Preview` records
   the disk's identity (`SafetyPolicy.RecordTargetIdentity`: exact size +
   `UniqueId`) in the operation; the dialog shows `vm.TargetFor(op)` (the
   recorded disk or nothing), `ExecuteAsync` refuses when
   `TargetIdentityMatches` fails, and `OperationPlanner` prepends a PowerShell
   identity check (+ "letter still on disk N") as step 1. Never resolve a
   target by number alone; restore selections by `PhysicalDisk.IdentityKey`.
5. SMART/health: missing data stays null and renders as “not reported” —
   never fabricate readings to fill a UI. Status only via `HealthAssessor`
   (thresholds documented in docs/SAFETY.md §12); a reading of 0 °C means
   “not reported”.
6. Off-Windows, the engine must refuse privileged ops (`IsWindows` gate).
   Linux backend sets `SupportsPrivilegedOperations == false`; then
   `vm.CanExecuteOperations` is false and the confirm dialog is preview-only
   (no Execute button).
7. **Script injection gate.** Every value interpolated into a PowerShell or
   DiskPart script must pass `SafetyPolicy.ValidateParameters` (strict
   whitelists, no trimming) — `TryBuild` calls it first, on every OS. Free
   text (labels) only via `OperationPlanner.PsQuote`, which also doubles
   typographic quotes `‘ ’ ‚ ‛` (PowerShell treats them as `'`).
8. **Post-conditions throw.** PowerShell steps start with
   `OperationPlanner.PowerShellPreamble` (`$ErrorActionPreference = 'Stop'`,
   no progress records, UTF-8 output) and end with a re-query (after
   `Update-HostStorageCache`) that `throw`s on mismatch, so the exit code is
   authoritative.
8a. **Launching (the app runs elevated).** PowerShell only via
   `ProcessRunner.RunPowerShellAsync` (`-EncodedCommand`, absolute
   `FindPowerShell()` path) — never a temp `.ps1`, never a bare
   `powershell`/`pwsh` name. DiskPart scripts only via `DiskPart.RunScriptAsync`
   (elevated: private ACL'd folder under `%SystemRoot%\Temp`).
8b. **Deadlines.** Steps whose work runs inside Windows' storage service (clean
   all, format, create, extend, shrink) use `OperationPlanner.NoTimeLimit`:
   killing the script does not stop that work. A timed-out step is reported as
   "outcome UNKNOWN", never as a plain failure.
9. **DiskPart is localized.** English success words appear only on English
   Windows. A DiskPart step that changes state uses `StepCheck.DiskPartNoErrors`
   (exit 0 + no error marker) and MUST be followed by a PowerShell
   verification step; `DiskPartOutput` (English success word required) is only
   for steps without such a follow-up. DiskPart output is decoded with the OEM
   code page (`DiskPart.OutputEncoding`).
10. **The test harness must never execute a real operation on Windows** — it
    only exercises the engine with an invalid target (refused by validation)
    and, off-Windows, the platform refusal. View-model execution tests run
    only off Windows, on disk numbers 97/98, and must be refused before the
    engine.
11. **`nds` is read-only.** Never add a CLI command that executes an operation;
    the GUI's preview + typed confirmation is the only path that changes a disk.

## 5. Avalonia 11 pitfalls already hit (don't reintroduce)

- `FluentTheme` has **no** `Mode` property → set
  `RequestedThemeVariant` on `<Application>` and use bare `<FluentTheme/>`.
  Runtime theme/accent changes go through `ThemeService.Apply(settings)`.
- **Theme colours:** every surface colour is a token in `App.axaml`
  `ThemeDictionaries` (Dark + Light) and must be consumed with
  `{DynamicResource …}` in XAML or `control.Themed(Property, "Key")` in
  code-behind. A hard-coded surface colour or a `StaticResource` breaks Light
  mode (theme-coloured text on a fixed dark surface) — this was the original
  bug. Only accent colours and the partition data palette are fixed.
- **Accent:** `ThemeService.ApplyAccent` writes `AccentBrush`/`AccentColor` and
  Fluent's `SystemAccentColor*` into `Application.Resources`; styles must use
  `{DynamicResource AccentBrush}`.
- **Button hover/pressed** in Fluent is painted on
  `/template/ ContentPresenter#PART_ContentPresenter`; a style on
  `Button.x:pointerover` itself is overridden by Fluent.
- The dashboard `DiskList` hides Fluent's selection block and shows selection
  as an accent border on the card (styles in `DashboardView.axaml`).
- No `Control.ToolTip` property → use `ToolTip.SetTip(control, text)`.
- No bare `Find<T>()` → use `this.FindControl<T>(name)!`.
- XAML `x:Name` generates fields: never name an element the same as a member
  (e.g. a `Border x:Name="Toast"` collides with a `Toast()` method).
- File dialogs: use `TopLevel.StorageProvider` (`SaveFilePickerAsync`); the
  only export path is `MainWindow.ExportReportAsync` (palette + Settings call
  `vm.RequestExport(format)`).
- App.csproj must NOT set `AvaloniaUseCompiledBindingsByDefault`; plain
  `{Binding}` is used throughout.
- `DiskCard.Disk` is a `StyledProperty` rebuilt in code-behind `Render()`;
  `InspectorView` maps list rows to partitions via `ListBox.Tag`, not
  `SelectedItem` (rows are display strings).
- `MainViewModel.Disks` is one `ObservableCollection` refilled on every scan;
  its *property* never changes. Views that depend on the disk list must
  subscribe to `Disks.CollectionChanged`, not `PropertyChanged("Disks")`.
  `Disks.Clear()` resets the dashboard selection, so `RefreshAsync` restores
  `SelectedDisk` by disk number afterwards.
- Subscribe event handlers once (in `Bind`, guarded against re-binding), never
  inside a re-run `Fill()`/`Render()`.
- Health: `vm.LoadHealthAsync` de-duplicates concurrent loads per disk (but
  never caches a load that completed synchronously — its `finally` already
  ran) and raises `HealthLoaded`; views re-render from that event (no fake
  `PropertyChanged(SelectedDisk)`). HealthView reads SMART only while it is on
  screen. `SmartData.ReadFailed` = the query could not run (≠ device reports
  nothing); `nds health` exits 1 for it.
- A `ListBox` inside a vertical `StackPanel` gets infinite height and never
  scrolls — use a `Grid` row with `*` (ActivityView).
- Swapping a `ListBox.ItemsSource` clears its selection and fires
  `SelectionChanged`; DashboardView guards with a `syncing` flag so a search
  keystroke does not deselect the disk.
- `vm.RefreshAsync` while a scan runs queues one more scan (never dropped);
  `RescanHardwareAsync` is refused while an operation executes.
- Async-void click handlers (clipboard etc.) must catch everything.
- Settings: change them only via `vm.UpdateSettings(s => …)` (clone →
  normalize → save → `SettingsChanged`). `App` applies theme/accent from
  `SettingsChanged`. A corrupt/unwritable settings file must never crash
  startup (`SettingsStore` returns defaults / `false` + `LastError`).
- Windows discovery: `Get-Partition` has no filesystem/label/free space; they
  come from joining `Get-Volume` rows by `AccessPaths` (volume path) or drive
  letter. `Get-Disk` has no media type → `Get-PhysicalDisk` (`DeviceId` ==
  disk number). Letterless partitions serialize `DriveLetter` as
  `"\u0000"`/`0` → normalize to `null`. Style/bus/media/operational status
  may arrive as names or numeric codes. Volume `Size` 0 = not reported.
- Windows PowerShell 5.1 writes redirected output in the OEM code page:
  every script sets `[Console]::OutputEncoding` to UTF-8 first.
- Reliability counters: `Get-PhysicalDisk | Where DeviceId -eq N |
  Get-StorageReliabilityCounter` (fallback `Get-Disk -Number N | …`); there is
  no `-DiskNumber`. Failure prediction is filtered by the drive's
  `PNPDeviceID` prefix so one failing disk doesn't flag the others.
- `Resize-Partition` always needs `-Size`; “extend to max” uses
  `(Get-PartitionSupportedSize …).SizeMax`. `Remove-PartitionAccessPath` needs
  `-AccessPath 'X:\'`.
- Linux `lsblk -J -b -O`: booleans are real JSON booleans in util-linux ≥ 2.33
  (`"0"/"1"` before); `start` is in 512-byte units; `mountpoints` is an array
  (may contain `null`); usage (`fssize`/`fsavail`) can sit on a child (LUKS →
  ext4). Whole-disk filesystems/LVM appear as one pseudo-partition `Number 0`
  (partition actions refuse number 0). `smartctl` lives in `/usr/sbin`, often
  not on a user's PATH — use `ProcessRunner.FindExecutable`. Its exit status is
  a bit mask: only bits 0–1 mean “could not read”.
- Windows SMART: `MSFT_StorageReliabilityCounter` has no power-cycle counter;
  query errors (`-ErrorVariable`) are returned as `Errors` so access-denied is
  not reported as "device has no SMART". Discovery uses `Get-Disk -ErrorAction
  Stop`, silences warnings/progress (they go to stdout) and parses from the
  first `{` (`JsonPayload`).
- smartctl exit bit 3 (DISK FAILING) / bit 4 and attributes with
  `when_failed: "now"` are failure verdicts (`FailingAttributes` → Critical)
  even when `smart_status` is missing (USB bridges).
- Elevation goes through `MainViewModel.RestartAsAdministrator()` (catches
  UAC cancel / non-Windows, closes this instance on success) — never call
  `RelaunchElevated` from a click handler directly.
- `MainWindow` owns page-switching, palette open/close, confirm-dialog flow
  (`RequestConfirm → ConfirmDialog(op, disk, vm.RenderPlan(op),
  vm.CanExecuteOperations) → ExecuteAsync/Discard`), toasts, export and the
  pending-queue banner. Keep dialog ownership there.

## 6. Adding a new disk operation (checklist)

1. Add `OperationKind` + classify severity in `SafetyPolicy` (destructive ⇒
   typed confirmation automatically) + consequences text in `DescribeConsequences`
   + any new parameters/required fields in `ValidateParameters`.
2. Add its case to `OperationPlanner.TryBuild`: PowerShell steps via `Ps(...)`
   (preamble added for you) ending in a re-query that `throw`s; DiskPart steps
   via `DiskPart(...)` followed by a PowerShell verification step. Quote free
   text with `PsQuote`. Pick a deadline (`NoTimeLimit` if the work runs in the
   storage service). If the operation addresses a volume by letter, check the
   identity step in `IdentityCheck` covers it. The engine needs no change.
3. Add an `OperationBuilder` factory (preview text, parameters) and, if useful,
   a `nds plan` name in `CliApp.PlanOperations`.
4. Wire UI (Inspector/wizard/palette) → `vm.Preview(op)`; never call the
   engine directly from a click handler.
5. Add tests: safety classification, the exact plan (steps, check kinds,
   quoting), refusal of bad parameters, parser/exporter coverage, CLI plan.
   The planner test fails until every `OperationKind` has a sample. Run the
   full suite.

## 7. Verification bar (before claiming done)

`dotnet build` 0 warnings / 0 errors + tests all PASS + (if UI touched) app
boots and scans without exceptions — on a machine without a display, render it
headlessly (§3). Windows-only paths can't execute on Linux — say so explicitly
instead of claiming they were tested.
