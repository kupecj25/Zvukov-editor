@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Runtime win-x64
if errorlevel 1 exit /b 1
start "" "%TEMP%\Z18-build\win-x64\Z18.Studio.exe"
