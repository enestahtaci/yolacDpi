# Teşhis raporu (Aşama 1)

Tarih: 2026-11-08 · ISS: Türk Telekom · Makine: Windows 11 · Ölçüm aracı: `probe/` (dpiprobe, .NET 10)

> Durum: Aşama 1 tamam. §1–2 kaynak koddan, §3–4 üç ölçüm koşusundan (`results/`).

## Kısa sonuç
Türk Telekom'da **üç ayrı engel katmanı** aynı anda var ve hepsi ölçümle görüldü:
1. **DNS sahteciliği:** modemin DNS'i (TT) engelli 10 alan adının hepsi için aynı IP'yi, `195.175.254.2`'yi döndürüyor.
2. **Port 53 müdahalesi:** 8.8.8.8'e giden *düz* DNS sorgusu engelli adlar için cevapsız kalıyor, engelsiz adlar için cevap geliyor. Yani "DNS'i 8.8.8.8 yap" çözmüyor. Şifreli DNS (DoH, 443) ve Yandex 77.88.8.8:**1253** ise doğru cevap veriyor.
3. **SNI tabanlı DPI:** doğru IP'ye bile bağlansan, ClientHello'da engelli ad görülünce **araya enjekte edilen TCP RST** geliyor. Aynı IP'ye zararsız adla bağlanınca TLS sorunsuz tamamlanıyor. QUIC'te de aynı mantıkla engelli adın Initial paketi cevapsız bırakılıyor.

Hiçbir test edilen alan adında **IP engeli yok**. SplitCord'un winws'i (3) numarayı çözüyor ama (1)'e dokunmuyor. Bu yüzden resmi Discord uygulaması ve tarayıcı, SplitCord açıkken bile sahte IP'ye gidiyor.

---

## 1. GoodbyeDPI-Turkey: alternatif 4 ve 5

### 1.1 Fork'un motoru upstream ile aynı
`cagritaskn/GoodbyeDPI-Turkey` `src/` klasörü, upstream `ValdikSS/GoodbyeDPI` master'ı ile **işlevsel olarak aynı** (CR/LF ve yorumlar hariç tek fark bir yardım metnindeki `\n`). Upstream'in 0.2.3rc3 etiketinden sonra eklenen `--fake-with-sni` ve 1420 baytlık fake paket desteği her ikisinde de var. Yani fork'un tüm katkısı **hazır script'ler + Türkçe README**. Elimdeki ikilinin bu kaynaktan derlenip derlenmediğini bilmiyorum; fork release'inin hash'i ile karşılaştırılarak öğrenilir (fork ikilisi çalıştırılmadı).

### 1.2 Script'ler (kullanıcının kullandıkları "superonline" varyantları)

| | Alternatif 4 | Alternatif 5 |
|---|---|---|
| Dosya | `service_install_dnsredir_turkey_alternative4_superonline.cmd` | `…alternative5_superonline.cmd` |
| Mod | `-5` | `-9` |
| DNS | `--dns-addr 77.88.8.8 --dns-port 1253 --dnsv6-addr 2a02:6b8::feed:0ff --dnsv6-port 1253` | aynı |
| Kurulum | `sc create "GoodbyeDPI" … start= auto` (servis) | aynı |

Not: Kullanıcı Türk Telekom'da ama "superonline" adlı script'leri kullanıyor; Türk Telekom için ayrı varyant yok (`service_install_dnsredir_turkey.cmd` = `-5 --set-ttl 5` + aynı DNS).

### 1.3 Bayrak bayrak (kaynak: `src/goodbyedpi.c` modeset tanımları ve `--help`)

`-5` = `-f 2 -e 2 --auto-ttl --reverse-frag --max-payload` (ayrıca `-k 2 -n`: kaynakta `do_fragment_http_persistent(_nowait)=1`)
`-9` = `-f 2 -e 2 --wrong-seq --wrong-chksum --reverse-frag --max-payload -q` (aynı `-k`/`-n` dahil)

