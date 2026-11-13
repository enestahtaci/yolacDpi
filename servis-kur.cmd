@echo off
rem yolacdpi'u Windows servisi olarak kurar: pencere acik kalmadan calisir, bilgisayar acilinca kendiliginden baslar.
rem Acik bir baslat.cmd penceresi varsa once onu duzgunce kapatir.
rem Geri almak: servis-kaldir.cmd  (bir sorun olursa: kurtar.cmd)
chcp 65001 >nul
net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
title yolacdpi servis kurulumu
set "BUILD=src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe"

"%BUILD%" stop
"%BUILD%" service install --profile turktelekom --yes
echo.
pause
