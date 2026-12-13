@echo off
setlocal
pushd "%~dp0"
start "" /wait "%~dp0DamgowaDrive.Cloud.exe" --self-test
set "rc=%ERRORLEVEL%"
if exist "%TEMP%\Damgowa-Cloud-ARM64-check.txt" type "%TEMP%\Damgowa-Cloud-ARM64-check.txt"
echo.
echo Cloud Files test exit code: %rc%
popd
pause
exit /b %rc%
