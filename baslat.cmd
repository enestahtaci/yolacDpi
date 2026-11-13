@echo off
rem yolacdpi'u Turk Telekom profiliyle baslatir. Cift tikla; yonetici izni ister.
rem Servis kuruluysa (servis-kur.cmd) servisi baslatir ve pencere kendiliginden kapanir.
rem Servis yoksa bu pencere acik kaldikca calisir. Durdurmak: Ctrl+C, pencereyi kapatmak ya da durdur.cmd.
rem Kapaninca DNS kendiliginden eski haline doner.
chcp 65001 >nul
net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
title yolacdpi

sc query SplitCordDpiService 2>nul | find "RUNNING" >nul
if not errorlevel 1 (
    echo SplitCord servisi calisiyor; yolacdpi ile ayni anda calisamaz.
    choice /c EH /m "SplitCord servisini simdilik durdurayim mi (geri acmak icin: sc start SplitCordDpiService)"
    if errorlevel 2 exit /b
    sc stop SplitCordDpiService >nul
    timeout /t 5 /nobreak >nul
)

sc query yolacDpi >nul 2>&1
if errorlevel 1 goto console
app\yolacdpi.exe service start --yes
timeout /t 6
exit /b

:console
set "PROFILE=turktelekom"
if exist config\profiles\auto.json set "PROFILE=auto"
"src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe" run --profile %PROFILE% --yes %*
echo.
pause
