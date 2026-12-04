# Üçüncü taraf bileşenler

yolacDpi'nin kendi kodu MIT lisanslıdır (`LICENSE`). Aşağıdaki bileşenler başka projelere aittir.
Bu kaynak deposu **hiçbir üçüncü taraf ikili dosyası içermez**. Hazır kurulum .NET çalışma zamanını içerir; motor dosyalarını kurulum sırasında resmi kaynaktan indirir. Motor arşivi ve dört Windows ikilisi SHA256 ile doğrulanır. Motor, release EXE'sinin içine gömülmez.

## Depoda bulunan, üçüncü taraftan türetilmiş dosyalar

### zapret — WinDivert filtre örnekleri
- **Dosyalar:** `config/windivert/discord_media.txt`, `config/windivert/stun.txt`
- **Kaynak:** [bol-van/zapret](https://github.com/bol-van/zapret) v72.13, `init.d/windivert.filter.examples/windivert_part.discord_media.txt` ve `windivert_part.stun.txt`
- **Değişiklik:** Discord ses port aralığı 50000–65535'e genişletildi.
- **Lisans:** MIT. Metni aşağıda.

```
MIT License

Copyright (c) 2016-2024 bol-van

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Çalışırken kullanılan, depoda bulunmayan bileşenler

Aşağıdakiler hazır kurulum tarafından (veya kaynak kurulumunda kullanıcı tarafından) `vendor/zapret-v72.13/` altına indirilir. yolacDpi motoru **ayrı süreç olarak çalıştırır**; kendi koduyla birlikte derlemez. Hepsi zapret'in resmi Windows paketinde gelir; arşivdeki belgeler de korunur.

| Bileşen | Ne için | Lisans | Kaynak |
|---|---|---|---|
| `winws.exe` ve `files/fake/*` (sahte paket örnekleri) | DPI atlatma motoru | MIT | [bol-van/zapret](https://github.com/bol-van/zapret) |
| `WinDivert.dll`, `WinDivert64.sys` | Paket yakalama sürücüsü | LGPLv3 ya da GPLv2 (çift lisans) | [basil00/WinDivert](https://github.com/basil00/WinDivert) |
| `cygwin1.dll` | winws'in çalışma zamanı kütüphanesi | LGPLv3 (Cygwin istisnasıyla) | [cygwin.com](https://cygwin.com/licensing.html) |

- zapret'in lisansı paketteki `docs/LICENSE.txt` dosyasından okundu.
- WinDivert ve Cygwin lisansları kendi proje sayfalarına göre yazıldı. Paket bu lisans metinlerini içermiyor; ayrıntı için bağlantılara bakın.
- Hangi dosyaların beklendiği ve SHA256 değerleri: `config/engines.json`.

## Yalnızca incelenen, kodu kullanılmayan projeler
Teşhis sırasında aşağıdaki projelerin kaynakları **yalnızca okundu**. Bu depoda onlardan kopyalanmış ya da türetilmiş kod yoktur.
- [ValdikSS/GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI) (Apache-2.0) ve bir Türkiye fork'u: bayrakların anlamı ve davranış karşılaştırması için (`reports/DIAGNOSIS.md`).
- SplitCord (AGPL-3.0): yaklaşımı anlamak için. Kodu bilerek kullanılmadı.

## Derleme ve çalışma ortamı
- [.NET](https://github.com/dotnet/runtime) (MIT): yolacDpi .NET 10 ile yazılmıştır; ek NuGet paketi kullanılmaz.
