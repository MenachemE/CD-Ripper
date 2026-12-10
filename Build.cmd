@echo off
setlocal
cd /d "%~dp0"
title CD Ripper - Local WiX Installer Build

echo ============================================================
echo  CD Ripper - local Windows build and WiX installer creator
echo ============================================================
echo.

where powershell.exe >nul 2>nul
if errorlevel 1 (
  echo ERROR: Windows PowerShell was not found.
  echo This project must be built on Windows 10 or Windows 11.
  pause
  exit /b 1
)

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build.ps1" %*
set "EXITCODE=%ERRORLEVEL%"
echo.
if "%EXITCODE%"=="0" (
  echo BUILD SUCCEEDED.
  echo The installer is in: %~dp0artifacts
) else (
  echo BUILD FAILED. Read the message above for the exact fix.
)
echo.
pause
exit /b %EXITCODE%
