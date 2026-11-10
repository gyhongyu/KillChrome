@echo off
chcp 65001 >nul 2>nul
cd /d "%~dp0"
title KillChrome Console [DEBUG MODE]

echo ==============================================================
echo  KillChrome Foreground Debug Console
echo ==============================================================
echo.

echo [1/3] Stopping background daemon...
py "%~dp0killchrome.py" stop
timeout /t 1 /nobreak >nul

echo [2/3] Starting KillChrome in foreground (Ctrl+C to exit)...
echo --------------------------------------------------------------
py "%~dp0killchrome.py" daemon -v

echo.
echo ==============================================================
echo [3/3] Foreground exited. Restoring background daemon...
echo ==============================================================
py "%~dp0killchrome.py" start
timeout /t 2 /nobreak >nul
pause

