# yolacDpi

**Yerel şifreli DNS (DoH) ve bağlantı iyileştirme aracı.** Şu an Windows için hazır; macOS (Apple Silicon) sürümü geliyor.

İnternet sağlayıcı kaynaklı DNS ve paket incelemesi (DPI) sorunları yüzünden açılmayan ya da yavaş açılan bağlantıları, yalnızca kendi bilgisayarındaki trafiği düzenleyerek düzeltmeye çalışır. VPN değildir: trafik başka bir sunucu üzerinden dolaşmaz, ping artmaz.

İki parçadan oluşur:
- **Paket motoru:** [zapret](https://github.com/bol-van/zapret)'in `winws`'i. Yalnızca listedeki alan adlarına giden bağlantılarda, bağlantının araya giren paket incelemesi yüzünden kesilmemesi için ek paketler gönderir.
- **Yerel DNS yönlendirici:** `127.0.0.1:53`'te çalışır ve DNS sorgularını şifreli DNS'e (DoH, Cloudflare) iletir. Böylece sağlayıcının sahte DNS cevapları devre dışı kalır. Electron uygulamaları (ör. masaüstü Discord) da kapsanır.

> **Uyarı:** Hiçbir site ya da uygulama için çalışma garantisi yoktur. Sağlayıcıların ağ davranışı farklıdır ve zamanla evrilir. Yöntem bugün çalışsa bile yarın çalışmayabilir. Şu ana kadar yalnızca **Türk Telekom**'da, Windows 11'de denendi.

## Gereksinimler
- Windows 10/11, x64
- Yönetici yetkisi (WinDivert sürücüsü ve DNS ayarı için)
- Derlemek için [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- zapret v72.13 Windows dosyaları (aşağıda; depoda bulunmaz)

## Kurulum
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

## Kullanım
Kök klasördeki dosyalara çift tıklaman yeterli. Hepsi yönetici izni ister.

**İlk kez kuruyorsan `kurulum.cmd`'ye çift tıkla.** Sihirbaz şunları yapar (5–10 dakika; bu sırada internet birkaç kez kısa süre aksayabilir):
1. **Teşhis:** Bağlantını hiçbir araç olmadan ölçer. DNS sahte mi, site adına göre bağlantı kesiliyor mu, QUIC düşüyor mu, IP engeli var mı?
2. **Arama:** Yalnızca gereken stratejileri dener. Az müdahaleli olanlardan başlar ve ilk kusursuz sonuçta durur. Sadece DNS sorunu varsa paket motoru hiç kullanılmaz.
3. **Profil:** Sonucu `config/profiles/auto.json` olarak yazar.
4. **Servis:** `yolacDpi` servisini bu profille kurar ya da günceller.
5. **Doğrulama:** Aynı ölçümü tekrarlar ve önce/sonra sonucunu gösterir.

Yarıda kalırsa ya da iptal edilirse eski servis eski ayarıyla geri başlatılır. İnternet sağlayıcın değişirse ya da bir şey yeniden açılmaz olursa `kurulum.cmd`'yi tekrar çalıştırman yeterli.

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
- **Servis (isteğe bağlı):** `yolacdpi` adlı, otomatik başlayan bir Windows servisi. Programı `app\` klasöründen çalıştırır.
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

## Lisans
yolacDpi'nin kodu [MIT](LICENSE) lisanslıdır. Üçüncü taraf bileşenler ve lisansları: [THIRD-PARTY.md](THIRD-PARTY.md).

Teşhis ve tasarım kararları: [reports/DIAGNOSIS.md](reports/DIAGNOSIS.md), [DECISIONS.md](DECISIONS.md).
