@echo off
pwsh.exe -NoProfile -File "%~dp0autotest.ps1" %*
exit /b %ERRORLEVEL%
