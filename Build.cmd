@echo off
rem Double-click to build CD Ripper. Only the .NET 10 SDK needs to be installed.
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1" %*
set EXITCODE=%ERRORLEVEL%
echo.
if not "%EXITCODE%"=="0" (
  echo Build failed with exit code %EXITCODE%.
) else (
  echo Build finished. Your files are in the "artifacts" folder.
)
if "%CI%"=="" pause
exit /b %EXITCODE%
