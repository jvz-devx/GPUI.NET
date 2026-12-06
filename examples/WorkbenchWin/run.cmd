@echo off
rem Workbench on Windows (lane W3, from the lane2 launcher): unattended self-test run (Native AOT or self-contained JIT win-x64 build).
rem Writes only into this folder: workbench-diag.json, workbench-diag.log, workbench-run.log, *.png, tmp\.
rem Exits on its own: automation ~10-30 s; soft deadline 95 s; hard watchdog 110 s (Environment.Exit 4).
rem Exit codes: 0 all non-informational checks passed, 1 a check failed, 3 fatal error, 4 hard watchdog.
setlocal
cd /d "%~dp0"
if not exist "%~dp0tmp" mkdir "%~dp0tmp"
set "TEMP=%~dp0tmp"
set "TMP=%~dp0tmp"
set "GPX_SELFTEST=1"
set "GPX_DIAG_OUT=%~dp0workbench-diag.json"
set "GPX_DIAG_TIMEOUT_S=110"
rem private in-process clipboard: nothing touches the real Windows clipboard
set "GPX_PASTEBOARD_NAME=gpx-workbench-diag"
set "DOTNET_DbgEnableMiniDump=0"
echo %DATE% %TIME% start "%~dp0Workbench.exe" --self-test > "%~dp0workbench-run.log"
"%~dp0Workbench.exe" --self-test >> "%~dp0workbench-run.log" 2>&1
set "RC=%ERRORLEVEL%"
echo %DATE% %TIME% exit=%RC% >> "%~dp0workbench-run.log"
endlocal & exit /b %RC%
