# Karar defteri

Her kayıt: tarih · karar · gerekçe · durum (geçerli / değişti → hangi kayda).

## 2026-11-08 · K1 · Önce ölçüm, sonra motor seçimi
- **Karar:** Aşama 2 (GoodbyeDPI düzelt / zapret / sarmalayıcı) seçimi, Aşama 1'deki ham ISS (A) ve SplitCord açık (B) ölçümleri bitmeden yapılmaz.
- **Gerekçe:** Hipotezlerin (DNS, SNI-DPI, QUIC, IP engeli) her biri farklı çözüm ister; IP engeli DPI atlatmayla çözülmez.
- **Durum:** geçerli.

## 2026-11-08 · K2 · Ölçüm ve araç dili: C# / .NET 10 LTS
- **Karar:** `probe` ve sonraki `dpitool` C# ile, .NET 10 (LTS) hedefli. `global.json` ile SDK 10'a sabitlenir.
- **Gerekçe:** .NET 8 desteği 10.11.2026'da bitiyor (kullanıcı uyarısı). .NET `HttpClient` Windows 11'de yerleşik msquic ile HTTP/3 yapabildiği için ek kütüphane indirmeden QUIC ölçülebilir; makinedeki curl 8.21 (Schannel) HTTP/3 desteklemiyor, Python'da QUIC için pip paketi gerekir. Aynı ölçüm kodu strateji bulucunun doğrulama motoru olacak.
- **Durum:** geçerli.

## 2026-11-08 · K3 · Üçüncü taraf kaynaklar yalnızca okunur
- **Karar:** GoodbyeDPI-Turkey fork'u, SplitCord ve upstream GoodbyeDPI kaynakları `third_party_src/` altında tutulur; orada hiçbir şey derlenmez veya çalıştırılmaz. Fork ikilileri çalıştırılmaz.
- **Gerekçe:** Kullanıcı kuralı: üçüncü taraf ikililere güvenme; kaynak okunarak karar verilir.
- **Durum:** geçerli.

## 2026-11-08 · K4 · SplitCord'dan kod alınmaz
- **Karar:** SplitCord-Turkey AGPL-3.0. Ondan kod kopyalanmaz. Yalnızca yaklaşım fikir olarak alınır (aday strateji listesi + otomatik doğrulama + kalıcı kayıt) ve sıfırdan yazılır.
- **Gerekçe:** AGPL kodu almak bizim aracı da AGPL'ye bağlar. Lisans seçimini Aşama 4'te özgürce yapabilmek istiyoruz.
- **Durum:** geçerli.

## 2026-11-08 · K5 · Teşhis sonucu: DNS + SNI-DPI + QUIC, IP engeli yok
- **Bulgu:** `reports/DIAGNOSIS.md`. TT engelli adlarda (1) sistem DNS'te 195.175.254.2 sinkhole, (2) 8.8.8.8:53'ü düşürüyor, (3) SNI'ya göre RST enjekte ediyor, (4) QUIC Initial'ı cevapsız bırakıyor. IP engeli görülmedi.
- **Sonuç:** Çözüm iki parçalı olmalı: sistem geneli şifreli DNS + yalnız engelli adlara DPI atlatma (TCP ve UDP/QUIC). Aşama 2 kararı bunun üzerine verilecek.
- **Durum:** geçerli.

---
# Aşama 2 — Strateji kararı (2026-11-08)

**Seçim: b + c.** Motor zapret `winws`; üstünde kendi yazdığımız ince .NET 10 sarmalayıcı (strateji bulucu + ISS profilleri + DNS yönetimi). GoodbyeDPI (a) v1'de yok. Ayrıntılar K6–K11.

## K6 · DNS: Windows'un yerleşik DoH'u, sistem geneli
- **Karar:** Araç, ağ arayüzlerinin DNS'ini DoH destekli sağlayıcılara (varsayılan Cloudflare 1.1.1.1 / 1.0.0.1 + IPv6 karşılıkları, yedek Google ve Quad9) ayarlar ve Windows'un DoH yükseltmesini açar (`AutoUpgrade`, `AllowFallbackToUdp=false`). Uygulamadan önce mevcut ayarları dosyaya yedekler; `dns revert` ile aynen geri yükler. **Her uygulama/geri alma kullanıcı onayı ister** (sistem ayarı).
- **Gerekçe:**
  - Ölçüm, sistem DNS'inin (ve port 53'ün) engelli adlar için bozulduğunu gösterdi. DoH (1.1.1.1 ve 8.8.8.8, 443) araçsız ortamda doğru cevap verdi.
  - Resmi Discord ve Roblox kendi DoH'unu kullanmıyor, bu yüzden çözüm sistem genelinde olmalı.
  - Windows 11 bunu ek süreç olmadan yapıyor. DoH şablonları zaten kayıtlı, yalnızca etkin değil.
  - Tarayıcıların "otomatik güvenli DNS" ayarı, sistem DNS'i DoH destekli bir sağlayıcı olunca kendiliğinden DoH'a geçer.
