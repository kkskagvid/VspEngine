@echo off
setlocal
set "AUTOTEST_ROOT=%~dp0"
set "AUTOTEST_EXE=%AUTOTEST_ROOT%src\AutoTest.Cli\bin\Release\net10.0\autotest.exe"
if exist "%AUTOTEST_EXE%" goto built
dotnet run --project "%AUTOTEST_ROOT%src\AutoTest.Cli\AutoTest.Cli.csproj" -c Release -- %*
exit /b %ERRORLEVEL%

:built
"%AUTOTEST_EXE%" %*
exit /b %ERRORLEVEL%
