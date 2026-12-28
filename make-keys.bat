@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File make-keys.ps1
pause
