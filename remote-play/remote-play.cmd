@echo off
rem Windows: double click this file.
if not exist "%~dp0remote-play.ps1" (echo Unpack the whole zip first: right click it, Extract All. & pause & exit /b 1)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0remote-play.ps1" %*
set result=%errorlevel%
if "%~1"=="" pause
exit /b %result%
