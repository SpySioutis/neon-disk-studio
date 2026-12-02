#!/usr/bin/env bash
# Publishes a framework-dependent Linux x64 build (demo/read-only backend).
set -euo pipefail
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if [ -d "$HOME/.dotnet" ]; then export PATH="$HOME/.dotnet:$PATH"; fi
if ! dotnet --info >/dev/null 2>&1; then export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1; fi
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
dotnet publish "$ROOT/src/NeonDiskStudio.App" -c Release -o "$ROOT/publish-linux"
echo "Published to $ROOT/publish-linux"
