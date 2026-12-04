# İlerleme

## 2026-12-04 — v0.1.0 release hazırlığı
- .NET dahil tek EXE kurulum; resmi motor indirme + SHA256, Program Files sürüm klasörü, varsayılan otomatik servis ve Başlat menüsü eklendi.
- DNS-only / müdahalesiz servis, profil ve uygulama geri alma, Program Files argümanları, kontrol sitesi doğrulaması düzeltildi.
- 19 regresyon testi ve paket açılma testi geçti; Windows CI eklendi.
- Mevcut servisle 11/11 Discord/Roblox hedefi başarılı. Yeni kurulumun gerçek motor indirme testi Defender tarafından engellendi; temiz servis kurulum testi tamamlanamadı. Güvenlik ayarlarına dokunulmadı.
- Release kapsamı ve sınırlar: `docs/releases/v0.1.0.md`.
- Paket ölçümünde Roblox'un ortak CDN IP'sinin yanlış sinkhole sayıldığı bulundu ve düzeltildi; üç regresyon testi eklendi. GitHub Actions, hesap faturalandırma kilidi nedeniyle başlamadı.

Plan: yerel plan dosyası (depoda değil; onaylandı 2026-11-08).

## Aşama 1 — Teşhis (devam ediyor)

### Bulunan sistem durumu (2026-11-08, salt okunur)
- GoodbyeDPI-Turkey 0.2.3rc3 klasörü silinmiş, Çöp Kutusu'nda (asıl yer `Downloads\goodbyedpi-0.2.3rc3-turkey`). `GoodbyeDPI` servisi yok.
- Kullanılan scriptler: `service_install_dnsredir_turkey_alternative{4,5}_superonline.cmd` (`-5` / `-9` + Yandex DNS 77.88.8.8:1253).
- `SplitCordDpiService` çalışıyor (otomatik, SYSTEM). Aktif motor zapret `winws`: `--wf-tcp=80,443 --wf-udp=443,50000-65535 --dpi-desync=fake --dpi-desync-ttl=3`. WinDivert sürücüsü SplitCord klasöründen yüklü.
- DNS: arayüzler 192.168.1.1 (modem). Windows'ta DoH şablonları kayıtlı.
- Resmi Discord kurulu (`app-1.0.9267`). Roblox `%LOCALAPPDATA%\Roblox\Versions` altında yok (başka yerde mi, bakılacak).
- Araçlar: Python 3.15, .NET 8 SDK 8.0.427, git, winget, curl 8.21 (HTTP/3 yok).

