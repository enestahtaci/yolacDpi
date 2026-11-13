@echo off
rem TEK TIKLA KURULUM: baglantini olcer, engel turunu bulur, en uygun yontemi secer,
rem servisi kurar ve sonucu once/sonra tablosuyla gosterir. 5-10 dakika surebilir;
rem bu sirada internet birkac kez kisa sure aksayabilir.
rem Bir sorun olursa: kurtar.cmd
chcp 65001 >nul
net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
title yolacDpi kurulum

set "EXE=src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe"
if not exist "%EXE%" set "EXE=app\yolacdpi.exe"
if not exist "%EXE%" (
    echo yolacdpi.exe bulunamadi. Once derleyin: dotnet build src\DpiTool.Cli -c Release
    pause
    exit /b 1
)

sc query SplitCordDpiService 2>nul | find "RUNNING" >nul
if not errorlevel 1 (
    echo SplitCord servisi calisiyor; olcum ve yolacDpi ayni anda calisamaz.
    choice /c EH /m "SplitCord servisini simdilik durdurayim mi (geri acmak icin: sc start SplitCordDpiService)"
    if errorlevel 2 exit /b
    sc stop SplitCordDpiService >nul
    timeout /t 5 /nobreak >nul
)

echo.
echo Kurulum basliyor. Bitene kadar pencereyi kapatmayin (iptal: Ctrl+C, her sey eski haline doner).
echo.
"%EXE%" setup --yes %*
echo.
pause
