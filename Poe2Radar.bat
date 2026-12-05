@echo off
setlocal EnableExtensions
chcp 65001 >nul
cd /d "%~dp0"

rem Reading another process needs an elevated token. Re-launch this file as admin.
net session >nul 2>&1
if errorlevel 1 (
    echo Requesting administrator rights...
    powershell -NoProfile -Command "Start-Process -FilePath \"%~f0\" -ArgumentList \"%~1\" -Verb RunAs"
    exit /b
)

set "OUT=%~dp0Poe2Radar"
set "EXE=%OUT%\POE2Radar.Overlay.exe"

if /I "%~1"=="build" set "FORCE=1"
if /I "%~1"=="rebuild" set "FORCE=1"

if not exist "%OUT%" mkdir "%OUT%"

if defined FORCE goto :publish
if exist "%EXE%" goto :run

:publish
where dotnet >nul 2>&1
if errorlevel 1 (
    echo .NET 10 SDK was not found. Install it, then run this file again.
    echo https://dotnet.microsoft.com/download/dotnet/10.0
    pause
    exit /b 1
)

echo Building into Poe2Radar (first launch, or the "build" argument)...
dotnet publish "%~dp0src\POE2Radar.Overlay\POE2Radar.Overlay.csproj" ^
    -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:DebugType=none -p:DebugSymbols=false ^
    -o "%OUT%"
if errorlevel 1 (
    echo Build failed.
    pause
    exit /b 1
)

:run
if not exist "%EXE%" (
    echo Missing "%EXE%"
    pause
    exit /b 1
)

echo Starting POE2Radar. Start Path of Exile 2 and enter a zone first.
echo Quit with F9, the tray icon, or by closing this window.
cd /d "%OUT%"
"%EXE%"
if errorlevel 1 pause
exit /b %ERRORLEVEL%
