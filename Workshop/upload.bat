@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Publish.ps1" -Action Menu
set "RESULT=%ERRORLEVEL%"
echo.
pause
exit /b %RESULT%
