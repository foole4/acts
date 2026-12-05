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
echo Be loaded into a zone first. Login and character select have no player chain.
echo This does not change the overlay. It only prints whether the saved offsets still match.
echo If they moved, the live values are printed as "HIT" lines.
echo.

dotnet run --project "%~dp0src\POE2Radar.Research\POE2Radar.Research.csproj" -c Release -- --recover
echo.
echo Exit code: %ERRORLEVEL%
echo   0 and "CHAIN OK"  = saved offsets still match. The overlay failed for another reason
echo                        (usually: not inside a zone when it scanned).
echo   0 and "HIT"       = offsets moved. The hex values on those lines are the live ones.
echo   1                 = no in-game chain. Enter a zone and run this again.
echo.
pause
exit /b %ERRORLEVEL%
