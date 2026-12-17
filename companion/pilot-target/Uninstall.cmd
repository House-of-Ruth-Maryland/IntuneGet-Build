@echo off
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy AllSigned -File "%~dp0Uninstall.ps1"
exit /b %errorlevel%
