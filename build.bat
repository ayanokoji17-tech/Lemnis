@echo off
REM Builds Lemnis locally and saves any errors to build-errors.txt (paste that file to the AI).
REM Needs the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
cd /d "%~dp0"
dotnet build -c Debug -nologo -o bin\Run > build-log.txt 2>&1
findstr /C:"error" build-log.txt > build-errors.txt
for %%A in (build-errors.txt) do if %%~zA==0 goto ok
echo The build failed. Trying again without Windows Hello support...
dotnet build -c Debug -nologo -p:UseWindowsHello=false -o bin\Run > build-log2.txt 2>&1
findstr /C:"error" build-log2.txt > build-errors2.txt
for %%A in (build-errors2.txt) do if %%~zA==0 goto okNoHello
echo BUILD FAILED. Send the file build-errors.txt to the AI (and build-errors2.txt if it exists).
type build-errors.txt
pause
exit /b 1
:ok
echo BUILD OK. Starting Lemnis...
start "" "bin\Run\Lemnis.exe"
pause
exit /b 0
:okNoHello
echo BUILD OK, but WITHOUT Windows Hello (the normal build failed, see build-errors.txt). Starting Lemnis...
start "" "bin\Run\Lemnis.exe"
pause
exit /b 0
