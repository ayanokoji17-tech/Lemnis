@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File release.ps1 %*
pause
