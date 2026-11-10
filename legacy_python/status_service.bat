@echo off
chcp 65001 >nul 2>nul
cd /d "%~dp0"
title KillChrome - Status

echo ==============================================================
echo  KillChrome Service Status
echo ==============================================================
echo.

py "%~dp0killchrome.py" status

echo.
pause

