#!/usr/bin/env bash
#
# NEON DISK STUDIO — launcher for Linux and macOS.
#
# Usage:
#   ./start.sh                 Build (if needed) and run the app
#   ./start.sh --build-only    Build only, do not launch the GUI
#   ./start.sh --check         Verify SDK + build + tests, do not launch
#
set -euo pipefail
cd "$(dirname "$0")"

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1

if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
  export PATH="$HOME/.dotnet:$PATH"
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "==> .NET SDK not found. Installing .NET 8 SDK user-locally (~/.dotnet)..."
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/nds-dotnet-install.sh
  chmod +x /tmp/nds-dotnet-install.sh
  /tmp/nds-dotnet-install.sh --channel 8.0 --install-dir "$HOME/.dotnet"
  export PATH="$HOME/.dotnet:$PATH"
fi

# Some minimal Linux images lack ICU; fall back to invariant globalization.
if ! dotnet --info >/dev/null 2>&1; then
  echo "==> dotnet needs ICU which is missing; enabling invariant mode."
  export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
  dotnet --info >/dev/null 2>&1 || {
    echo "ERROR: dotnet still fails. See BUILD.md." >&2
    exit 1
  }
fi

MODE="run"
for arg in "$@"; do
  case "$arg" in
    --build-only) MODE="build" ;;
    --check) MODE="check" ;;
  esac
done

echo "==> Building Neon Disk Studio (Release)..."
dotnet build NeonDiskStudio.sln -c Release

if [ "$MODE" = "build" ]; then
  echo "Build OK."
  exit 0
fi

if [ "$MODE" = "check" ]; then
  echo "==> Running tests..."
  dotnet run --project tests/NeonDiskStudio.Tests -c Release --no-build
  exit 0
fi

if [ "$(uname -s)" != "Darwin" ] && [ -z "${DISPLAY:-}" ] && [ -z "${WAYLAND_DISPLAY:-}" ]; then
  echo "WARNING: no display detected (DISPLAY and WAYLAND_DISPLAY are unset)."
  echo "The GUI needs a desktop session. Continuing anyway..."
fi

echo "==> Starting NEON DISK STUDIO..."
exec dotnet run --project src/NeonDiskStudio.App -c Release --no-build -- "$@"
