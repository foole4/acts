@echo off
setlocal EnableExtensions
chcp 65001 >nul
cd /d "%~dp0"

rem Reading another process needs an elevated token. Re-launch this file as admin.
net session >nul 2>&1
if errorlevel 1 (
    echo Requesting administrator rights...
    powershell -NoProfile -Command "Start-Process -FilePath \"%~f0\" -Verb RunAs"
    exit /b
)

where dotnet >nul 2>&1
if errorlevel 1 (
    echo .NET 10 SDK was not found. Install it, then run this file again.
    echo https://dotnet.microsoft.com/download/dotnet/10.0
    pause
    exit /b 1
)

echo.
echo Be loaded into a zone first.
echo Fields that can be proven from that scan are written into Poe2Offsets.cs.
echo Inventory, atlas, map UI and life pools are left as they are.
echo.

dotnet run --project "%~dp0src\POE2Radar.Research\POE2Radar.Research.csproj" -c Release -- --sync-offsets --offsets-file "%~dp0src\POE2Radar.Core\Game\Poe2Offsets.cs"
set "EC=%ERRORLEVEL%"

if "%EC%"=="1" (
    echo.
    echo Sync failed. Nothing was rebuilt.
    pause
    exit /b 1
)

if "%EC%"=="0" (
    echo.
    echo Rebuilding Poe2Radar with the new offsets...
    dotnet publish "%~dp0src\POE2Radar.Overlay\POE2Radar.Overlay.csproj" ^
        -c Release -r win-x64 --self-contained true ^
        -p:PublishSingleFile=true ^
        -p:IncludeNativeLibrariesForSelfExtract=true ^
        -p:DebugType=none -p:DebugSymbols=false ^
        -o "%~dp0Poe2Radar"
    if errorlevel 1 (
        echo Build failed. Offsets were written, but the exe was not updated.
        pause
        exit /b 1
    )
    echo.
    echo Done. Start Poe2Radar.bat while you are in a zone.
) else (
    echo.
    echo Saved offsets already match this client. Poe2Radar.bat will start the current build.
)

echo.
pause
exit /b 0
