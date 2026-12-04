<#
.SYNOPSIS
  Publishes self-contained Windows x64 single-file builds of Neon Disk Studio
  (GUI) and the `nds` command line into ./publish-win.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
foreach ($project in 'NeonDiskStudio.App', 'NeonDiskStudio.Cli') {
  dotnet publish "$root/src/$project/$project.csproj" `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o "$root/publish-win"
  if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $project (exit code $LASTEXITCODE)" }
}
Write-Host "Published to $root/publish-win (NeonDiskStudio.App.exe, nds.exe) - run the app as Administrator."
