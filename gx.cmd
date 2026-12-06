@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0gx.ps1" %*
exit /b %ERRORLEVEL%
