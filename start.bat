@echo off
REM ============================================================
REM  NEON DISK STUDIO - launcher for Windows
REM  Builds and runs the app.
REM  For real disk operations, right-click this file and choose
REM  "Run as administrator".
REM
REM  start.bat               build + run the app
REM  start.bat --build-only  build only
REM  start.bat --check       build + run the test suite
REM ============================================================
REM  Note: %ERRORLEVEL% is read outside parenthesised blocks only;
REM  inside a block cmd expands it before the block runs (stale value).
setlocal
cd /d "%~dp0"

set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
set "RC=0"

where dotnet >nul 2>nul
if errorlevel 1 goto :nodotnet

REM --- privilege notice (informational only; the app also shows it) ---
net session >nul 2>nul
if errorlevel 1 (
  echo.
  echo WARNING: not running as Administrator.
  echo Browsing works, but disk operations will fail until you
  echo right-click start.bat ^> "Run as administrator".
  echo.
) else (
  echo Running elevated: full disk operations unlocked.
)

if /i "%~1"=="--build-only" goto :build_only
if /i "%~1"=="--check" goto :check

echo Building NEON DISK STUDIO (Release)...
dotnet build NeonDiskStudio.sln -c Release
if errorlevel 1 goto :failed
echo Starting NEON DISK STUDIO...
dotnet run --project src\NeonDiskStudio.App -c Release --no-build
set "RC=%ERRORLEVEL%"
goto :end

:build_only
dotnet build NeonDiskStudio.sln -c Release
set "RC=%ERRORLEVEL%"
goto :end

:check
dotnet build NeonDiskStudio.sln -c Release
if errorlevel 1 goto :failed
dotnet run --project tests\NeonDiskStudio.Tests -c Release --no-build
set "RC=%ERRORLEVEL%"
goto :end

:nodotnet
echo ERROR: .NET SDK not found on PATH.
echo Install the .NET 8 SDK from https://dotnet.microsoft.com/download
echo then run this file again.
set "RC=1"
goto :end

:failed
set "RC=%ERRORLEVEL%"
echo.
echo Build failed (exit code %RC%). See the messages above and BUILD.md.

:end
pause
exit /b %RC%
