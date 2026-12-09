@echo off
title PolyApp Flow drop-box
cd /d "%~dp0"
rem PolyApp starts this by itself when the app runs. Use this file only if Claude says the drop-box is not running.
set "PY="
py -3 -c "import sys" >nul 2>nul && set "PY=py -3"
if not defined PY python -c "import sys" >nul 2>nul && set "PY=python"
if not defined PY (
  echo Python was not found. Start "tools\roblox-avatar-export\Make Roblox Characters.bat" once, or install Python.
  pause
  exit /b 1
)
%PY% flow_dropbox.py
pause
