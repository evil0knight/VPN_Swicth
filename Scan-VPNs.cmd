@echo off
set "scan_script=%~dp0development\scripts\Scan-VPNs.ps1"
if not exist "%scan_script%" set "scan_script=%~dp0scripts\Scan-VPNs.ps1"
if "%~1"=="" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%scan_script%"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%scan_script%" -Folder "%~1"
)
if errorlevel 1 pause
