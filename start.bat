@echo off
REM ============================================================
REM  NEON DISK STUDIO - launcher for Windows
REM  Builds (if needed) and runs the app.
REM  For real disk operations, right-click this file and choose
REM  "Run as administrator".
REM ============================================================
setlocal
cd /d %~dp0

set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1

where dotnet >nul 2>nul
if %errorlevel% neq 0 (
  echo ERROR: .NET SDK not found on PATH.
  echo Install the .NET 8 SDK from https://dotnet.microsoft.com/download
  echo then run this file again.
  pause
  exit /b 1
)

REM --- privilege notice (informational only; the app also shows it) ---
net session >nul 2>nul
if %errorlevel% neq 0 (
  echo.
  echo WARNING: not running as Administrator.
  echo Browsing works, but disk operations will fail until you
  echo right-click start.bat ^> "Run as administrator".
  echo.
) else (
  echo Running elevated: full disk operations unlocked.
)

if "%1"=="--build-only" (
  dotnet build NeonDiskStudio.sln -c Release
  pause
  exit /b %errorlevel%
)

if "%1"=="--check" (
  dotnet build NeonDiskStudio.sln -c Release
  if %errorlevel% neq 0 pause & exit /b %errorlevel%
  dotnet run --project tests\NeonDiskStudio.Tests -c Release --no-build
  pause
  exit /b %errorlevel%
)

echo Starting NEON DISK STUDIO...
dotnet run --project src\NeonDiskStudio.App -c Release --no-build
pause
