@echo off
set "Z18_RUNTIME=win-x64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "Z18_RUNTIME=win-arm64"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Runtime %Z18_RUNTIME%
if errorlevel 1 exit /b 1
start "" "%TEMP%\Z18-build\single\%Z18_RUNTIME%\Z18.Studio.exe"
