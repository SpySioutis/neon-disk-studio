# DISKPART-MAP.md — DiskPart equivalence

Every DiskPart workflow has a graphical equivalent. All Windows executions go
through the same underlying primitives (Storage module / DiskPart scripted).

| DiskPart | Neon Disk Studio |
|---|---|
| `list disk` | Dashboard auto-scan (`Get-Disk`, WMI enrich) |
| `select disk N` + `detail disk` | Click disk → Inspector (model, S/N, FW, bus, style, sectors, alignment via offset display) |
| `online disk` / `offline disk` | Inspector → Bring online / Take offline (`Set-Disk -IsOffline`) |
| `attributes disk set readonly` / `clear readonly` | Set / Clear read-only (`Set-Disk -IsReadOnly`) |
| `clean` | Clean — typed `ERASE DISK` (`DiskPart clean`) |
| `clean all` | CLEAN ALL — typed confirm, catastrophic banner (`DiskPart clean all`) |
| `convert mbr` / `convert gpt` | Convert buttons (`DiskPart convert`) |
| `create partition primary [size=]` | Create partition dialog (`New-Partition` + `Format-Volume`) |
| `delete partition` | Delete partition — typed confirm (`Remove-Partition`) |
| `extend` / `shrink` | Engine `Resize-Partition` paths (extend/shrink) |
| `active` | Mark active (MBR only, `DiskPart active`) |
| `list volume` | Partitions with letters + format wizard volume picker |
| `assign letter=X` / `remove letter=X` | Assign / Remove drive letter |
| `format fs=ntfs quick` / `format fs=…` | Format wizard: quick vs full explicitly separated |
| `rescan` | Rescan hardware (`DiskPart rescan`) |
| `list disk` health columns | Health page (SMART: temp, POH, cycles, wear — never fabricated) |

Unsupported paths (e.g. ReFS on a device without support, shrink blocked by
unmovable files) surface the real Windows error text instead of pretending.
