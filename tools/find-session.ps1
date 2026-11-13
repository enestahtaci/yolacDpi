#Requires -RunAsAdministrator
# Strateji bulucu oturumu: SplitCord servisini GEÇİCİ durdurur → yolacdpi find → servisi eski haline döndürür.
# Hiçbir şeyi silmez/kaldırmaz. Servis, betik hata verse ya da Ctrl+C ile kesilse bile 'finally' içinde geri başlatılır.
# Pencere X ile kapatılırsa 'finally' çalışmayabilir → elle geri alma: tools\splitcord-resume.ps1  (veya: sc.exe start SplitCordDpiService)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$log = Join-Path $root 'results\splitcord-service.log'
$exe = Join-Path $root 'src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe'
$svc = 'SplitCordDpiService'
New-Item -ItemType Directory -Force (Join-Path $root 'results\find') | Out-Null
Start-Transcript -Path (Join-Path $root "results\find\$(Get-Date -Format yyyyMMdd-HHmmss)-session.txt") | Out-Null
# Kayıt yazılamazsa (dosya başka bir süreçte açık) oturum DURMASIN: birkaç kez dene, olmazsa yalnız ekrana yaz.
function Log($m) {
    $line = "$(Get-Date -Format s) find-session: $m"; Write-Host $line
    for ($i = 0; $i -lt 5; $i++) { try { Add-Content -Path $log -Value $line -Encoding utf8 -ErrorAction Stop; return } catch { Start-Sleep -Milliseconds 300 } }
}

# 1) SplitCord istemcisi açıksa kullanıcının kapatmasını bekle (biz kapatmayız).
if (Get-Process -Name 'SplitCord-Turkey' -ErrorAction SilentlyContinue) {
    Write-Host "`nSplitCord penceresi açık. Lütfen SplitCord'u kapatın (sistem tepsisinde simgesi varsa oradan da çıkın)."
    Write-Host "Kapatınca oturum kendiliğinden devam eder. Vazgeçmek için Ctrl+C (henüz hiçbir şey değişmedi).`n"
    while (Get-Process -Name 'SplitCord-Turkey' -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 2 }
    Log "SplitCord istemcisi kapandı"
}

$before = (Get-Service $svc).Status
Log "önce: servis $before"
$code = $null
try {
    # 2) Servisi durdur ve DPI süreçlerinin gittiğini doğrula (zorla kapatma YOK).
    if ($before -eq 'Running') {
        sc.exe stop $svc | Out-Null
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-Service $svc).Status -ne 'Stopped' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
        Log "servis: $((Get-Service $svc).Status)"
    }
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Process -Name winws, winws2, goodbyedpi, ciadpi -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    $left = Get-Process -Name winws, winws2, goodbyedpi, ciadpi -ErrorAction SilentlyContinue
    if ($left) { throw "Hâlâ çalışan DPI süreçleri var: $(($left | ForEach-Object { "$($_.Name)($($_.Id))" }) -join ', '). Oturum iptal." }

    # 3) Strateji bulucu (winws'i aday aday başlatır/durdurur; bitince hiçbir winws bırakmaz).
    Log "yolacdpi find başlıyor"
    & $exe find --yes
    $code = $LASTEXITCODE
    Log "yolacdpi find bitti (çıkış kodu $code)"
}
finally {
    # 4) Eski hale dön.
    if ($before -eq 'Running') {
        sc.exe start $svc | Out-Null
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-Service $svc).Status -ne 'Running' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
        Log "geri alındı: servis $((Get-Service $svc).Status)"
    }
    $mine = Get-Process -Name winws -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root*" }
    Log "bizim winws kalıntısı: $(if ($mine) { ($mine.Id) -join ',' } else { 'yok' })"
    Stop-Transcript | Out-Null
}
Write-Host "`nBitti. SplitCord'u yeniden açabilirsiniz. Bu pencereyi kapatabilirsiniz."
