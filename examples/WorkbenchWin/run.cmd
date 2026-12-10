@echo off
rem Unattended Workbench self-test; writes only into this folder (diag json/log, run log, *.png, tmp\).
rem Soft deadline 95 s, watchdog 110 s. Exit: 0 pass, 1 a check failed, 3 fatal, 4 watchdog.
setlocal
cd /d "%~dp0"
if not exist "%~dp0tmp" mkdir "%~dp0tmp"
set "TEMP=%~dp0tmp"
set "TMP=%~dp0tmp"
set "GPX_SELFTEST=1"
set "GPX_DIAG_OUT=%~dp0workbench-diag.json"
set "GPX_DIAG_TIMEOUT_S=110"
set "GPX_PASTEBOARD_NAME=gpx-workbench-diag"
set "DOTNET_DbgEnableMiniDump=0"
echo %DATE% %TIME% start "%~dp0Workbench.exe" --self-test > "%~dp0workbench-run.log"
"%~dp0Workbench.exe" --self-test >> "%~dp0workbench-run.log" 2>&1
set "RC=%ERRORLEVEL%"
echo %DATE% %TIME% exit=%RC% >> "%~dp0workbench-run.log"
endlocal & exit /b %RC%