- **IPv6 dikkat:** modem IPv6 DNS'i (fe80::1) de veriyor. Yalnızca IPv4 DNS değiştirilirse Windows IPv6 üzerinden sahte cevap alabilir, bu yüzden ikisi birden ayarlanır.
- **Reddedilenler:**
  - GoodbyeDPI `--dns-addr 77.88.8.8:1253`: şifresiz, tek yabancı sunucuya ve standart dışı bir porta bağlı. TT kapatırsa her şey bozulur.
  - Kendi yerel DoH köprümüz (127.0.0.1:53): daha esnek (DoT/DoQ, çoklu yedek) ama bir süreç daha demek. Windows DoH bir ISS'te engellenirse **v2 seçeneği** olarak tutuluyor.
- **Sınır:** Bir ISS DoH sağlayıcılarının IP'lerini engellerse bu yöntem orada çalışmaz. O zaman sağlayıcı değiştirilir (profilde ayar) ya da v2 köprüsüne geçilir.

## K7 · DPI motoru: zapret `winws` (bol-van/zapret v72.13, MIT)
- **Karar:** v1'in tek motoru `winws`. GoodbyeDPI v1'de yok, ama strateji dosyalarında `engine` alanı olduğu için sonradan eklenebilir.
- **Gerekçe:**
  - TT'de TCP (SNI → RST) ve QUIC (SNI → düşürme) engeli var. `winws` ikisine de desync uygulayabiliyor. GoodbyeDPI yalnızca TCP'ye uygulayabiliyor, QUIC'i ise sadece engelleyebiliyor.
  - Discord sesi için `--filter-l7=discord,stun` ile **yalnızca ses el sıkışmasına** dokunulabiliyor. GoodbyeDPI'da UDP desteği yok.
  - `--hostlist` ve `--new` profilleriyle protokol/alan adı başına ayrı strateji tanımlanabiliyor.
  - `winws` bu ağda zaten çalıştığı görüldü (koşu B, TLS 5/5).
- **Kaynak:** Yalnızca resmi GitHub release'i (`zapret-v72.13.zip`). SHA256, GitHub'ın varlık özeti ve release'teki `sha256sum.txt` ile karşılaştırılır; `WinDivert64.sys`'nin Authenticode imzası kontrol edilir. İndirmeden önce onay alınır.
- **Not:** `winws.exe`, `cygwin1.dll` (LGPLv3) ve WinDivert'e (LGPLv3/GPLv2) bağımlı. Lisans metinleri Aşama 4'te pakete eklenecek.

## K8 · Yalnızca engelli adlara uygula (hostlist)
- **Karar:** TCP/TLS ve QUIC desync'i yalnızca `config/lists/*.txt` hostlist'lerindeki adlara uygulanır (discord, roblox, kullanıcı listesi). Varsayılan olarak tüm trafiğe uygulanmaz.
- **Gerekçe:** TT engeli SNI'ya göre, yani hostlist yeterli. Engelsiz sitelere dokunmamak, GoodbyeDPI'ın "her siteye uygula" kaynaklı olası yan etkilerini (H1) ortadan kaldırır.
- **Seçenek:** Listede olmayan engelli siteler için `--hostlist-auto` (otomatik öğrenme). v1'de kapalı. SplitCord'un kaynak notu bu bayrakla sorun yaşandığını söylüyor, önce ölçülecek.

## K9 · Strateji bulucu ve ISS profilleri
- **Karar:** `config/strategies/winws.json` içinde sıralı aday stratejiler var. `find` komutu her adayı başlatır, aynı probe ile hedef ve kontrol alanlarını ölçer ve puanlar:
  - hedef başarı oranı
  - kontrol alanlarında bozulma varsa ceza
  - beraberlikte listedeki sıra (daha basit/az riskli olan önce)

  En iyisi kaydedilir. TCP ve QUIC için ayrı ayrı seçilir.
