@echo off
rem yolacdpi servisini durdurur ve siler; DNS eski haline doner. (Her seyi geri almak icin: kurtar.cmd)
chcp 65001 >nul
net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
title yolacdpi servis kaldirma
set "EXE=app\yolacdpi.exe"
if not exist "%EXE%" set "EXE=src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe"

"%EXE%" service uninstall --yes
echo.
pause
