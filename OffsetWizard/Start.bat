@echo off
setlocal EnableExtensions
chcp 65001 >nul
cd /d "%~dp0\.."

net session >nul 2>&1
if errorlevel 1 (
    echo Requesting administrator rights...
    powershell -NoProfile -Command "Start-Process -FilePath \"%~f0\" -Verb RunAs"
    exit /b
)

where dotnet >nul 2>&1
if errorlevel 1 (
    echo .NET 10 SDK was not found.
    echo https://dotnet.microsoft.com/download/dotnet/10.0
    pause
    exit /b 1
)

echo A window will open on top of the game.
echo It tells you what to open. Progress is saved in OffsetWizard\progress.json.
echo.

dotnet run --project "%~dp0..\src\POE2Radar.Research\POE2Radar.Research.csproj" -c Release -- --offset-wizard --offsets-file "%~dp0..\src\POE2Radar.Core\Game\Poe2Offsets.cs" --progress-file "%~dp0progress.json"
echo.
pause
exit /b %ERRORLEVEL%
