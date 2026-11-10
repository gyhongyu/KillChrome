@echo off
chcp 65001 >nul 2>nul
cd /d "%~dp0"
title KillChrome - Install AutoStart

echo ==============================================================
echo  KillChrome - Install Windows AutoStart (HKCU Run)
echo ==============================================================
echo.

py "%~dp0killchrome.py" install
timeout /t 2 /nobreak >nul
echo.
py "%~dp0killchrome.py" status

echo.
pause

