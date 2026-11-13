#Requires -RunAsAdministrator
# SplitCord DPI servisini GEÇİCİ olarak durdurur (ölçüm için). Hiçbir şeyi silmez/kaldırmaz.
# Geri alma: tools\splitcord-resume.ps1  (veya: sc.exe start SplitCordDpiService)
$log = Join-Path $PSScriptRoot '..\results\splitcord-service.log'
function Log($m) { $line = "$(Get-Date -Format s) pause: $m"; Write-Host $line; Add-Content -Path $log -Value $line -Encoding utf8 }

Log "önce: $((Get-Service SplitCordDpiService).Status)"
sc.exe stop SplitCordDpiService | Out-Null
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Service SplitCordDpiService).Status -ne 'Stopped' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
Log "servis: $((Get-Service SplitCordDpiService).Status)"

# Servis temiz durduğunda kendi winws alt süreçlerini kapatır; kapanmadıysa bildir (zorla kapatma YOK).
Start-Sleep -Seconds 2
$left = Get-Process -Name winws, winws2, goodbyedpi, ciadpi, dnsproxy -ErrorAction SilentlyContinue
Log "kalan DPI süreçleri: $(if ($left) { ($left | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', ' } else { 'yok' })"
Log "WinDivert sürücüsü: $((sc.exe query WinDivert | Select-String 'STATE') -replace '\s+',' ')"
Read-Host "Bitti. Pencereyi kapatmak için Enter"
