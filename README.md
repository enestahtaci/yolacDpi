# yolacDpi

> **Kurulum uyarısı — v0.1.0:** Otomatik indirilen zapret arşivi, yerel testte Microsoft Defender tarafından `Trojan:Win32/Suschil!rfn` olarak karantinaya alındı. Tespitin yanlış pozitif olduğu doğrulanmadı. Sorun çözülene kadar bu sürümün yeni kurulumlarda kullanılmasını önermiyoruz. Güvenlik korumasını kapatmayın veya bu uyarıyı aşmak için istisna eklemeyin. Kaynak kod ve inceleme bilgileri erişime açık kalıyor.

**Windows için yerel şifreli DNS (DoH) ve bağlantı iyileştirme aracı.** Deneysel sürüm.

İnternet sağlayıcı kaynaklı DNS ve paket incelemesi (DPI) sorunları yüzünden açılmayan ya da yavaş açılan bağlantıları, yalnızca kendi bilgisayarındaki trafiği düzenleyerek düzeltmeye çalışır. VPN değildir: uygulama trafiği bir VPN sunucusu üzerinden dolaşmaz.

İki parçadan oluşur:
- **Paket motoru:** [zapret](https://github.com/bol-van/zapret)'in `winws`'i. Yalnızca listedeki alan adlarına giden bağlantılarda, bağlantının araya giren paket incelemesi yüzünden kesilmemesi için ek paketler gönderir.
- **Yerel DNS yönlendirici:** `127.0.0.1:53`'te çalışır ve DNS sorgularını şifreli DNS'e (DoH, Cloudflare) iletir. Böylece sağlayıcının sahte DNS cevapları devre dışı kalır. Electron uygulamaları (ör. masaüstü Discord) da kapsanır.

> **Uyarı:** Hiçbir site ya da uygulama için çalışma garantisi yoktur. Sağlayıcıların ağ davranışı farklıdır ve zamanla evrilir. Yöntem bugün çalışsa bile yarın çalışmayabilir. Şu ana kadar yalnızca **Türk Telekom**'da, Windows 11'de denendi.

## Gereksinimler
- Windows 10/11, x64
- Yönetici yetkisi (WinDivert sürücüsü ve DNS ayarı için)
- İlk kurulumda internet erişimi (resmi motor paketini indirmek için)
- Hazır kurulum için .NET veya geliştirici aracı kurmak gerekmez.

## Tek dosyayla kurulum (önerilen)

1. [Releases](https://github.com/enestahtaci/yolacDpi/releases) sayfasından **`yolacDpi-Setup-0.1.0-win-x64.exe`** dosyasını indir. `Source code` dosyaları son kullanıcı kurulumu değildir.
2. EXE'yi aç ve Windows yönetici iznini onayla.
3. Ölçüm ve kurulumun tamamlanmasını bekle. Bağlantı bu sırada kısa süre kesilebilir.

Kurulum sırasıyla uygulamayı `Program Files/yolacDpi/versions/...` altına açar, zapret v72.13'ü **resmi GitHub adresinden** indirir, arşiv ve motor dosyalarını SHA256 ile doğrular, bağlantıyı ölçer ve uygun stratejiyi seçer. **Varsayılan olarak otomatik başlayan Windows servisi kurulur ve hemen çalıştırılır.** Pencereyi açık tutmak gerekmez.

Yalnız DNS sorunu varsa paket motoru çalıştırılmaz. Engel bulunmazsa servis ağ ayarlarını değiştirmeden bekler. ISS veya ağ değiştiğinde Başlat menüsündeki **yolacDpi → Bağlantıyı yeniden ayarla** seçeneğini çalıştır; sürekli otomatik strateji araması yapılmaz.

Hedefler ve kontrol siteleri son ölçümü birlikte geçmeden kurulum başarılı sayılmaz. Hata veya Ctrl+C ile iptalde önceki profil, uygulama dosyaları ve servis ayarı geri yüklenir; yeni kurulumdaki servis kaldırılır. Pencereyi zorla kapatmak veya elektrik kesintisi bu geri alma işlemini kesebilir. Ayrıntılı kayıtlar kurulum klasöründeki `installer.log` ve `results/setup/` altındadır.

**Başlat menüsü → yolacDpi:** Durum, Başlat, Durdur, Kaldır ve Bağlantıyı yeniden ayarla. Kaldır, servisi kaldırır ve DNS'i geri alır; inceleme için dosyalar ve kayıtlar diskte bırakılır. Güncellemeler ayrı sürüm klasörüne kurulur; önceki sürüm dosyaları korunur. `config/lists/user.txt` yeni kuruluma aktarılır; diğer elle değiştirilen yapılandırmalar otomatik taşınmaz.

EXE henüz kod imzalı değildir; Windows bilinmeyen yayıncı uyarısı gösterebilir. Dosyanın SHA256 değerini release'teki `SHA256SUMS.txt` ile karşılaştırabilirsin. Kurulum antivirüs ayarlarını değiştirmez veya istisna eklemez.

**v0.1.0 test sınırı:** Yerel paket açılma ve regresyon testleri geçti. Gerçek motor indirme testinde Windows Defender resmi zapret arşivini engelledi; bu bilgisayarda temiz kurulumun tüm adımları tamamlanamadı. Böyle bir engelde kurulum servis/DNS değişikliğinden önce durur. Önceden kurulu uygulamanın bağlantı testi ayrı bir kontroldür.

## Kaynak koddan kurulum (geliştiriciler)

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) gerekir.
1. Depoyu indir:
   ```bash
   git clone https://github.com/enestahtaci/yolacDpi.git
   ```
2. zapret'i **yalnızca resmi sayfasından** indir: [bol-van/zapret v72.13](https://github.com/bol-van/zapret/releases/tag/v72.13) → `zapret-v72.13.zip`.
   - SHA256 değeri şu olmalı: `c493e33a0dc4eba23a8686efdaba55f59755ad6ade3564aebd9d13f4c65e2e0c`. Kontrol etmek için PowerShell'de: `Get-FileHash zapret-v72.13.zip`.
   - Arşivi çıkar. Sonunda şu yol oluşmalı: `vendor\zapret-v72.13\binaries\windows-x86_64\winws.exe`.
3. Derle:
   ```bash
   dotnet build src\DpiTool.Cli -c Release
   ```
4. Kontrol et (sistemi değiştirmez):
   ```bash
   src\DpiTool.Cli\bin\Release\net10.0\yolacdpi.exe status
   ```
   - `Motor ikilileri SHA256: doğrulandı` yazmalı.
   - Dosyalar `config/engines.json`'daki değerlerle eşleşmezse araç motoru başlatmaz.

## Kaynak klasöründeki komut dosyaları
Kök klasördeki dosyalara çift tıklaman yeterli. Hepsi yönetici izni ister.

**İlk kez kuruyorsan `kurulum.cmd`'ye çift tıkla.** Sihirbaz şunları yapar (5–10 dakika; bu sırada internet birkaç kez kısa süre aksayabilir):
1. **Teşhis:** Bağlantını hiçbir araç olmadan ölçer. DNS sahte mi, site adına göre bağlantı kesiliyor mu, QUIC düşüyor mu, IP engeli var mı?
2. **Arama:** Yalnızca gereken stratejileri dener. Az müdahaleli olanlardan başlar ve ilk kusursuz sonuçta durur. Sadece DNS sorunu varsa paket motoru hiç kullanılmaz.
3. **Profil:** Sonucu `config/profiles/auto.json` olarak yazar.
4. **Servis:** `yolacDpi` servisini bu profille kurar ya da günceller.
5. **Doğrulama:** Aynı ölçümü tekrarlar ve önce/sonra sonucunu gösterir.

Hata veya Ctrl+C ile iptalde önceki servis ve profil geri yüklenir. İnternet sağlayıcın değişirse ya da bir şey yeniden açılmaz olursa `kurulum.cmd`'yi tekrar çalıştırman yeterli.

| Dosya | Ne yapar |
|---|---|
| `kurulum.cmd` | **Tek tıkla kurulum** (yukarıda). |
| `baslat.cmd` | Aracı başlatır. Servis kurulu değilse pencere açık kaldıkça çalışır; pencereyi kapatmak ya da Ctrl+C her şeyi geri alır. |
| `durdur.cmd` | Çalışan aracı (pencere ya da servis) durdurur. DNS eski haline döner. |
| `servis-kur.cmd` | Windows servisi olarak kurar. Pencere gerekmez, bilgisayar açılınca kendiliğinden başlar. |
| `servis-kaldir.cmd` | Servisi durdurur ve siler. DNS eski haline döner. |
| `kurtar.cmd` | **Bir sorun olursa:** aracın yaptığı her şeyi geri alır. Önce ne yapacağını gösterir, onay ister. |

`baslat.cmd` ve `servis-kur.cmd`, `kurulum.cmd`'nin yazdığı `auto` profilini kullanır; o yoksa örnek `turktelekom` profilini.

### Komut satırı
```
yolacdpi setup --yes [--full]        tek tıkla kurulum (kurulum.cmd); --full tüm adayları dener
yolacdpi diagnose --report X.json    kayıtlı bir ölçümden teşhis ve setup planı (değiştirmez)
yolacdpi status                      durum: motor, çakışmalar, profiller, DNS
yolacdpi probe [--label X]           alan adı başına engel türünü ölçer (results/)
yolacdpi find --yes                  aday stratejileri tek tek dener ve puanlar
yolacdpi run --profile ID --yes      bu pencerede çalıştırır
yolacdpi stop                        çalışan aracı durdurur
yolacdpi service install|start|stop|update|uninstall|status
yolacdpi dns status|plan|apply|revert
yolacdpi recover [--yes]             her şeyi geri alır (--yes olmadan yalnızca planı gösterir)
```
Sistemi değiştiren her komut `--yes` ve yönetici yetkisi ister. Ayrıntı: `yolacdpi help`.

## Başka bir sağlayıcıda kullanmak
Stratejiler, alan adı listeleri ve sağlayıcı profilleri koddan ayrıdır. Güncellemek için kodu değiştirmek gerekmez:
- `config/strategies/winws.json`: aday stratejiler.
- `config/lists/*.txt`: hangi alan adlarına uygulanacağı. Kendi eklemelerin için `user.txt`.
- `config/profiles/*.json`: sağlayıcı profili. `turktelekom.json` örnek alınabilir.

En kolayı `kurulum.cmd`. Elle yapmak istersen önerilen sıra:
1. `yolacdpi probe --label once` ile ölç.
2. `yolacdpi find --yes` ile en iyi stratejiyi bul.
3. Yeni bir profil dosyası yaz.
4. `yolacdpi run --profile <id> --yes` ile dene.

## Antivirüs uyarısı
WinDivert, paketleri yakalayıp değiştirebilen imzalı bir sürücüdür. Bu yüzden bazı antivirüsler onu "potansiyel olarak istenmeyen" ya da kötü amaçlı olarak işaretler. Geliştirme sırasında Windows Defender, resmi WinDivert arşivini `Misleading:Win32/Malgent!AMTB` olarak işaretledi.
- Dosyaları yalnızca resmi zapret sayfasından indir ve SHA256 değerini kontrol et.
- Antivirüsü tamamen kapatma. Gerekirse yalnızca `vendor\zapret-v72.13` klasörü için istisna ekle. Bu karar sana ait.

## Bilgisayarında neyi değiştirir
- **DNS:** Çalışırken bağlı ağ bağdaştırıcılarının DNS'i `127.0.0.1` / `::1` yapılır; yedek olarak `1.1.1.1` / `2606:4700:4700::1111` eklenir.
  - Önceki ayarlar `state\dns-backup.json`'a yedeklenir, kapanınca geri yüklenir.
  - Bilgisayar kapanırken geri alma yetişmezse, servis bir sonraki açılışta önce yedeği geri yükler.
- **WinDivert sürücüsü:** winws çalışırken yüklenir.
- **Servis (kurulumda varsayılan):** `yolacDpi` adlı, otomatik başlayan bir Windows servisi. Programı `app\` klasöründen çalıştırır.
- **Gizlilik:** DNS sorguların Cloudflare'in DoH sunucusuna gider (`config/profiles/*.json` içindeki `dnsServers`).
- Başka bir bilgisayara ya da ağa dokunmaz. Güvenlik duvarı ayarlarını değiştirmez.

## Sınırlar
- **IP engeli aşılamaz.** Sağlayıcı bir sitenin IP adresini tamamen engellerse bu yöntem işe yaramaz; o durumda VPN gerekir.
- Strateji sağlayıcıya özeldir. Başka bir sağlayıcıda `find` yeniden çalıştırılmalı.
- Aynı anda başka bir DPI aracı (GoodbyeDPI, SplitCord, zapret) çalışamaz; WinDivert çakışır. Araç bunu algılar ve başlamayı reddeder.
- Servis, yalnızca açılışta bağlı olan bağdaştırıcıların DNS'ini değiştirir. Sonradan bağlanan yeni bir ağ (ör. Wi-Fi) için servisi yeniden başlat.
- Şu an yalnızca Windows. macOS sürümü üzerinde çalışılıyor.

## Sorumluluk
Bu araç olduğu gibi, hiçbir garanti olmadan sunulur. Kullanımının bulunduğun ülkedeki yasalara uygunluğu senin sorumluluğundadır; bu belge hukuki görüş değildir.

## Geliştirme ve paketleme

```powershell
dotnet run --project tests/DpiTool.Tests -c Release
./tools/build-release.ps1 -Version 0.1.0
```

Paketleme betiği regresyon testlerini, bağımsız .NET yayınını ve kurulum paketinin boşluk içeren klasöre açılma testini çalıştırır. Çıktılar `artifacts/` altındadır. GitHub Actions aynı kontrolleri temiz Windows ortamında çalıştırır. Testler servisi kurmaz ve sistem DNS ayarlarını değiştirmez; gerçek servis/bağlantı testi ayrıca yapılır.

## Lisans
yolacDpi'nin kodu [MIT](LICENSE) lisanslıdır. Üçüncü taraf bileşenler ve lisansları: [THIRD-PARTY.md](THIRD-PARTY.md).

Teşhis ve tasarım kararları: [reports/DIAGNOSIS.md](reports/DIAGNOSIS.md), [DECISIONS.md](DECISIONS.md).