| Bayrak | Ne yapar | -5 | -9 |
|---|---|:-:|:-:|
| `-f 2` | HTTP (80) isteğinin ilk TCP segmentini 2 baytta böler | ✓ | ✓ |
| `-k 2 -n` | HTTP keep-alive isteklerini de böler; ilk segmentin ACK'ini beklemez | ✓ | ✓ |
| `-e 2` | HTTPS (443) TLS ClientHello'yu ilk 2 bayttan böler → SNI tek pakette görünmez | ✓ | ✓ |
| `--native-frag` | Bölmeyi TCP pencere boyutunu küçültmeden, gerçek ayrı paketlerle yapar | ✓ | ✓ |
| `--reverse-frag` | Parçaları **ters sırada** gönderir (DPI'ın birleştirmesini zorlaştırır) | ✓ | ✓ |
| Fake Request Mode | Gerçek ClientHello'dan önce **sahte** bir istek gönderir; DPI sahteyi görür, sunucu onu atar | ✓ | ✓ |
| `--auto-ttl` (1-4-10) | Sahte paketin TTL'ini sunucuya olan hop mesafesine göre azaltır → sahte paket DPI'a ulaşır ama sunucuya varmadan ölür. Varsayılan `--min-ttl 3`. Yardım metni: "DANGEROUS! May break websites" | ✓ | – |
| `--wrong-seq` | Sahte paketi geçmişte kalan SEQ/ACK ile gönderir → sunucu yok sayar | – | ✓ |
| `--wrong-chksum` | Sahte paketi bozuk TCP checksum ile gönderir → sunucu atar ("bazı router'larda çalışmayabilir") | – | ✓ |
| `--max-payload 1200` | 1200 bayttan büyük yük taşıyan paketleri işlemez (CPU tasarrufu; kurulmuş akışlara dokunmaz) | ✓ | ✓ |
| `-q` | QUIC/HTTP3'ü engeller (UDP 443, ≥1200 B, long header Initial paketlerini düşürür) → tarayıcı TCP'ye düşer | – | ✓ |
| `--dns-addr/--dns-port` | Giden **düz UDP** DNS sorgularını (port 53) Yandex 77.88.8.8:**1253**'e yönlendirir, cevabı geri çevirir. Şifresiz. | ✓ | ✓ |

**Ne yok:** `--blacklist` yok → tüm 80/443 trafiğine (her siteye) uygulanıyor. UDP desteği yok → Discord ses (UDP 50000-65535) ve QUIC'e hiçbir atlatma uygulanmıyor; `-9` QUIC'i sadece düşürüyor.

**İkisi arasındaki tek fark:** sahte paketi "geçersiz kılma" yöntemi (`-5`: düşük TTL; `-9`: yanlış SEQ + yanlış checksum) ve `-9`'un QUIC'i engellemesi.

### 1.4 Belirtilerle ilişkisi (hipotez, ölçümle doğrulanacak)
- **Yarım yükleme / yenileyince açılma:** `--auto-ttl` sahte paketi yanlış hesaplarsa (ör. TTL hop sayısı değişir, ISS ara cihazı TTL'i yeniden yazar) sahte paket sunucuya ulaşır → bağlantı bozulur; her yenilemede farklı CDN IP'si/yol olduğu için **bazen** çalışır. `-9`'da `--wrong-chksum` ISS cihazı checksum'ı düzeltirse/düşürürse benzer etki. Tüm sitelere uygulandığı için engelsiz siteler de etkilenir.
- **`-5` ile QUIC açık:** engelli bir sitenin QUIC (UDP) denemesi DPI'a takılır → tarayıcı zaman aşımından sonra TCP'ye düşer → ilk yükleme takılır, yenileme açar.
- **DNS:** Yandex'in 1253 portu çalışmayı bırakırsa veya ISS bu yolu bozarsa tüm çözümleme etkilenir. Ölçümde ayrıca test ediliyor (`udp1253_yandex_ips` sütunu).

---

## 2. SplitCord-Turkey ne yapıyor (kaynak: `cagritaskn/SplitCord-Turkey` 1.0.4, lisans **AGPL-3.0**)

- **Kendisi bir Discord istemcisi:** Electron uygulaması, discord.com/app'i kendi penceresinde açıyor. **Resmi Discord uygulaması değil.** Kendi içinde Chromium'un DoH'unu açıyor (`secureDnsMode: 'secure'`, ilk DoH sağlayıcı) — yani SplitCord penceresi DNS engelinden etkilenmez, ama **resmi Discord uygulaması ve tarayıcı sistemin DNS'ini kullanır**.
- **Arka plan servisi** (`SplitCordDpiService`, .NET 8, SYSTEM, otomatik başlangıç, çökünce yeniden başlatma). Yerel HTTP API ile istemciyle konuşur. İçinde motorlar: ByeDPI (yalnız kendi SOCKS proxy'si), GoodbyeDPI, zapret `winws`, zapret2 `winws2`; DNS için dnsproxy/nextdns ve yerel şifreli DNS köprüsü (127.0.0.1:53535, yalnız kendi bileşenleri için).
- **Strateji seçimi:** Her motor için sabit bir aday listesi var; sırayla winws başlatılıp `https://discord.com/app`'e 12 sn içinde ulaşılıyor mu diye bakılıyor, ilk çalışan kaydediliyor. Sadece Discord test ediliyor — **Roblox ve diğer siteler için doğrulama yok.**
- **Şu an aktif:** `winws --wf-tcp=80,443 --wf-udp=443,50000-65535 --dpi-desync=fake --dpi-desync-ttl=3 --hostlist-exclude=<SplitCord dışlama listesi>` → her siteye (dışlama listesindeki bankalar/Google/Microsoft vb. hariç) TCP ve UDP 443 + 50000-65535'te sahte paket (TTL 3). Ayrıca bir "UDP eşlik" süreci tasarımı var (`fake ttl=4`, yalnız UDP). Kaynak notuna göre `--hostlist-auto` ile birlikte kullanım tüm adayları bozmuş, kaldırılmış.
- **Bizim için çıkarım:** zapret `winws` + UDP desync bu ağda Discord için çalışıyor görünüyor (servis `ZapretVerified=true`). SplitCord AGPL olduğu için kodu kopyalanmayacak; yalnızca yaklaşım (aday listesi + otomatik doğrulama) fikir olarak alınır ve sıfırdan yazılır.

---

## 3. Ölçüm sonuçları

### 3.1 Yöntem (`probe/`, `config/domains.txt`)
Her alan adı için:
- 5 DNS yolu: sistem (modem 192.168.1.1), DoH Cloudflare `1.1.1.1`, DoH Google `8.8.8.8` (ikisi de IP ile, SNI'sız), düz UDP `8.8.8.8:53`, düz UDP `77.88.8.8:1253` (GoodbyeDPI'ın kullandığı yol).
- Her çözümleyicinin verdiği IP'ye gerçek adla TLS; sertifika adı tutuyor mu (sahte IP tespiti).
- DoH IP'sine 5× TLS (gerçek SNI), 2× TLS (kontrol SNI `example.com`), 5× HTTPS GET (gövde tam mı), 3× QUIC (gerçek SNI) + 1× QUIC (kontrol SNI).
- Ayrıca genel UDP erişimi için STUN (Google, Cloudflare).

Koşular (hepsi 2026-11-08):

| Koşu | Durum | Dosya |
|---|---|---|
| B | SplitCord servisi + winws açık | `results/20261108-150922-B-splitcord.*` |
| A | Hiçbir DPI aracı yok (SplitCord servisi geçici durduruldu, sonra geri başlatıldı) | `results/20261108-151357-A-ham.*` |
| A2 | A'nın tekrarı (winws hâlâ kapalıyken), sinkhole tespitli sınıflandırıcıyla | `results/20261108-151824-A2-ham-tekrar.*` |

### 3.2 Karşılaştırma tablosu
TLS/HTTP = 5 denemeden kaçı başarılı. "ctrl" = aynı IP'ye zararsız SNI ile TLS (2'de kaç cevap). QUIC = 3'te kaç.

| Alan adı | Sistem DNS | A: TLS | A: ctrl | A: QUIC | A sonucu | B: TLS | B: HTTP | B: QUIC |
|---|---|:-:|:-:|:-:|---|:-:|:-:|:-:|
| discord.com | **195.175.254.2** | 0/5 RST | 2/2 | 0/3 (ctrl ✓) | DNS + SNI-DPI + QUIC | 5/5 | 5/5 | 3/3 |
| gateway.discord.gg | **195.175.254.2** | 0/5 RST | 2/2 | 0/3 (ctrl ✓) | DNS + SNI-DPI + QUIC | 5/5 | 4/5 | sunucu h3 yok |
| cdn.discordapp.com | **195.175.254.2** | 0/5 RST | 2/2 | 0/3 (ctrl ✓) | DNS + SNI-DPI + QUIC | 5/5 | 5/5 | 3/3 |
| discordapp.com | **195.175.254.2** | 0/5 RST | 2/2 | 0/3 (ctrl ✓) | DNS + SNI-DPI + QUIC | 5/5 | 5/5 | 3/3 |
| discord.gg | **195.175.254.2** | 0/5 RST | 2/2 | 0/3 (ctrl ✓) | DNS + SNI-DPI + QUIC | 5/5 | 5/5 | sunucu h3 yok |
| media.discordapp.net | doğru | 5/5 | 2/2 | 3/3 | sorunsuz | 5/5 | 5/5 | 3/3 |
| roblox.com | **195.175.254.2** | 0/5 RST | 2/2 | QUIC yok | DNS + SNI-DPI | 5/5 | 5/5 | – |
| www.roblox.com | **195.175.254.2** | 0/5 RST | 2/2 | QUIC yok | DNS + SNI-DPI | 5/5 | 5/5 | – |
| apis.roblox.com | **195.175.254.2** | 0/5 RST | 2/2 | QUIC yok | DNS + SNI-DPI | 5/5 | 5/5 | – |
| tr.rbxcdn.com / c0.rbxcdn.com | doğru (TT içi Akamai) | 5/5 | 2/2 | QUIC yok | sorunsuz | 5/5 | 5/5 | – |
| wattpad.com | **195.175.254.2** | 0/5 RST | 2/2 | QUIC yok | DNS + SNI-DPI | 5/5 | 5/5 | – |
| pastebin.com | **195.175.254.2** | 0/5 RST | 2/2 | 0/3 (ctrl ✓) | DNS + SNI-DPI + QUIC | 5/5 | 5/5 | – |
| imgur.com | doğru | 5/5 | 2/2 | QUIC yok | **sorunsuz** (artık engelli değil) | 5/5 | 5/5 | – |
| www.google.com (kontrol) | doğru | 5/5 | 2/2 | test edilemedi* | sorunsuz | 5/5 | 5/5 | * |
| www.cloudflare.com (kontrol) | doğru | 5/5 | 2/2 | 3/3 | sorunsuz | 5/5 | 5/5 | 3/3 |

\* Google, msquic istemcisini hem gerçek hem kontrol SNI'da ~18 ms'de "protocol error" ile reddediyor (A ve B'de aynı). Bu bir engel değil, istemci uyumsuzluğu. Tarayıcıların QUIC'i ile aynı olmayabilir.
`rbxcdn.com` kökünün hiçbir çözümleyicide A kaydı yok, listeden çıkarıldı.

### 3.3 Ayrıntılar (ham veriden)
- **RST enjeksiyonu:** discord.com'da kontrol TLS ~14 ms'de tamamlanıyor (TCP + 1 tur). Gerçek SNI'da RST ~7-8 ms'de, yani TCP kurulur kurulmaz, sunucu cevabından *önce* geliyor. Roblox'ta da aynı: kontrol ~100 ms, RST ~55 ms. RST'yi sunucu değil, aradaki cihaz gönderiyor.
- **DNS yolları (A):** engelli 10 adın hepsi için:
  - sistem DNS = 195.175.254.2
  - `8.8.8.8:53` zaman aşımı
  - DoH Cloudflare ve Google = doğru IP (sertifika adı tutuyor)
  - `77.88.8.8:1253` = doğru IP

  Engelsiz adlarda `8.8.8.8:53` normal cevap veriyor. Yani TT 53. portu yakalıyor ve engelli adlar için cevabı düşürüyor.
- **HTTP:** SNI geçince 5/5 tam gövde. B'de 80 HTTPS denemesinden yalnızca 1'i (gateway.discord.gg, 1/5) başarısız oldu. Yarım kalan gövde hiç görülmedi.
- **UDP:** STUN Google ve Cloudflare'e araçsız da açık. Genel UDP engeli yok.
- **Windows/tarayıcı DNS:** Windows'ta DoH şablonları kayıtlı ama hiçbir arayüzde etkin değil (sistem DNS sinkhole döndürüyor). Edge/Brave "Güvenli DNS" varsayılanda; sistem DNS'i DoH desteklemediği için fiilen kapalı.

### 3.4 Ölçülmeyen / bilinmeyenler
- **IPv6:** makinede genel IPv6 adresi var (`2a00:1d34:…`), ama probe yalnız IPv4 ölçtü. TT'nin IPv6'da aynı DPI'ı yapıp yapmadığını bilmiyorum; probe'a IPv6 eklenerek öğrenilir.
- **Discord ses (UDP 50000-65535) ve Roblox oyun sunucuları (UDP):** sunucu adresleri oturum açmadan bilinemiyor. Gerçek uygulamada elle test edilmeli. Roblox bu makinede kurulu değil.
- **GoodbyeDPI `-5`/`-9` bugün işe yarıyor mu:** ölçülmedi. Fork ikilisini çalıştırmadık; upstream resmi ikiliyle Aşama 3'te ölçülebilir.
- İlk B koşusunda (JSON hatası yüzünden kaydı kayboldu) discord.com bir kez "DNS engeli yok" görünmüştü. Sonraki 3 koşuda hep sinkhole döndü. Sebebini bilmiyorum (Windows DNS önbelleği olabilir).

## 4. Hipotez eşleştirmesi

| # | Hipotez | Karar | Kanıt / eksik |
|---|---|---|---|
| 1 | Tüm HTTPS'e parçalama uygulanması yarım yüklemeye yol açıyor | **Belirsiz, kısmen destekleniyor (dolaylı)** | `-5`/`-9`'da `--blacklist` yok, her siteye uygulanıyor (kaynak). GoodbyeDPI'ın kendi yardım metni `--auto-ttl` için "siteleri bozabilir" diyor. Ama TT'nin engeli SNI'ya göre olduğundan parçalama/fake engelsiz sitelere gereksiz. SplitCord'un tüm-trafik fake'i altında yarım gövde görmedik. GoodbyeDPI'ın kendisi ölçülmedi → upstream ikiliyle hostlistli/hostlistsiz karşılaştırma gerekli. |
| 2 | QUIC denemesi takılıyor, TCP'ye düşünce refresh gerekiyor | **Destekleniyor (mekanizma var)** | TT engelli adların QUIC Initial'ını cevapsız bırakıyor (kontrol SNI cevap alıyor). `-5` (alternatif 4) QUIC'i engellemiyor → tarayıcı önce QUIC'te bekler. `-9` engelliyor. Refresh ile açılma belirtisini doğrudan ölçmedik (tarayıcı davranışı). |
| 3 | DNS yönlendirme / TT DNS müdahalesi | **Güçlü şekilde destekleniyor** | Sistem DNS'i 10/10 engelli ad için 195.175.254.2. 8.8.8.8:53 bile engelli adlarda düşürülüyor. GoodbyeDPI'ın Yandex:1253 yönlendirmesi *şu an* çalışıyor, ama bu tek bir yabancı sunucuya ve standart dışı bir porta bağlı, şifresiz. TT bu portu da kapatırsa her şey bir anda bozulur. |
| 4 | ISS'nin DPI davranışı değişti, eski parametreler yetersiz | **Belirsiz** | Bugünkü DPI: SNI'ya bakıp RST enjekte ediyor. Bu klasik bir davranış ve fake/split ile atlatılabiliyor (B'de winws ile 5/5). Geçmiş ölçüm olmadığı için "değişti" diyemem. `-5`/`-9`'un bugün geçip geçmediği upstream ikiliyle ölçülerek öğrenilir. |
| 5 | Discord ses UDP, GoodbyeDPI bunu ele almıyor | **Kaynakla doğrulandı; etkisi ölçülmedi** | GoodbyeDPI'da UDP desync yok (yalnızca QUIC engelleme). Genel UDP (STUN) TT'de açık. Ses kanalının TT'de engellenip engellenmediği resmi Discord'da elle test edilmeli. SplitCord'un kaynak notu Superonline'da UDP hedeflendiğini söylüyor; TT için veri yok. |
| 6 | Bazı engeller IP bazlı | **Test edilen adlarda çürüdü** | Engelli adların doğru IP'lerine zararsız SNI ile TLS 2/2 başarılı. Engel IP'de değil, DNS ve SNI'da. Roblox oyun sunucuları (UDP) için bilinmiyor. |

### 4.1 Aşama 2'ye taşınan çıkarımlar
- Tek başına DPI atlatma yetmez: **DNS de çözülmeli**, ve bu sistem genelinde yapılmalı (resmi Discord ve Roblox kendi DoH'unu kullanmıyor).
- DNS için en sağlam yol şifreli DNS (DoH/DoT, 443/853). Port 53 düz DNS müdahaleye açık; Yandex:1253 çalışsa da kırılgan.
- DPI atlatma yalnızca engelli adlara uygulanmalı (hostlist). TT'de engel SNI'ya göre olduğu için engelsiz sitelere dokunmaya gerek yok.
- QUIC için iki seçenek var: engelli adlarda QUIC'i düşürmek (tarayıcı hızla TCP'ye düşer) ya da UDP desync uygulamak. Discord sesi için UDP desteği olan bir motor gerekiyor.

### 4.2 Sonraki ölçümler (Aşama 3'te)
1. Upstream GoodbyeDPI (resmi ikili) `-5`, `-9`, `-9 --blacklist` → hangisi SNI-DPI'ı geçiyor, engelsiz siteler bozuluyor mu.
2. zapret winws aday stratejileri, yalnız hostlist ile.
3. Probe'a IPv6 desteği.
4. Resmi Discord (metin + ses) ve Roblox (kurulum + oyuna giriş) elle doğrulama.
