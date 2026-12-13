@echo off
setlocal
cd /d "%~dp0"
echo This checks the native app, WebDAV and WinFsp on this PC.
echo It creates a temporary local drive and verifies a test write. No NAS credentials are needed.
echo Do not add files to the test drive. Close Damgowa Drive before testing.
pause
Drive.Checks.exe --surface
set "result=%ERRORLEVEL%"
echo.
if not "%result%"=="0" echo Check failed. See docs/TESTING.md.
pause
exit /b %result%