### Adımlar
- [x] Proje iskeleti, karar defterleri, `git init`
- [x] Kaynaklar `third_party_src/`: goodbyedpi-upstream (tam), goodbyedpi-turkey (tam), splitcord (depth 1, v1.0.4). SplitWire-Turkey alınmadı (gerekirse).
- [x] .NET 10 SDK 10.0.403 kuruldu (hash doğrulandı)
- [x] Bayrak analizi → `reports/DIAGNOSIS.md` §1 (fork motoru = upstream, fark yalnız script'lerde)
- [x] SplitCord özeti → §2 (AGPL-3.0; kod alınmaz)
- [x] `probe` yazıldı ve derlendi: `dotnet build probe -c Release` → `probe\bin\Release\net10.0\dpiprobe.exe --label X`
- [x] Koşu B (SplitCord açık) `results/20261108-150922-B-splitcord.*`
- [x] Koşu A (ham) `results/20261108-151357-A-ham.*` + tekrar A2 `…151824-A2-ham-tekrar.*`
- [x] `reports/DIAGNOSIS.md` tamamlandı
- [x] Kullanıcıya Aşama 1 özeti verildi, Aşama 2 onaylandı

## Aşama 2 — Strateji kararı (tamam, 2026-11-08)
Karar: **b + c**: Windows yerleşik DoH (sistem geneli) + zapret winws v72.13 (yalnız hostlist, TCP + QUIC, isteğe bağlı Discord ses profili) + .NET 10 `dpitool` (strateji bulucu, ISS profilleri). Ayrıntı: DECISIONS K6–K11.

## Aşama 3 — Uygulama (devam ediyor). ⚠ = onay noktası

### Durum (2026-11-08 ~16:00)
- [x] 1. zapret v72.13 indirildi ve doğrulandı → `vendor/zapret-v72.13/` (K12). WinDivert resmi ZIP'i Defender tarafından silindi; bayt bayt karşılaştırma yapılamadı, kullanıcı mevcut kanıtları yeterli buldu.
- [x] 2. `src/DpiTool.Core` + `src/DpiTool.Cli` yazıldı ve derlendi (`dotnet build src\DpiTool.Cli -c Release` → `src\DpiTool.Cli\bin\Release\net10.0\dpitool.exe`). Eski `probe/` kaldırıldı; kodu `Core/Probe`'a taşındı (`dpitool probe` aynı ölçümü yapar).
  - Config: `config/engines.json` (ikili yolları + SHA256), `config/strategies/winws.json` (10 TLS, 3 QUIC, 1 ses adayı), `config/lists/{discord,roblox,user}.txt`, `config/profiles/turktelekom.json` (tls/quic henüz boş), `config/windivert/{discord_media,stun}.txt` (zapret örneğinden, ses portu 50000-65535'e genişletildi).
  - Güvenlik: değiştiren komutlar `--yes` + yönetici ister; başka bir WinDivert kullanıcısı varsa `run`/`find` reddeder; winws bir Job Object'e bağlı (araç kapanınca winws de kapanır); başlatmadan önce SHA256 doğrulanır.
- [x] 3. Salt okunur komutlar denendi: `status` (hash doğrulandı, SplitCord çakışması tespit edildi), `dns plan`, `args`, `--yes` olmadan red. Bulunan hata düzeltildi (sc.exe çıktısı ayrıştırma).
- [x] 4. `find` (2026-11-08 18:17–18:25, kullanıcı onayıyla `tools/find-session.ps1`, tek UAC): **tls=fake-md5sig 84/84, quic=qfake-6 12/21** (kalan QUIC hataları h3 sunmayan adlar). Ayrıntı DECISIONS K13. `config/profiles/turktelekom.json` güncellendi (`verified` hâlâ null).
  - Not: İlk deneme benim hatamla durdu (izleyicim `tail -F` kayıt dosyasını kilitledi, betik ilk `Add-Content`'te çıktı; servise dokunulmamıştı). Betik artık kayıt hatasında durmuyor; yetim `tail`/`grep` süreçlerimi kapattım.
- [x] 5–7. Gerçek kullanım testi (2026-11-08 19:58–20:08, `tools/test-session.ps1`, kullanıcı onayıyla): SplitCord durdu → ham probe → `dns apply` → `dpitool run` (ses profili KAPALI) → probe → elle test → geri alma (dns revert 0, servis Running, yedek kalmadı).
  - Probe önce `results/20261108-195816-A3-ham-test-oncesi.*`: Discord ana adları, roblox/www/apis.roblox, wattpad, pastebin = DNS + SNI engeli.
  - Probe sonra `results/20261108-200032-C-doh-dpitool.*`: Discord + Roblox hedeflerinin **hepsi sorunsuz**, sistem DNS = DoH (`aynı`). wattpad/pastebin hostlist'te olmadığı için hâlâ SNI engelli (beklenen).
  - Elle (kullanıcı): resmi Discord metin ✓, **ses ✓ hızlı (ses profili gerekmedi)**, Roblox site + uygulama indirme + giriş + oyun ✓.
  - Sorun: Discord masaüstü **yavaş açılıyor**. Discord günlüğü: `launching → FAST CONNECT` 12 sn (önceki açılışlarda 1–2 sn), gateway bağlantısı 11 sn (önceden ~300 ms). Neden ölçüldü: Electron/Chromium kendi DNS istemcisiyle 1.1.1.1:53'e düz UDP soruyor; TT engelli adlarda bu sorguları cevapsız bırakıyor (`Resolve-DnsName -Server 1.1.1.1 discord.com` → 7 sn zaman aşımı, google 8 ms); zaman aşımından sonra Windows çözücüsüne (DoH) düşüp açılıyor. Windows DoH yalnız Windows çözücüsünü kullanan uygulamaları kapsıyor. Çözüm önerisi: DECISIONS K14.
- [x] 8. K14 yerel DoH yönlendirici yazıldı (`DohForwarder`, `run --dns local` varsayılan, `dns serve`, `stop`). Sistem DNS'ine dokunmadan 15353 portunda denendi: UDP/TCP/IPv6/önbellek/TC/NXDOMAIN tamam (DECISIONS K14). Not: 5353 Windows'un mDNS'inde, deneme portu 15353.
- [x] 9a. Gerçek test 2, kullanıcının kendi başlattığı `baslat.cmd` ile (2026-11-08 20:24). `tools/test-session.ps1` benim tarafımdan açıldı ama kalan DNS yedeğini görüp hiçbir şeye dokunmadan durdu (koruma doğru çalıştı).
  - Sistem DNS'i 127.0.0.1 → yönlendirici. `Resolve-DnsName`: gateway.discord.gg 6 ms, www.roblox.com 7 ms, gerçek IP'ler.
  - Probe `results/20261108-203200-D-local-doh-baslatcmd.*`: Discord + Roblox hedeflerinin hepsi sorunsuz, DNS `aynı`.
  - **Discord açılışı düzeldi** (Discord günlüğü): launching → FAST CONNECT **0,6 sn** (DoH-Windows modunda 12 sn); gateway CONNECTED **1 ms**, READY 378 ms (önce 11 sn / 14 sn). Ses: RTC bağlandı, READY 282 ms.
  - Yan bulgu: `baslat.cmd`'nin `sc stop`'u SplitCord servisini "beklenmedik şekilde sona erdi" (olay 7031) olarak kapattı, kurtarma eylemi 5 sn sonra servisi yeniden başlattı. dpitool o arada başladığı için çakışma denetimini geçti. SplitCord servisi şu an çalışıyor ama winws'i yok (istemcisi kapalı). SplitCord istemcisi açılırsa ikinci bir winws başlar ve çakışma olur.
- [ ] 9b. Kullanıcıdan: Roblox ve başka bir oyunda giriş/ping sonucu.
- [x] 9c. SplitCord servisinin başlangıç türü Otomatik → **El ile** (kullanıcı onayıyla, 20:36, `tools/splitcord-manual.ps1`). Servis şu an hâlâ çalışıyor (durdurulmadı); bir sonraki açılışta kendiliğinden başlamayacak. Kaldırma kararı kullanıcıda. dpitool'a çalışırken periyodik çakışma uyarısı eklenecek.
- [x] 10. Servis + kurtarma kodu yazıldı (DECISIONS K15): `service install|start|stop|update|uninstall|status`, `recover`, `servis-kur.cmd`, `servis-kaldir.cmd`, `kurtar.cmd`, `tools/service-install-session.ps1`; `baslat.cmd`/`durdur.cmd` servise uyarlandı. Derlendi (0 uyarı/0 hata, çalışan exe kilitli olduğu için geçici klasöre). Değiştirmeyen modda denendi: `service status`, `service-run` konsoldan reddediyor, `--yes`'siz `install` reddediyor, `recover` planı doğru (dpitool PID, DNS yedeği → DHCP, WinDivert, durum dosyaları), yöneticisiz `recover --yes` reddediyor.
- [x] 11. Servis kuruldu (kullanıcı onayıyla, 2026-11-09 00:00:59–00:01:11, `tools/service-install-session.ps1`, kayıt `results/20261109-*-service-install.txt`).
  - Konsol `run` düzgün durdu, DNS 192.168.1.1'e döndü. Derleme tamam. SplitCord servisi durdu ve bu kez yeniden başlamadı (Stopped/Manual).
  - `dpitool` servisi Running/Automatic; servis 5 sn içinde DoH denemesini geçip Ethernet DNS'ini `127.0.0.1,1.1.1.1` / `::1,2606:4700:4700::1111` yaptı.
  - Çözümleme: discord.com 42 ms, gateway.discord.gg 7 ms, www.roblox.com 7 ms, gerçek IP'ler.
  - Wi-Fi bağdaştırıcıları bağlı değil (Disconnected), bu yüzden kapsanmadı (beklenen).
  - Henüz denenmedi: servis durdurmada DNS geri alma, yeniden başlatmada otomatik açılış, çökmede yeniden başlatma, `kurtar.cmd`.
- [ ] (eski 9) Gerçek test 2: `tools/test-session.ps1` (artık ham ölçüm ve ayrı `dns apply` yok; `run` DNS'i kendisi değiştirir/geri alır). Bakılacak: Discord açılış süresi (log: launching→FAST CONNECT, gateway CONNECTED), ses, Roblox, başka bir oyunda giriş/ping.
- Henüz denenmedi: `run`, `dns apply/revert`.
1. ⚠ `zapret-v72.13.zip` indir (resmi release, 7.959.200 B, sha256 `c493e33a0dc4eba23a8686efdaba55f59755ad6ade3564aebd9d13f4c65e2e0c`) → `vendor/zapret-v72.13/`. SHA256 + `sha256sum.txt` + WinDivert Authenticode doğrula. Lisansları oku.
2. `src/DpiTool.Core` + `src/DpiTool.Cli` iskeleti; probe Core'a taşınır; `config/strategies/winws.json`, `config/lists/{discord,roblox,user}.txt`, `config/profiles/turktelekom.json`.
3. `dpitool status` / `dns status` / `probe` (yönetici gerektirmez) → çalıştır.
4. ⚠ `find` oturumu: SplitCord servisi geçici durdurulur, adaylar sırayla winws ile denenir, sonunda SplitCord eski haline getirilir. Geri alma: winws'i sonlandır + `sc.exe start SplitCordDpiService`.
5. ⚠ `dns apply` (arayüz DNS + DoH; yedekli). Geri alma: `dns revert`.
6. Önce/sonra probe tablosu (A vs `run`).
7. Elle doğrulama (kullanıcı): resmi Discord metin + ses (önce ses profili kapalı), Roblox (kullanıcı resmi siteden kurar) → sonuçlar buraya.
8. (İsteğe bağlı) ⚠ upstream GoodbyeDPI resmi ikilisiyle karşılaştırma ölçümü (K11).
9. ⚠ Kalıcı kullanım: servis kurulumu ya da otomatik başlangıç (en son, ayrıca onaylı).

## Sistemde yaptığım değişiklikler ve geri alma
- 2026-11-08 · .NET 10 SDK 10.0.403 (winget, onaylı). Geri alma: `winget uninstall --id Microsoft.DotNet.SDK.10`
- 2026-11-08 · .NET SDK ilk çalıştırmada kendiliğinden bir ASP.NET Core HTTPS geliştirme sertifikası oluşturdu (güvenilir değil, yalnız kullanıcı sertifika deposunda). Geri alma: `dotnet dev-certs https --clean`
- 2026-11-08 15:13 · `SplitCordDpiService` durduruldu (onaylı, `tools/splitcord-pause.ps1`), 15:16'da geri başlatıldı (`tools/splitcord-resume.ps1`). Durum: Running/Automatic. winws, SplitCord penceresi açılınca başlar. WinDivert sürücüsü durdurma sırasında yüklü kaldı (açık tutamaç yokken trafiğe dokunmaz). Kayıt: `results/splitcord-service.log`
- 2026-11-08 18:17–18:25 · `SplitCordDpiService` `find` için durduruldu ve geri başlatıldı (`tools/find-session.ps1`). Bitişte: servis Running, bizim winws kalıntısı yok. Kayıt: `results/splitcord-service.log`, `results/find/20261108-181729-session.txt`.
- 2026-11-08 19:58–20:08 · Test oturumu: SplitCord servisi durdu/başladı; DNS (arayüz 14 + 4 DoH kaydı) değişti ve yedekten geri alındı (şimdi 192.168.1.1 / fe80::1, DHCP). Kayıt: `results/*-test-session.txt`.
- 2026-11-08 20:24 · Kullanıcı `baslat.cmd` ile dpitool run başlattı (SplitCord servisi durdu, kurtarma eylemiyle 5 sn sonra yeniden başladı; DNS → 127.0.0.1, yedek `state/dns-backup.json`). Geri alma: `durdur.cmd` / Ctrl+C.
- 2026-11-08 20:36 · `SplitCordDpiService` başlangıç türü Auto → Manual (onaylı). Geri alma: `sc.exe config SplitCordDpiService start= auto`
- 2026-11-09 00:01 · `dpitool` Windows servisi kuruldu (otomatik başlangıç, LocalSystem, exe `app\dpitool.exe`); SplitCord servisi durduruldu (Manual, silinmedi). DNS servis çalışırken 127.0.0.1 (yedek `state/dns-backup.json`). Geri alma: `servis-kaldir.cmd`; her şey için `kurtar.cmd`.
- 2026-11-08 · `winget show` çalıştırırken `--accept-source-agreements` kullandım (winget kaynak sözleşmesi kabul edildi; onay sormadan yaptım, kullanıcıya bildirildi).
- 2026-11-13 · `dpitool` servisinin görünen adı "dpitool (DPI atlatma)" → "dpitool (bağlantı iyileştirme)" (kullanıcı isteği, `sc.exe config dpitool DisplayName= ...`). Geri alma: aynı komut eski adla.
- 2026-11-13 · Servis adı `dpitool` → `yolacDpi` (kullanıcı isteği): eski servis `service uninstall` ile kaldırıldı (DNS geri döndü), yeni kod `yolacDpi` adıyla kuruldu (görünen ad da `yolacDpi`). `recover`/`kurtar.cmd` eski adı da tanır ve siler. Kayıt: `results/*-service-rename.txt`.
- 2026-11-13 · Exe adı `dpitool.exe` → `yolacdpi.exe` (kullanıcı isteği). Servis eski exe ile kaldırılıp `app\yolacdpi.exe` ile yeniden kuruldu; `app\` içindeki eski `dpitool.*` silindi. Komut adı artık `yolacdpi`; `recover` eski `dpitool` sürecini ve servisini de tanır. Kayıt: `results/*-exe-rename.txt`.
- [x] 12. Tek tıkla kurulum yazıldı (DECISIONS K20): `yolacdpi setup --yes [--full] [--no-install]`, `yolacdpi diagnose --report`, `kurulum.cmd`. `StrategyFinder`'a `EarlyStop` ve seçmeli arama eklendi. `baslat.cmd`/`servis-kur.cmd` artık `auto` profilini tercih ediyor. Derleme 0/0. Değiştirmeyen denemeler: `--yes`'siz `setup` reddediyor; `diagnose` TT raporlarında doğru teşhis veriyor.
- [x] 13. `setup --yes` uçtan uca denendi (kullanıcı onayıyla, 2026-11-13 11:20–11:27, ~7 dk, kayıt `results/setup/20261113-112020-*`).
  - Teşhis: DNS (sinkhole 195.175.254.2) + SNI + QUIC engeli, IP engeli yok.
  - Arama dört TLS adayında durdu: split-1, split-sni ve disorder-sni 24/84, fake-md5sig 84/84 kusursuz. Seçilen QUIC qfake-6 (12/21), diğer adaylarla eşit.
  - Profil `auto`: dns=local, tls=fake-md5sig, quic=qfake-6. Bu, 8 Kasım'daki elle bulunan sonuçla aynı.
  - Servis `--profile auto`'ya çevrildi ve başladı. Doğrulama: hedefler önce 3/11 → sonra 11/11.
  - Yan bulgu: imgur.com artık TT'de engelsiz. wattpad.com ve pastebin.com listelerde olmadığı için engelli kalıyor (beklenen).

