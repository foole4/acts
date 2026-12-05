@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul

set "RADAR_LAUNCHER=%~f0"
set "RADAR_ROOT=%~dp0"
set "RADAR_OUT=%RADAR_ROOT%Poe2Radar"
set "RADAR_EXE=%RADAR_OUT%\POE2Radar.Overlay.exe"
set "RADAR_PROJECT=%RADAR_ROOT%src\POE2Radar.Overlay\POE2Radar.Overlay.csproj"
set "RADAR_BUILD_LOG=%RADAR_OUT%\build.log"
set "RADAR_STARTUP_LOG=%RADAR_OUT%\startup.log"
set "RADAR_PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
set "RADAR_MODE=run"
if /I "%~1"=="build" set "RADAR_MODE=build"
if /I "%~1"=="rebuild" set "RADAR_MODE=build"

if not exist "%RADAR_PS%" (
    echo [ERROR] Windows PowerShell was not found: "%RADAR_PS%"
    set "RADAR_EXIT=1"
    goto :finish
)

"%RADAR_PS%" -NoProfile -Command "if ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { exit 0 }; exit 5"
if "%ERRORLEVEL%"=="5" goto :elevate
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] Could not check administrator rights.
    set "RADAR_EXIT=1"
    goto :finish
)

call :main
set "RADAR_EXIT=%ERRORLEVEL%"
goto :finish

:elevate
if /I "%~2"=="elevated" (
    echo [ERROR] Administrator rights are still unavailable. Run this file as administrator.
    set "RADAR_EXIT=5"
    goto :finish
)
echo [UAC] Waiting for administrator approval...
"%RADAR_PS%" -NoProfile -Command "try { $argsForCmd = '/d /k ' + [char]34 + [char]34 + $env:RADAR_LAUNCHER + [char]34 + ' ' + $env:RADAR_MODE + ' elevated' + [char]34; Start-Process -FilePath $env:ComSpec -ArgumentList $argsForCmd -Verb RunAs -ErrorAction Stop; exit 0 } catch { Write-Host $_ -ForegroundColor Red; exit 5 }"
if not errorlevel 1 exit /b 0
echo [ERROR] Could not open the administrator console.
set "RADAR_EXIT=5"
goto :finish

:main
cd /d "%RADAR_ROOT%" || exit /b 1
if not exist "%RADAR_OUT%\" mkdir "%RADAR_OUT%"
if not exist "%RADAR_OUT%\" (
    echo [ERROR] Could not create "%RADAR_OUT%".
    exit /b 1
)
if /I "%RADAR_MODE%"=="build" goto :publish
if exist "%RADAR_EXE%" goto :run

:publish
if not exist "%RADAR_PROJECT%" (
    echo [ERROR] Project file is missing: "%RADAR_PROJECT%"
    echo Place this batch file next to the src folder in the extracted repository.
    exit /b 1
)
where dotnet.exe >nul 2>&1
if errorlevel 1 (
    echo [ERROR] dotnet.exe was not found. Install the .NET 10 SDK.
    echo https://dotnet.microsoft.com/download/dotnet/10.0
    exit /b 1
)
echo [BUILD] Publishing Windows x64...
echo [BUILD] Log: "%RADAR_BUILD_LOG%"
"%RADAR_PS%" -NoProfile -Command "$ErrorActionPreference = 'Continue'; & dotnet.exe publish $env:RADAR_PROJECT -c Release -r win-x64 --self-contained true '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:DebugType=none' '-p:DebugSymbols=false' -o $env:RADAR_OUT 2>&1 | ForEach-Object { $_.ToString() } | Tee-Object -FilePath $env:RADAR_BUILD_LOG -ErrorAction Stop; if ($null -eq $LASTEXITCODE) { exit 1 }; exit $LASTEXITCODE"
set "RADAR_BUILD_EXIT=%ERRORLEVEL%"
if not "%RADAR_BUILD_EXIT%"=="0" (
    echo [ERROR] dotnet publish returned %RADAR_BUILD_EXIT%.
    exit /b %RADAR_BUILD_EXIT%
)

:run
if not exist "%RADAR_EXE%" (
    echo [ERROR] Executable is missing: "%RADAR_EXE%"
    exit /b 1
)
cd /d "%RADAR_OUT%" || exit /b 1
echo [RUN] "%RADAR_EXE%"
echo [RUN] Log: "%RADAR_STARTUP_LOG%"
echo [RUN] Start Path of Exile 2 and enter a zone before starting the radar.
"%RADAR_PS%" -NoProfile -Command "$ErrorActionPreference = 'Continue'; & $env:RADAR_EXE 2>&1 | ForEach-Object { $_.ToString() } | Tee-Object -FilePath $env:RADAR_STARTUP_LOG -ErrorAction Stop; if ($null -eq $LASTEXITCODE) { exit 1 }; exit $LASTEXITCODE"
exit /b %ERRORLEVEL%

:finish
echo.
echo [EXIT] Code: %RADAR_EXIT%
if exist "%RADAR_BUILD_LOG%" echo [LOG] Build: "%RADAR_BUILD_LOG%"
if exist "%RADAR_STARTUP_LOG%" echo [LOG] Startup: "%RADAR_STARTUP_LOG%"
echo.
pause
exit /b %RADAR_EXIT%
