@echo off
rem KURTARMA: bu aracin yaptigi her seyi geri alir (servis, surecler, DNS, durum dosyalari).
rem Once ne yapacagini gosterir, onay ister. SplitCord'a dokunmaz (istersen yalnizca baslangic turunu Otomatik yapar).
rem yolacdpi.exe calismazsa bile Windows'un kendi komutlariyla servisi siler ve DNS'i otomatige (DHCP) dondurur.
chcp 65001 >nul
net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'"
    exit /b
)
cd /d "%~dp0"
title yolacdpi kurtarma

set "EXE=app\yolacdpi.exe"
if not exist "%EXE%" set "EXE=src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe"
if not exist "%EXE%" goto fallback

"%EXE%" recover
if errorlevel 1 goto fallback
echo.
choice /c EH /m "Bu adimlar uygulansin mi"
if errorlevel 2 goto end

set "EXTRA="
sc query SplitCordDpiService >nul 2>&1
if errorlevel 1 goto apply
choice /c EH /m "SplitCord servisi de eskisi gibi bilgisayar acilinca Otomatik baslasin mi"
if errorlevel 2 goto apply
set "EXTRA=--splitcord-auto"

:apply
"%EXE%" recover --yes %EXTRA%
if errorlevel 1 goto fallback
goto end

:fallback
echo.
echo yolacdpi.exe calistirilamadi; Windows komutlariyla kurtariliyor:
echo   sc stop/delete yolacDpi (ve eski adi dpitool)
echo   DNS'i 127.0.0.1 ya da ::1 olan arayuzler otomatige (DHCP) donduruluyor
choice /c EH /m "Devam edilsin mi"
if errorlevel 2 goto end
sc stop yolacDpi >nul 2>&1
sc stop dpitool >nul 2>&1
timeout /t 5 /nobreak >nul
sc delete yolacDpi
sc delete dpitool
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-DnsClientServerAddress | Where-Object { $_.ServerAddresses -contains '127.0.0.1' -or $_.ServerAddresses -contains '::1' } | Sort-Object InterfaceIndex -Unique | ForEach-Object { Write-Host ('DHCP: ' + $_.InterfaceAlias); Set-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -ResetServerAddresses }; Clear-DnsClientCache; Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object ServerAddresses | Format-Table InterfaceAlias, ServerAddresses -AutoSize"

:end
echo.
pause
