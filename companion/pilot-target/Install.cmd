@echo off
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy AllSigned -File "%~dp0Install.ps1"
exit /b %errorlevel%
