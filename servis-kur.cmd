@echo off
rem yolacDpi'yi Windows servisi olarak kurar: pencere acik kalmadan calisir, bilgisayar acilinca kendiliginden baslar.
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
set "PROFILE=turktelekom"
if exist config\profiles\auto.json set "PROFILE=auto"
"%BUILD%" service install --profile %PROFILE% --yes
echo.
pause