- **ISS profilleri** (`config/profiles/*.json`): bilinen çalışan strateji + DNS sağlayıcısı + listeler. **Yalnızca ölçülmüş profil yazılır.** v1'de yalnızca `turktelekom.json` doğrulanmış olacak. Turkcell/Superonline/Vodafone için uydurma profil yazılmaz; oralarda `find` çalıştırılır, arkadaşlarının sonuçlarıyla profil eklenir.
- **ISS tespiti:** Dışarıya ASN sorgusu yapılmaz (gizlilik). Kullanıcı profili seçer veya `find` çalıştırır. İpucu olarak sinkhole IP'si gösterilir (TT: 195.175.254.2).
- **Discord ses:** probe ses sunucusunu otomatik test edemiyor. Ses profili (`--filter-udp=50000-65535 --filter-l7=discord,stun`) bir anahtar olarak var. Önce kapalıyken resmi uygulamada denenir, ses çalışmazsa açılır. Karar ölçümle verilir.

## K10 · Mimari ve teknoloji
- **.NET 10 konsol uygulaması** (`dpitool`). Kod yapısı:
  - `src/DpiTool.Core`: probe, DNS yönetimi, motor süreç yönetimi, strateji/profil okuma
  - `src/DpiTool.Cli`: komutlar
  - Mevcut `probe/` kodu Core'a taşınır.
- **Komutlar:** `probe`, `find`, `run --profile X`, `stop`, `status`, `dns status|apply|revert`. `run`/`find`/`dns apply` yönetici ister; `probe` ve `status` istemez.
- `winws` v1'de **alt süreç** olarak çalışır (araç kapanınca durur). Kalıcı servis kurulumu en sonda, ayrıca onaylı.
- **Çakışma koruması:** araç başlamadan önce başka bir WinDivert kullanıcısını (SplitCord servisi, winws, goodbyedpi) tespit eder ve **çalışmayı reddeder**; başka bir aracı kendiliğinden durdurmaz.
- **Dağıtım:** self-contained tek dosya, kullanıcıda .NET kurulu olması gerekmez. Motor ikilileri ayrı `engines/` klasöründe, config dosyaları koddan ayrı.
- Araç yalnızca bu makinenin trafiğini etkiler. Ağ paylaşımı ve yönlendirme yok (winws de desteklemiyor).

## K12 · zapret v72.13 ikilileri kabul edildi (2026-11-08, kullanıcı onayıyla)
- **Doğrulananlar:**
  - `zapret-v72.13.zip` SHA256 `c493e33a…2e0c` = GitHub varlık özeti.
  - `binaries/windows-x86_64/*` dosyalarının 7'si de release `sha256sum.txt` ile eşleşiyor (`sha256sum.txt`'in kendisi de GitHub özetiyle aynı).
  - `WinDivert64.sys` (SHA256 `8da08533…ddc2`, 94.144 B): geçerli Authenticode, imzalayan `成都密思听科技有限公司` (Sectigo Public Code Signing CA EV R36), zaman damgalı.
  - Aynı dosya SplitCord tarafından şu an çekirdeğe yüklü, yani Windows 11 sürücü imza politikasını geçiyor.
- **Doğrulanamayan:** basil00/WinDivert 2.2.2-A resmi dağıtımıyla bayt bayt karşılaştırma. Defender o ZIP'i `Misleading:Win32/Malgent!AMTB` olarak silip okumayı engelledi; Defender ayarına dokunulmadı.
- **Not:** Defender'ın WinDivert'i işaretlemesi README'de uyarı olarak yer alacak (Aşama 4).
- Kullanıcı ayrıca `winws.exe`, `cygwin1.dll`, `WinDivert.dll` imzasız (zapret bunları imzalamıyor). Güven zinciri yalnızca release hash'i.

## K11 · Reddedilen: GoodbyeDPI'ı düzeltmek (a) tek başına
- **Gerekçe:** DNS'i yalnız kırılgan bir yolla çözüyor (K6), UDP/QUIC desync'i ve Discord sesi desteği yok (K7). Hostlist desteği (`--blacklist`) var ama bu tek başına yetmiyor.
- **Ne zaman dönülür:** Bir ISS'te `winws` hiç çalışmaz ama GoodbyeDPI çalışırsa. Bunun için Aşama 3'te upstream resmi ikiliyle bir karşılaştırma ölçümü yapılacak (DIAGNOSIS §4.2-1).

