#Requires -RunAsAdministrator
# SplitCord DPI servisini eski haline (çalışır) döndürür.
$log = Join-Path $PSScriptRoot '..\results\splitcord-service.log'
function Log($m) { $line = "$(Get-Date -Format s) resume: $m"; Write-Host $line; Add-Content -Path $log -Value $line -Encoding utf8 }

sc.exe start SplitCordDpiService | Out-Null
$deadline = (Get-Date).AddSeconds(30)
while ((Get-Service SplitCordDpiService).Status -ne 'Running' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
Log "servis: $((Get-Service SplitCordDpiService).Status)"
Start-Sleep -Seconds 8   # servis motoru başlatıp stratejiyi doğrulasın
$p = Get-Process -Name winws -ErrorAction SilentlyContinue
Log "winws: $(if ($p) { 'çalışıyor' } else { 'henüz yok (SplitCord istemcisini açınca başlayabilir)' })"
Read-Host "Bitti. Pencereyi kapatmak için Enter"
