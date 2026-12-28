@echo off
REM Makes ONE file, Lemnis.exe, that runs by double-click on any Windows 10/11 PC.
REM It carries its own .NET, so the other PC needs no install (only the WebView2 Runtime, already in Windows 11
REM and current Windows 10). Run this once on a PC that has the .NET 8 SDK, then just use/share Lemnis.exe.
cd /d "%~dp0"
if exist Lemnis.exe del Lemnis.exe
dotnet publish Lemnis.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -nologo -o dist > build-log.txt 2>&1
findstr /C:"error" build-log.txt > build-errors.txt
for %%A in (build-errors.txt) do if %%~zA==0 (
  copy /Y "dist\Lemnis.exe" "Lemnis.exe" >nul
  echo DONE. Lemnis.exe is in this folder. Double-click it. Starting it now...
  start "" "Lemnis.exe"
) else (
  echo BUILD FAILED. Send the file build-errors.txt to the AI.
  type build-errors.txt
)
pause
