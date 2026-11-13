#Requires -RunAsAdministrator
# yolacdpi servis kurulumu (tek UAC):
#   1) açık 'yolacdpi run' penceresini düzgünce durdurur (DNS geri alınır)
#   2) yeni kodu derler (bin\Release; çalışan exe kilitli olduğu için durdurmadan sonra)
#   3) SplitCord servisi çalışıyorsa durdurur (başlangıç türü zaten El ile; silinmez)
#   4) yolacdpi service install --profile turktelekom --yes  (app\ klasörüne kopyalar, servisi kurar, başlatır)
#   5) durumu kontrol eder
# Geri alma: servis-kaldir.cmd  — bir sorun olursa: kurtar.cmd (her şeyi bu araçtan önceki haline döndürür)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$build = Join-Path $root 'src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe'
$app = Join-Path $root 'app\yolacdpi.exe'
$backup = Join-Path $root 'state\dns-backup.json'
$log = Join-Path $root 'results\splitcord-service.log'
$stamp = Get-Date -Format yyyyMMdd-HHmmss
Start-Transcript -Path (Join-Path $root "results\$stamp-service-install.txt") | Out-Null
function Log($m) {
    $line = "$(Get-Date -Format s) service-install: $m"; Write-Host $line -ForegroundColor Cyan
    for ($i = 0; $i -lt 5; $i++) { try { Add-Content -Path $log -Value $line -Encoding utf8 -ErrorAction Stop; return } catch { Start-Sleep -Milliseconds 300 } }
}

try {
    # 1) Açık run penceresi
    if (Test-Path (Join-Path $root 'state\run.pid')) {
        Log "açık yolacdpi run durduruluyor"
        & $build stop --timeout 30
    }
    if (Test-Path $backup) { throw "run durdu ama DNS yedeği hâlâ duruyor ($backup); kurulum yapılmadı. kurtar.cmd ile geri alın." }
    Log "DNS: $((Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object ServerAddresses | ForEach-Object { "$($_.InterfaceAlias)=$($_.ServerAddresses -join ',')" }) -join '; ')"

    # 2) Derleme
    Log "derleniyor"
    & 'C:\Program Files\dotnet\dotnet.exe' build (Join-Path $root 'src\DpiTool.Cli') -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "derleme başarısız ($LASTEXITCODE)" }

    # 3) SplitCord servisi
    $sc = Get-Service SplitCordDpiService -ErrorAction SilentlyContinue
    if ($sc -and $sc.Status -eq 'Running') {
        sc.exe stop SplitCordDpiService | Out-Null
        $deadline = (Get-Date).AddSeconds(30)
        while ((Get-Service SplitCordDpiService).Status -ne 'Stopped' -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
        Log "SplitCord servisi: $((Get-Service SplitCordDpiService).Status) (başlangıç: $((Get-Service SplitCordDpiService).StartType))"
    }

    # 4) Kurulum
    Log "yolacdpi service install"
    & $build service install --profile turktelekom --yes
    if ($LASTEXITCODE -ne 0) { throw "service install başarısız ($LASTEXITCODE)" }

    # 5) Kontrol: servis DoH'a ulaşınca DNS'i 127.0.0.1'e çevirir
    $deadline = (Get-Date).AddSeconds(30)
    while (-not (Test-Path $backup) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 1 }
    Start-Sleep -Seconds 2
    Log "servis: $((Get-Service yolacDpi).Status) / $((Get-Service yolacDpi).StartType); DNS yedeği: $(Test-Path $backup)"
    Log "DNS: $((Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object ServerAddresses | ForEach-Object { "$($_.InterfaceAlias)=$($_.ServerAddresses -join ',')" }) -join '; ')"
    foreach ($n in 'discord.com', 'gateway.discord.gg', 'www.roblox.com') {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        try { $ip = (Resolve-DnsName $n -Type A -DnsOnly -ErrorAction Stop | Where-Object IPAddress | Select-Object -First 1).IPAddress } catch { $ip = "HATA $($_.Exception.Message)" }
        Log "çözümleme $n → $ip ($($sw.ElapsedMilliseconds) ms)"
    }
    Get-Content (Join-Path $root "state\logs\service-$(Get-Date -Format yyyyMMdd).log") -Tail 8 | ForEach-Object { Log "servis logu: $_" }
    $sc = Get-Service SplitCordDpiService -ErrorAction SilentlyContinue
    if ($sc) { Log "SplitCord servisi şimdi: $($sc.Status)" }
    Write-Host "`nKurulum bitti. Pencere açık kalmasına gerek yok; bilgisayar açılınca servis kendiliğinden başlar." -ForegroundColor Green
}
catch {
    Log "HATA: $($_.Exception.Message)"
    Write-Host "`nBir sorun oldu. Her şeyi geri almak için kurtar.cmd'ye çift tıklayın." -ForegroundColor Red
}
finally {
    Stop-Transcript | Out-Null
    Read-Host "Kapatmak için Enter"
}
