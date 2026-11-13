@echo off
rem Calisan yolacdpi'u (servis ya da baslat.cmd penceresi) duzgun durdurur; DNS eski haline doner.
rem Servis kuruluysa bilgisayar yeniden acilinca tekrar baslar; tamamen kaldirmak icin: servis-kaldir.cmd
net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
set "EXE=app\yolacdpi.exe"
if not exist "%EXE%" set "EXE=src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe"
"%EXE%" stop
timeout /t 4 >nul
