# DISKPART-MAP.md — DiskPart equivalence

Every DiskPart workflow has a graphical equivalent. All Windows executions go
through the same underlying primitives (Storage module / DiskPart scripted).
The exact scripts are visible in the app (confirm dialog → **Show exact
commands**) and in a terminal with `nds plan <name> …` (dry run, never executes).
In the app every plan additionally starts with a PowerShell safety check that
the disk (and, for letter-addressed volumes, the letter) still belongs to the
device you confirmed.

| DiskPart | Neon Disk Studio | `nds plan` name |
|---|---|---|
| `list disk` | Dashboard auto-scan (`Get-Disk`, `Get-PhysicalDisk`, WMI enrich) · `nds list` | — |
| `select disk N` + `detail disk` | Click disk → Inspector (model, S/N, FW, bus, media, style, logical/physical sectors, offsets with 4K-alignment flag) · `nds show N` | — |
| `online disk` / `offline disk` | Inspector → Bring online / Take offline (`Set-Disk -IsOffline`) | `online` / `offline` |
| `attributes disk set readonly` / `clear readonly` | Set / Clear read-only (`Set-Disk -IsReadOnly`) | `set-readonly` / `clear-readonly` |
| `clean` | Clean — typed `ERASE DISK` (`DiskPart clean`, then re-query: no partitions left) | `clean` |
| `clean all` | CLEAN ALL — typed confirm, catastrophic banner (`DiskPart clean all`, then re-query) | `clean-all` |
| `convert mbr` / `convert gpt` | Convert buttons (`DiskPart convert`, then re-query of the partition style) | `convert-mbr` / `convert-gpt` |
| (initialize a new disk) | Inspector → Initialize as GPT/MBR, offered for uninitialized disks — typed confirm (`Initialize-Disk`) | `initialize` |
| `create partition primary [size=]` + `format` + `assign` | Create partition dialog (`New-Partition` + `Format-Volume`) | `create-partition` |
| `delete partition` | Delete partition — typed confirm (`Remove-Partition`) | `delete-partition` |
| (delete every partition) | — (planner/CLI only) (`Get-Partition … \| Remove-Partition`, reserved partitions kept) | `delete-all-partitions` |
| `extend` / `shrink` | Inspector → Extend (grows to `Get-PartitionSupportedSize` max) / Shrink to a typed size — typed confirm (`Resize-Partition`) | `extend` / `shrink` |
| `active` | Mark active (MBR only, `DiskPart active`, then re-query `IsActive`) | `set-active` |
| `list volume` | Partitions with letters/mount points, labels and used/free space + format wizard volume picker | — |
| `assign letter=X` / `remove letter=X` | Assign / Remove drive letter (`Set-Partition -NewDriveLetter` / `Remove-PartitionAccessPath`) | `assign-letter` / `remove-letter` |
| `format fs=ntfs quick` / `format fs=…` | Format wizard: quick vs full explicitly separated (`Format-Volume`) | `format` (`--full` for full) |
| `format … label=` (relabel only) | — (planner/CLI only) (`Set-Volume -NewFileSystemLabel`) | `label` |
| `rescan` | Rescan hardware (`DiskPart rescan`) | `rescan` |
| `list disk` health columns | Health page (SMART: temperature, power-on hours, cycles, wear, bad sectors, media errors, failure prediction + assessment — never fabricated) · `nds health N` | — |

Unsupported paths (e.g. ReFS on a device without support, shrink blocked by
unmovable files) surface the real Windows error text — plus the plan step
that failed — instead of pretending.
