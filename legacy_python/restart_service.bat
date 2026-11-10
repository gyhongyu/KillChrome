@echo off
chcp 65001 >nul 2>nul
cd /d "%~dp0"
title KillChrome - Restart Service

echo ==============================================================
echo  KillChrome - Hot Reload / Restart Service
echo ==============================================================
echo.

py "%~dp0killchrome.py" restart
timeout /t 2 /nobreak >nul
echo.
py "%~dp0killchrome.py" status

echo.
timeout /t 3 >nul

