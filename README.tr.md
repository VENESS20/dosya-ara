# DosyaAra

[English](README.md) | **Türkçe**

Windows için anlık dosya arama. Bilgisayardaki dosya adlarını bir kez dizinler, sonra siz yazdıkça sonuçları gösterir. İsterseniz dosyaların **içinde** de arar.

![DosyaAra ana penceresi](docs/ekran.png)

- **Yönetici izni istemez,** arka plan servisi kurmaz.
- **İnternete bağlanmaz,** veri toplamaz.
- **Dosyalarınızı değiştirmez;** yalnız okur.
- Oyun veya tam ekran uygulama açıkken arka plan işini durdurur.

## Hız

2.354.858 dosya ve klasörlük gerçek bir dizinde (i7-13700H):

| Arama | Süre |
|---|---:|
| Tipik ad araması (`rapor`, `chrome`, `ext:pdf`) | 12–17 ms |
| `*.txt` (81.606 sonuç) | 33 ms |
| Tek harf `a` (1.469.383 sonuç) | 83 ms |
| `yol:Desktop` (718.245 sonuç) | 213 ms |

Süreler sonuç listesinin hazırlanmasını kapsar; ekrana çizim dahil değildir.

Ölçüm yöntemi ve diğer sonuçlar: [docs/TEKNIK.md](docs/TEKNIK.md).

## Kurulum

Windows 10/11 ve [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) gerekir.

```powershell
git clone https://github.com/VENESS20/dosya-ara.git
cd dosya-ara
dotnet build DosyaAra.App -c Release
.\DosyaAra.App\bin\Release\net8.0-windows\DosyaAra.App.exe
```

İlk açılışta tüm yerel diskler taranır; pencere bu sırada da kullanılabilir. 2,4 milyon dosya ve klasörün taranması yukarıdaki bilgisayarda 1–2,5 dakika sürdü; yavaş veya yoğun diskte daha uzun sürer. Dizin diske kaydedilir ve sonraki açılışlarda hemen hazır olur.

## Kullanım

| Tuş | İşlev |
|---|---|
| `Ctrl+Alt+Space` | Pencereyi açar veya gizler (ayarlardan değişir) |
| `Enter` | Seçili dosyayı açar |
| `Ctrl+Enter` | Gezgin'de gösterir |
| `Ctrl+C` | Yolu kopyalar |

Pencereyi kapatınca uygulama tepside çalışmaya devam eder. Tamamen kapatmak için tepsi menüsünden **Çıkış**'ı seçin.

### Arama yazımı

Boşlukla ayrılan terimlerin hepsi aranır. Büyük/küçük harf ve `I/İ/ı/i` farkı önemsizdir.

| Yazım | Bulduğu |
|---|---|
| `rapor 2026` | Adında ikisi de geçenler |
| `"yıllık rapor"` | Boşluğuyla birlikte tam ifade |
| `rapor !taslak` | `taslak` geçmeyenler |
| `*.pdf` | Joker: `*` ve `?` |
| `ext:jpg;png` | Uzantıya göre |
| `size:>10mb`, `size:1kb..5mb` | Boyuta göre |
| `dm:bugun`, `dm:son7gun`, `dm:2026-01-01..2026-06-30` | Değişme tarihine göre |
| `klasor:proje`, `dosya:proje` | Yalnız klasör veya yalnız dosya |
| `yol:Belgeler`, `C:\Projeler` | Tam yolda arama |
| `regex:^rapor.*[.]txt$` | Düzenli ifade |

### Dosya içinde arama

**İçerik** modu klasörlerdeki metin dosyalarının içinde düz metin veya regex arar. **Ad** modunda bulduğunuz dosyaların içinde aramak için **Seçilenlerin içinde ara** veya **Tüm bulunanların içinde ara** düğmesini kullanın.

## Sınırlar

- Ağ sürücüleri, sembolik bağlantılar ve erişim izniniz olmayan klasörler dizinlenmez.
- `$Recycle.Bin`, `System Volume Information` ve `Windows\WinSxS` varsayılan olarak dışlanır.
- Yönetici izni istemediği için NTFS dosya tablosunu doğrudan okumaz; ilk tarama bu yüzden Everything gibi araçlardan uzun sürer.
- İçerik araması UTF-8 ve UTF-16 metinleri okur; Office ve PDF dosyalarının içini okumaz.
- Güvenlik için `.exe`, `.bat`, `.ps1`, `.lnk` gibi çalıştırılabilir dosyalar uygulamadan açılmaz; Gezgin'de gösterilebilir.

## Geliştirme

```powershell
. ./build-env.ps1
dotnet build -c Release
dotnet test -c Release
```

`DosyaAra.Core` dizin ve arama motorudur, dış paket kullanmaz. `DosyaAra.App` WPF arayüzü, `DosyaAra.Tests` testler, `DosyaAra.Benchmarks` hız ölçümüdür. Tasarım kararları [SPEC-V2](docs/SPEC-V2.md) ve [PLAN](docs/PLAN.md) içindedir.

## Lisans

[MIT](LICENSE)
