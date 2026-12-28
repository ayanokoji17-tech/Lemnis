@echo off
rem Runs Lemnis with the plain engine (no extensions, switches or injected scripts) to compare speed.
rem Close Lemnis first.
set QB_BENCH=1
call "%~dp0build.bat"
