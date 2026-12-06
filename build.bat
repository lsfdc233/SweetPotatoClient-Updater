@echo off
setlocal
cd /d "%~dp0"
for /f "usebackq delims=" %%v in ("VERSION") do set "SPC_VERSION=%%v"
echo Building SweetPotatoClient-Manager...
call gradlew.bat --no-daemon dist
if errorlevel 1 exit /b %errorlevel%
echo.
echo Output:
echo   ..\SweetPotatoClient-Manager.exe
echo   dist\SweetPotatoClient-Manager-%SPC_VERSION%.exe
endlocal