## K13 · TT profili: tls=`fake-md5sig`, quic=`qfake-6` (2026-11-08, `find` ölçümü)
- **Ölçüm:** `dpitool find`, 14 hedef/engelli ad × 3 deneme × (TLS + HTTP) = 84 deneme; kontrol: google, cloudflare. SplitCord servisi bu sırada durduruldu (18:17–18:25), sonra geri başlatıldı. Kayıt: `results/find/20261108-181734-find.log`.
- **TLS:** sahte paket yöntemleri çalışıyor, bölme yöntemleri çalışmıyor.
  - `fake-md5sig`, `fake-ttl3`, `fake-split-md5sig`, `fake-google-ttl3`: **84/84**, kontrol hatası 0.
  - `fake-autottl`: 80/84.
  - `fake-badseq` ve `fake-disorder-badseq`: 18/84 (badseq bağlantıyı bozuyor).
  - `split-1`, `split-sni`, `disorder-sni`: 24/84, yani hiç etkisiz; zaten engelsiz olan adlar geçti.
  - Yorum: TT'nin DPI'ı TCP parçalarını birleştiriyor. Yalnız sahte ClientHello kandırıyor (H4 için ipucu: eski GoodbyeDPI'ın parçalama ağırlıklı ayarları bu yüzden zayıflamış olabilir; doğrulanmadı).
- **Seçim:** eşitlikte listede ilk olan `fake-md5sig`. TTL'e bağlı değil, yani hat uzunluğu değişse de çalışmaya devam eder.
  - Yedekler profilde not olarak duruyor: önce `fake-ttl3` (SplitCord'un kullandığıyla aynı yöntem), sonra `fake-split-md5sig`.
- **QUIC:** desync yokken 3/21; `qfake-6`, `qfake-google-6` ve `qfake-ttl3` ile 12/21 (eşit, ilk olan seçildi).
  - h3 sunan adların hepsi (discord.com, cdn/media.discordapp, discordapp.com) 3/3 geçiyor.
  - Kalan 9 başarısızlık h3 sunmayan adlarda: gateway.discord.gg, discord.gg, pastebin.com. Bu adlarda kontrol isteği de aynı hızlı hatayı alıyor, yani sebep DPI değil.
- **Profil `verified: null` kalıyor:** resmi Discord uygulaması (ses dahil) ve Roblox elle doğrulanınca tarih yazılacak.

## K14 · DNS: Windows DoH yerine yerel DoH yönlendirici (kullanıcı onayladı 2026-11-08; K6'nın v2 seçeneği, şimdi varsayılan)
- **Bulgu:** Test oturumunda Windows DoH sistem çözücüsünü düzeltti ve probe'da DNS sonuçları `aynı` çıktı. Ama Discord masaüstü (Electron) kendi DNS istemcisiyle arayüzde tanımlı sunucuya (1.1.1.1:53) **düz UDP** soruyor. TT engelli adlarda bu sorguyu cevapsız bırakıyor; her yeni engelli ad yaklaşık 10 sn zaman aşımı yiyor, sonra sistem çözücüsüne düşüyor. Sonuç: açılış ~23 sn (normali ~2 sn).
- **Öneri:** `dpitool` içinde küçük bir yerel DNS yönlendirici.
  - 127.0.0.1:53 ve ::1:53 üzerinde UDP + TCP dinler, sorguları RFC 8484 DoH ile (IP adresiyle: 1.1.1.1, 8.8.8.8) iletir.
  - `run` başlarken arayüz DNS'i 127.0.0.1 / ::1 olur, durunca yedekten geri alınır.
  - İkincil sunucu 1.1.1.1 (düz) olarak eklenir. Yönlendirici çökerse yalnız engelli adlar yavaşlar, internet kesilmez.
  - Böylece her uygulama, kendi DNS istemcisini kullananlar da, şifreli DNS alır.
- **Alternatifler:**
  - Discord'u başka bir yolla zorlamak: Electron'da güvenli DNS bayrağı resmi uygulamada ayarlanamıyor.
  - TT'nin 53 müdahalesine winws ile çare: yok, çünkü cevap hiç gelmiyor.
- **Uygulama:** `src/DpiTool.Core/Dns/DohForwarder.cs`.
  - UDP + TCP, 127.0.0.1 ve ::1; yalnız loopback, dışarıya açık değil.
  - RFC 8484 POST, sorgu kimliği 0. Sunuculara IP ile bağlanılıyor (1.1.1.1 → 1.0.0.1 → v6); biri cevap vermezse sıradaki deneniyor.
  - TTL'e uyan önbellek.
  - UDP sınırını aşan cevaplar TC bitiyle kesiliyor, istemci TCP ile yeniden soruyor.
  - Sunuculara ulaşılamazsa SERVFAIL dönülüyor.
  - Sistem DNS'i değiştirilmeden önce kendi kendini deniyor; deneme başarısızsa DNS'e dokunulmuyor.
- **`run` (dnsMode=local) yaşam döngüsü:** winws → yönlendirici → kendi kendine deneme → `ApplyLocal` (yedek alınır).
  - Kapanış: Ctrl+C, `dpitool stop`, pencereyi kapatma (SIGHUP'ta eşzamanlı) ya da oturum kapanışı. Hepsi aynı geri alma yolundan geçiyor.
  - Önceki bir oturumdan yedek kalmışsa `run` başlamıyor.
- **Ölçüm (sistem DNS'ine dokunmadan, `dns serve --port 15353`):**
  - discord.com 13 ms; önbellekten 0 ms.
  - gateway.discord.gg ve www.roblox.com 6–7 ms, gerçek IP'ler döndü.
  - IPv6 ::1 çalışıyor. TCP çalışıyor.
  - TXT google.com: EDNS'siz UDP'de TC=1, EDNS 4096 ile ve TCP'de 1176 B tam cevap.
  - NXDOMAIN doğru dönüyor. 10 farklı ad toplam 89 ms, 0 hata.
- **Oyunlara etkisi (beklenen; elle doğrulanacak):**
  - DNS yalnız bağlantı kurulurken kullanılıyor, oyun içi trafik (UDP, IP'ye doğrudan) yönlendiriciden geçmiyor. Bu yüzden ping'i etkilemesi beklenmiyor.
  - İlk çözümleme ISS DNS'ine göre birkaç ms yavaş olabilir, sonrası önbellekten geliyor.
  - Bilinmeyen: coğrafi DNS kullanan oyunlarda Cloudflare farklı bir sunucu döndürebilir. Elle testte bakılacak.

## K15 · Windows servisi + kurtarma komutu (kullanıcı isteği 2026-11-08; kurulum ayrıca onaylı)
- **Ne:** `dpitool service install|start|stop|update|uninstall|status` ve `dpitool recover [--yes] [--splitcord-auto]`. Çift tıklama dosyaları: `servis-kur.cmd`, `servis-kaldir.cmd`, `kurtar.cmd`; `baslat.cmd` / `durdur.cmd` servis kuruluysa servisi başlatıp durdurur.
- **Nasıl:** SCM'ye doğrudan advapi32 ile bağlanılır (`WinService.cs`), ek NuGet paketi yok (dış indirme yok). Konsol `run` ile servis aynı oturum sınıfını kullanır (`RunSession.cs`), yani geri alma yolu tek.
- **Exe yeri:** `install` derleme çıktısını `app\` klasörüne kopyalar, servis oradan çalışır. Böylece servis çalışırken yeniden derleme mümkün olur; yeni derleme `service update --yes` ile geçer.
- **Başlangıç:** `start= auto`, LocalSystem. Açılışta ağ hazır değilse yönlendirici DoH'a ulaşana kadar 5 sn arayla dener; o zamana dek sistem DNS'i değişmez. Önceki oturum düzgün kapanmadıysa (elektrik kesintisi, çökme) kalan yedek önce geri yüklenir, sonra yeniden uygulanır.
- **Kapanış:** STOP ve SHUTDOWN'da DNS geri alınır. Kapanışta yetişmezse bir sonraki açılış düzeltir.
- **Hata davranışı:** Yapılandırma, çakışma (SplitCord vb.), hash hatası ya da hemen kapanan winws durumunda servis hata koduyla "durdu" der ve yeniden denemez (sonsuz döngü yok). Çalışırken winws kapanırsa ya da beklenmedik bir hata olursa süreç durum bildirmeden çıkar; SCM bunu çökme sayar ve 5 sn / 30 sn / 60 sn sonra yeniden başlatır (sayaç 1 günde sıfırlanır).
- **Kurtarma (`recover`):** `--yes` olmadan yalnızca planı gösterir. Adımları sırayla dener, biri başarısız olsa da devam eder:
  - servisi durdurur ve siler;
  - dpitool süreçlerini ve yalnızca bu klasördeki winws'i kapatır (SplitCord'unkine dokunmaz);
  - DNS'i yedekten geri yükler;
  - hâlâ 127.0.0.1/::1 gösteren arayüzleri DHCP'ye döndürür;
  - başka kullanıcı yoksa WinDivert sürücüsünü durdurur;
  - durum dosyalarını siler;
  - `--splitcord-auto` verilirse SplitCord'u yeniden Otomatik başlatmaya alır.
- **Kurtarma yedeği:** `kurtar.cmd`, exe çalışmazsa Windows komutlarıyla (`sc delete`, `Set-DnsClientServerAddress -ResetServerAddresses`) aynı işi yapar.
- **Bilinen sınır:** Servis yalnızca açılışta varolan bağlı arayüzlerin DNS'ini değiştirir; sonradan bağlanan yeni bir ağ bağdaştırıcısı kapsanmaz. Çakışma yalnızca başlangıçta denetlenir (periyodik uyarı hâlâ yapılacak).

> Not: K16–K19 macOS oturumuna ayrıldı (o oturum Mac kararlarını oradan numaralandırıyor). Windows kararları K20'den devam eder.

## K20 · Tek tıkla kurulum: `setup` / `kurulum.cmd` (kullanıcı isteği 2026-11-13)
- **Amaç:** Farklı ISS'lerde kullanıcının elle `probe`/`find`/profil/servis adımlarını yapmasına gerek kalmasın.
- **Akış:**
  1. Kendi servisimiz çalışıyorsa ölçüm için geçici durdurulur. Başka bir DPI aracı varsa reddedilir (onları kendiliğinden durdurmayız).
  2. Ham probe çalışır (DNS dahil, 3 deneme).
  3. Teşhis yapılır: DNS / SNI / QUIC / IP engeli, kontrol sitelerinin durumu ve DoH erişimi. Kontrol siteleri de bozuksa durur (genel bağlantı sorunu). Hiç engel yoksa kurmaz.
  4. Strateji araması yalnızca gerekene yapılır. SNI engeli varsa TLS adayları, QUIC engeli varsa QUIC adayları denenir. `EarlyStop` ile ilk kusursuz adayda (hedeflerin hepsi açık, kontrol hatası 0) durulur. Katalog "önce az müdahaleli" sıralı olduğu için en sade çalışan yöntem seçilir. `--full` ile tüm adaylar denenir.
  5. `config/profiles/auto.json` yazılır. DNS modu: DNS engeli varsa ve DoH erişilebiliyorsa `local`, yoksa `none`. DoH sunucusu Cloudflare'e erişilebiliyorsa Cloudflare, değilse Google. Listeler `config/lists/*.txt`'in tümü.
  6. Servis kurulur ya da `sc config binPath` ile `--profile auto`'ya çevrilir, sonra başlatılır.
  7. Aynı ölçüm servis çalışırken tekrarlanır. Önce/sonra özeti yalnızca `target` grubunu sayar; `blocked` örnekleri listelerde olmadığı için teşhis amaçlıdır.
- **Geri dönüş:** Yeni ayar uygulanmadan önce hata ya da iptal olursa eski binPath geri yazılır ve servis eski haliyle başlatılır. Uygulandıktan sonra geri almak için `kurtar.cmd`.
- **`diagnose --report`:** Kayıtlı bir probe JSON'u üzerinde aynı karar mantığını çalıştırır, sistemi değiştirmez. TT raporlarıyla denendi:
  - ham ölçüm → DNS + SNI + QUIC, dns=local;
  - araç açıkken → yalnızca `blocked` örneklerinde SNI kalıyor (beklenen).
- **Sınırlar:**
  - Strateji kataloğu hâlâ TT'ye göre (10 TLS, 3 QUIC). Başka ISS'ler için genişletilmeli (sıradaki adım).
  - `auto.json` makineye özgü olduğu için git dışında.
  - Gerçek uçtan uca deneme henüz yapılmadı.

