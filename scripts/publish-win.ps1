<#
.SYNOPSIS
  Publishes a self-contained Windows x64 single-file build of Neon Disk Studio.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
dotnet publish "$root/src/NeonDiskStudio.App/NeonDiskStudio.App.csproj" `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o "$root/publish-win"
Write-Host "Published to $root/publish-win — run as Administrator."
