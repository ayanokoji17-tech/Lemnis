@echo off
setlocal enabledelayedexpansion
REM One double-click: rebuild Lemnis with all fixes, close the running one, replace the installed Lemnis.exe, and start it again.
cd /d "%~dp0"

set "INSTALL="
for /f "usebackq delims=" %%P in (`powershell -NoProfile -Command "$p = Get-Process Lemnis -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Path; if ($p) { Split-Path -Parent $p }"`) do set "INSTALL=%%P"
if not defined INSTALL if exist "%LocalAppData%\Programs\Lemnis\Lemnis.exe" set "INSTALL=%LocalAppData%\Programs\Lemnis"
if not defined INSTALL if exist "%ProgramFiles%\Lemnis\Lemnis.exe" set "INSTALL=%ProgramFiles%\Lemnis"
if not defined INSTALL if exist "%ProgramFiles(x86)%\Lemnis\Lemnis.exe" set "INSTALL=%ProgramFiles(x86)%\Lemnis"
if not defined INSTALL if exist "%LocalAppData%\Lemnis\Lemnis.exe" set "INSTALL=%LocalAppData%\Lemnis"

if not defined INSTALL (
  echo Could not find an existing Lemnis.exe installation.
  echo Checked running Lemnis process, %%LocalAppData%%\Programs\Lemnis, %%ProgramFiles%%\Lemnis, and %%LocalAppData%%\Lemnis.
  set /p "INSTALL=Enter the folder path containing your existing Lemnis.exe (or press Enter to cancel): "
  if "!INSTALL!"=="" exit /b 1
)
if not exist "!INSTALL!\Lemnis.exe" (
  echo Lemnis.exe was not found in "!INSTALL!".
  pause
  exit /b 1
)

echo Found existing Lemnis at: "!INSTALL!\Lemnis.exe"
echo Building updated Lemnis...
dotnet publish Lemnis.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -nologo -o dist > build-log.txt 2>&1
if errorlevel 1 (
  echo Standard publish failed, retrying without Windows Hello support...
  dotnet publish Lemnis.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:UseWindowsHello=false -nologo -o dist > build-log.txt 2>&1
)
if errorlevel 1 (
  echo BUILD FAILED - see build-log.txt
  type build-log.txt
  pause
  exit /b 1
)

echo Closing running Lemnis...
taskkill /IM Lemnis.exe /F >nul 2>&1
timeout /t 2 /nobreak >nul

echo Updating "!INSTALL!\Lemnis.exe"...
copy /Y "!INSTALL!\Lemnis.exe" "!INSTALL!\Lemnis.previous.exe" >nul
copy /Y "dist\Lemnis.exe" "!INSTALL!\Lemnis.exe" >nul
if errorlevel 1 (
  echo COPY FAILED. If Lemnis is installed in Program Files, right-click deploy.bat and "Run as administrator".
  pause
  exit /b 1
)

echo Starting updated Lemnis...
start "" "!INSTALL!\Lemnis.exe"
echo Done! Updated "!INSTALL!\Lemnis.exe" (previous version saved as Lemnis.previous.exe).
pause
