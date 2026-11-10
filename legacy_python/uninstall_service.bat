@echo off
chcp 65001 >nul 2>nul
cd /d "%~dp0"
title KillChrome - Uninstall AutoStart

echo ==============================================================
echo  KillChrome - Uninstall Windows AutoStart
echo ==============================================================
echo.

py "%~dp0killchrome.py" uninstall

echo.
pause

