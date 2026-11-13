#Requires -RunAsAdministrator
# Gerçek kullanım testi: SplitCord servisini GEÇİCİ durdurur → ham ölçüm → DNS'i DoH'a çevirir (yedekli) →
# yolacdpi run → sonra ölçüm → kullanıcı Discord/Roblox'u elle dener → HER ŞEYİ eski haline döndürür.
# Geri alma 'finally' içinde: hata olsa da, Ctrl+C'ye basılsa da çalışır.
# Pencere X ile kapatılırsa 'finally' çalışmayabilir. Elle geri alma (yönetici terminalinde):
#   src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe dns revert --yes
#   sc.exe start SplitCordDpiService
# (yolacdpi run penceresi kapanınca winws de kapanır.)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$log = Join-Path $root 'results\splitcord-service.log'
$exe = Join-Path $root 'src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe'
$backup = Join-Path $root 'state\dns-backup.json'
$svc = 'SplitCordDpiService'
$stamp = Get-Date -Format yyyyMMdd-HHmmss
Start-Transcript -Path (Join-Path $root "results\$stamp-test-session.txt") | Out-Null
function Log($m) {
    $line = "$(Get-Date -Format s) test-session: $m"; Write-Host $line -ForegroundColor Cyan
    for ($i = 0; $i -lt 5; $i++) { try { Add-Content -Path $log -Value $line -Encoding utf8 -ErrorAction Stop; return } catch { Start-Sleep -Milliseconds 300 } }
}

if (Test-Path $backup) { throw "Önceden kalmış bir DNS yedeği var ($backup). Önce onu inceleyin; oturum başlatılmadı." }

# 1) SplitCord istemcisi açıksa kullanıcının kapatmasını bekle (biz kapatmayız).
if (Get-Process -Name 'SplitCord-Turkey' -ErrorAction SilentlyContinue) {
    Write-Host "`nSplitCord penceresi açık. Lütfen SplitCord'u kapatın (sistem tepsisinden de çıkın)."
    Write-Host "Kapatınca oturum kendiliğinden devam eder. Vazgeçmek için Ctrl+C (henüz hiçbir şey değişmedi).`n"
    while (Get-Process -Name 'SplitCord-Turkey' -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 2 }
    Log "SplitCord istemcisi kapandı"
}

$before = (Get-Service $svc).Status
Log "önce: servis $before"
$run = $null
try {
    # 2) SplitCord servisini durdur, DPI süreçlerinin gittiğini doğrula (zorla kapatma YOK).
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

    # 3) yolacdpi run ayrı pencerede: winws + yerel DoH yönlendirici; DNS'i kendisi değiştirir ve kapanırken geri alır.
    function Start-Run([switch]$Voice) {
        $a = @('run', '--profile', 'turktelekom', '--yes'); if ($Voice) { $a += '--voice' }
        $p = Start-Process -FilePath $exe -ArgumentList $a -WorkingDirectory $root -PassThru
        Start-Sleep -Seconds 8
        if ($p.HasExited) { throw "yolacdpi run hemen kapandı (çıkış kodu $($p.ExitCode)). Log: state\logs" }
        Log "yolacdpi run çalışıyor (PID $($p.Id), ses profili: $([bool]$Voice))"
        return $p
    }
    function Stop-Run($p) {
        if (-not $p -or $p.HasExited) { return }
        & $exe stop --timeout 20
        if (-not $p.HasExited) { Log "run düzgün kapanmadı, zorla kapatılıyor"; Stop-Process -Id $p.Id -Force; $p.WaitForExit(5000) | Out-Null }
    }
    $run = Start-Run

    # 4) Ölçüm: yerel DoH yönlendirici + yolacdpi. Sistem DNS'i artık 127.0.0.1.
    Log "DNS: $((Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object ServerAddresses | ForEach-Object { "$($_.InterfaceAlias)=$($_.ServerAddresses -join ',')" }) -join '; ')"
    Log "ölçüm: yerel DoH + yolacdpi"
    & $exe probe --label D-local-doh-yolacdpi --trials 3
    if ($LASTEXITCODE -ne 0) { throw "probe başarısız ($LASTEXITCODE)" }

    # 7) Elle test.
    Write-Host @"

==================== ŞİMDİ SEN DENE ====================
 1. Resmi Discord uygulamasını aç (açıksa sistem tepsisinden de çıkıp yeniden aç).
    Açılış hızlı mı? Yazı kanalları, resimler, DM'ler yükleniyor mu?
 2. Bir ses kanalına gir. Bağlanıyor mu, sesler geliyor mu?
 3. Roblox'ta bir oyuna gir.
 4. (İsteğe bağlı) Normalde oynadığın başka bir oyuna gir: giriş ve ping her zamanki gibi mi?
 5. Sonuçları not al.

 Ses BAĞLANMAZSA buraya  s  yazıp Enter'a bas: ses profiliyle yeniden başlatırım, tekrar dene.
 Bitirince sadece Enter'a bas: her şey eski haline döner (DNS, SplitCord servisi).
========================================================
"@ -ForegroundColor Yellow
    while ($true) {
        $ans = Read-Host "s = ses profiliyle yeniden başlat, Enter = bitir"
        if ($ans -ne 's') { break }
        Stop-Run $run
        Start-Sleep -Seconds 1
        $run = Start-Run -Voice
        Write-Host "Ses profili açık. Discord'da ses kanalından çıkıp tekrar gir." -ForegroundColor Yellow
    }
    Log "kullanıcı testi bitirdi"
}
finally {
    # 8) Eski hale dön: yolacdpi run → DNS → SplitCord servisi.
    try { Stop-Run $run } catch { Log "Stop-Run hatası: $($_.Exception.Message)" }
    Start-Sleep -Seconds 1
    $mine = Get-Process -Name winws -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root*" }
    if ($mine) { Log "UYARI: bizim winws hâlâ açık: $(($mine.Id) -join ',')" }
    if (Test-Path $backup) {
        & $exe dns revert --yes
        Log "dns revert çıkış kodu $LASTEXITCODE"
    }
    if ($before -eq 'Running') {
        sc.exe start $svc | Out-Null
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-Service $svc).Status -ne 'Running' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    }
    Log "geri alındı: servis $((Get-Service $svc).Status), DNS yedeği kaldı mı: $(Test-Path $backup)"
    Stop-Transcript | Out-Null
}
Write-Host "`nBitti. Her şey eski halinde. SplitCord'u yeniden açabilirsiniz." -ForegroundColor Green
