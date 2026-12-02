# DosyaAra v1

Windows için salt okunur dosya adı ve içerik araması. Birden çok klasör, joker ad kalıpları, düz metin/regex, tür-boyut-tarih süzgeçleri, canlı sonuç ağacı ve vurgulu bağlam önizlemesi sunar. Arayüz, renkler ve belge/büyüteç simgesi bu projeye aittir. [Şartname](docs/SPEC.md), [kilometre taşları](docs/PLAN.md), [manuel kontroller](docs/MANUEL-TEST.md).

## Çalıştırma

Windows ve .NET 8 SDK gerekir; geliştirmede SDK **8.0.428**, runtime **8.0.34** kullanıldı. global.json aynı özellik bandının güncel yamalarını seçer. Proje kökünde PowerShell:

```powershell
. ./build-env.ps1
dotnet --list-sdks
dotnet build -c Release
dotnet test --logger 'console;verbosity=detailed'
dotnet run -c Release --project DosyaAra.App
```

Derlenmiş uygulama `DosyaAra.App/bin/Release/net8.0-windows/DosyaAra.App.exe` yolundadır. Her yeni geliştirme terminalinde build-env.ps1 yükleyin. CLI home, NuGet önbellekleri ve TEMP/TMP `.local/` altında; CLI telemetrisi, sertifika oluşturma ve PATH/workload bildirimleri kapalıdır. İlk paket restore'u NuGet erişimi gerektirebilir; uygulama ağ/telemetri kodu içermez. `.local/` ve `work/` Git dışında tutulur.

Normal kullanımda son geçerli arama, en fazla 12 son arama ve pencere ayarları `%AppData%\DosyaAra\settings.json` içinde saklanır. Ayar dosyası 1 MB, kalıcı klasör/uzantı/dışlama listeleri 128 öğeyle sınırlıdır. Geliştirme betiği `DOSYAARA_SETTINGS_DIRECTORY` değişkeniyle hedefi kökün `.local/app-settings` dizinine yönlendirir. Testler kendi proje içi hedefini kullanır; gerçek AppData'ya yazmaz. Açılış seçenekleri doldurur, kendiliğinden arama başlatmaz. Bozuk/erişilemeyen JSON'da varsayılanlar ve açıklama gösterilir.

## Kullanım

1. **Seç…** ile klasör ekleyin veya yol yazıp **Ekle**'ye basın. Çoklu kök desteklenir. **Çıkar** yalnız arama listesinden kaldırır; dosya silmez. Alt klasörler seçeneğini ve dışlanan klasör adlarını ayarlayın.
2. Ad kalıbı `*.txt`, `rapor?.*`, `*` gibi tüm dosya adına uygulanır. Uzantıları `txt; cs; md` veya `.txt, .cs` biçiminde ayırın; boş tümüdür. Dışlamalar klasörün son adına uygulanır; varsayılanlar node_modules, .git, bin, obj'dir. Açıkça kök verilen klasör dışlanmaz.
3. İçerik boşsa yalnız ad ve metadata aranır; dosya içeriği açılmaz. Doluysa düz metin, büyük/küçük harf, tam kelime veya regex seçin. Regex satır bazlıdır; çok satırlı eşleşme yoktur.
4. Boyut sınırları tam **bayt** sayısıdır; boş sınır sınırsızdır. Tarihler seçilen yerel günün başlangıcı/sonu dahil olacak şekilde UTC'ye çevrilir. Tüm sınırlar dahildir.
5. **Ara** sonuçları arama sürerken ekler. Dosya okları eşleşen satırları açar; dosya ya da satır seçimi sağdaki salt okunur önizlemeyi değiştirir. Eşleşmeler vurgulu, bir önceki/sonraki satır bağlamı görünür. **İptal** yalnız tamamen doğrulanmış dosya sonuçlarını korur.
6. Sağ tık: **Gezgin'de göster**, **Yolu kopyala**, **Varsayılan programla aç**. Dosya burada değiştirilmez. Bilinen yürütülebilir/betik uzantıları (ör. .exe, .bat, .ps1), bağlantılar ve Shell'in başka ada normalleştirebileceği özel adlar reddedilir. Dosyayı açtıktan sonraki davranış ve diğer uzantıların ilişkileri varsayılan uygulamaya aittir.
7. Son aramalar listesinden seçim, sorguyu tekrar doldurur; otomatik çalıştırmaz. **Atlananlar…** erişim, bozuk kodlama ve regex timeout hatalarını gösterir. İkili dosyalar ayrı sayılır.

Çok uzun satırlar önizlemede ilk eşleşmenin çevresinden kısaltılır: sonuç satırında yaklaşık 240, önizlemede 12.000, bağlamda 2.000 karakter; en çok 256 görünür vurgu. Arama tam satırda yapılır ve Core eşleşmeleri kesilmez. Sıfır uzunluklu regex eşleşmesi dik çizgiyle gösterilir. Sonuç ağacı sanallaştırılır; testte 20.000 dosyanın yalnız görünür satırları oluşturulur.

## Mimari

- **Core / net8.0:** WPF ve harici paket bağımlılığı yoktur. SearchEngine, ISearchFileSystem, WindowsSearchFileSystem, kodlama ve süzgeçler.
- **App / net8.0-windows:** WPF/MVVM; UI dispatcher'a toplu canlı sonuç aktarımı, sanallaştırılmış dosya→satır ağacı, vurgulu önizleme, JSON ve kabuk servisleri.
- **Tests / net8.0-windows:** xUnit, fake FS, benzersiz gerçek geçici ağaçlar, STA pencere/bitmap testleri ve fiziksel dosya benchmark'ı.

Core kullanımı:

```csharp
var engine = new SearchEngine(new WindowsSearchFileSystem());
var result = await engine.SearchAsync(new SearchOptions {
    Roots = new[] { @"C:\benim-klasorum" },
    NamePattern = "*.txt", ContentPattern = "aranan", MaxParallelism = 4
}, matches: new Progress<FileSearchResult>(file => { /* tamamlanmış dosya */ }),
   cancellationToken: cancellationToken);
```

Seçenekler ve regex IO öncesi doğrulanır. Dosya kuyruğu sınırlıdır (varsayılan 256); işçi sayısı 2–16, API'de 1–64. Aynı Windows dizini Volume GUID + file ID ile tekilleştirilir; harf/uzun yol öneki ve iç içe kökler tekrar tarama üretmez. Ayrı harfe duyarlı dizinler korunur; dosya hardlink yolları ayrı aranır. Özel reader kimlik sağlamazsa tam yol kullanılır.

Windows araması kendine ait oturumda en çok 128 dizinin güvenli parent lease'ini LRU olarak saklar. Dosya açılırken aktif borrower'ın lease'i evict edilmez; cache dışındaki doğrudan çağrılar yine tekil lease kullanır. Başarı/iptal/fatal hata sonunda bütün işler beklendikten sonra cache kapanır. Bu bir dosya indeksi değildir; aramalar arasında veri tutulmaz. Cache'teki içerik klasörü veri yazma paylaşımı vermez; atalar yeniden adlandırılamaz. Bu yüzden bazı dizin işlemleri arama boyunca geçici engellenebilir. Aranan dosyalar yalnız okunur.

Canlı dosya callback'leri arka plan işçilerinden gelebilir; alıcı thread-safe olmalı veya UI bağlamında Progress<T> kullanmalıdır. App aktarımı toplu/coalesced dispatcher çağrıları yapar ve eski aramaların geciken bildirimlerini reddeder. Core son sonuçları deterministik yol sırasına koyar; UI canlı geliş sırasını korur. Satır numarası 1 tabanlıdır, eşleşme aralıkları UTF-16 offset/uzunluktur.

## Kodlama, güvenlik ve sınırlar

- UTF-8 (BOM'lu/BOM'suz) ve UTF-16 LE/BE desteklenir. İlk 8192 baytta BOM önceliklidir. BOM'suz UTF-16 için çift uzunluklu örnekte bir NUL sütunu en az %30, diğeri en çok %5 olan ASCII ağırlıklı sezgi kullanılır. BOM'suz keyfi metnin kodlaması kesin bilinemez; CJK ağırlıklı UTF-16 tanınmayabilir. Legacy ANSI/Windows-1254 ve UTF-32 desteklenmez.
- UTF-16 tespitinden önce ham NUL ile eleme yapılmaz. UTF-8 örneğinde veya çözülmüş metnin herhangi yerinde NUL ikili sayılır; bozuk kodlama hata sayılır. Sondaki NUL/bozuk bayt, dosyanın önceki geçici eşleşmelerini de iptal eder. Bu nedenle canlı dosya sonucu dosya tamamen doğrulanınca yayımlanır. Seek gerekmeyen ve kısa okuma yapan stream'ler desteklenir.
- İçerik regex'i CultureInvariant'dır; Türkçeye özel İ/ı dilsel eşitlemesi yapılmaz. Tam kelimede Unicode harf/işaret/rakam/alt çizgi sınırı kullanılır. Regex timeout varsayılan 100 ms, API'de 1–500 ms'dir; sonsuz timeout reddedilir. Katastrofik geri izleme test edilir; timeout dosyayı atlar.
- Native okuyucu OPEN_REPARSE_POINT ve handle tür kontrolü kullanır; sembolik bağlantı/junction ve bağlantılı atalar izlenmez. Dizinler geçici olarak yeniden adlandırılamayacak biçimde sabitlenir, dosya yalnız okunur; bitiş/iptalde handle'lar kapanır. Unicode/uzun `\\?\` yollar desteklenir. UNC ve ağ sürücüleri açılmadan reddedilir.
- Ayar dizini kökten aşağı pinlenir; eksik doğrudan çocuk yalnız üstü pinliyken oluşturulur. Okuma native no-follow handle kullanır; JSON bellekte hazırlanır; yalnız tek linkli normal dosya olduğu native no-follow handle ile doğrulandıktan sonra, dizin koruması bırakılmadan doğrudan yazılır. Bu kayıt atomik değildir; ani kesinti/IO hatası JSON'u bozabilir ve sonraki açılışta varsayılanlar kullanılır. Bu, kullanıcının aranan dosyalarını değiştirmek değildir. Testler bu yazımı yalnız kendi proje içi hedefinde yapar.
- Uygulamada dosya değiştirme/silme/taşıma, indeks servisi, arşiv/Office/PDF içerik çıkarma, yönetici isteği, ağ veya telemetri yoktur. Test temizliği yalnız testin oluşturduğu geçici veriyi kapsar. Panoya kopyalama testte fake servise yönlendirilir; kullanıcının panosu değiştirilmez.
- Dosya dış süreççe değişebilir; arama atomik disk görüntüsü değildir. İptalde tutarlı kısmi sonuç ve son sayaçlar döner. Beklenmeyen programlama/callback hatası diğer işleri durdurup hepsini bekler. Bloke işletim sistemi IO'su zorla kesilemez. Çok uzun tek satır ve eşleşmeler/bağlam bellekte tutulur; keyfi büyüklükte dosyada sabit bellek garantisi yoktur.

## Doğrulama ve performans yöntemi

5.000 gerçek dosya/25 klasörde UTF-8/BOM ve UTF-16 LE/BE; dört sorgu türünün dosya, satır no, metin ve eşleşme aralıkları ayrı Directory.EnumerateFiles + File.ReadLines + Regex referansıyla birebir karşılaştırılır. Referans Core yardımcılarını kullanmaz. Joker/süzgeç/tarih, Türkçe, çok uzun/boş satır, geç NUL/bozuk kodlama, silinen/kilitli dosya, döngü junction, iptal <1 sn ve timeout testleri vardır. Gerçek XAML şablonları, satır seçimi/önizleme, ayar roundtrip/bozuk JSON/IO hatası ve junction yönlendirmesine karşı testler eklenmiştir.

50.000 gerçek UTF-8 dosya, 250 alt klasör, her dosyada 64 adet 250 karakterlik dolgu satırı ve bir başlık; **803.550.000 bayt**, her 50 dosyadan birinde `needle`, toplam 1.000 eşleşen dosya/satır. Referans tek iş parçacıklı File.ReadLines+Regex'tir. Oluşturma/temizleme ölçüm dışında; referans önce, paralel sonra çalışır. Veri yeni oluşturulmuştur; disk önbelleği temizlenmez, sıra/cache/yük sonuçları etkiler. Hızlanma salt iş parçacığı etkisi değil, iki uygulamanın toplam farkıdır; Core ayrıca bağlantı/kodlama kontrolü ve sonuç modeli kurar. Makine: Windows, Intel Core i7-13700H, SDK 8.0.428 / .NET 8.0.34.

Önceki ölçümler, sonucun yük/önbellek koşullarına ne kadar bağlı olduğunu gösterir:

| Motor / koşu | Referans | Paralel | Hızlanma | İlk Core sonucu |
|---|---:|---:|---:|---:|
| İlk sürüm, Release | 46,534893 sn | 22,588456 sn | 2,0601× | 2.643,73 ms |
| Tahsis optimizasyonu, Debug / yüklü koşu | 728,761152 sn | 60,132388 sn | 12,1193× | 4.334,33 ms |
| Aynı motor, hızlı referans koşusu | 15,186488 sn | 15,218310 sn | 0,9979× | 3.274,63 ms |
| Cache'li motor / yüklü Debug tam test | 849,576897 sn | 44,865583 sn | 18,9360× | 881,44 ms |
| Son sürüm / Debug tam test | 22,497924 sn | 3,047099 sn | 7,3834× | 559,24 ms |

0,9979× ölçümü 2× hedefini geçmedi; dosya başına tekrarlanan parent açılışları bunun ardından aramaya özel güvenli lease cache'ine alındı. Eşik veya veri kümesi değiştirilmedi. Son koşuda 50.000 dosya incelendi, bağımsız referansla aynı 1.000 eşleşme doğrulandı; **16.409 dosya/sn** işlendi. İlk UI karesi **1.154,14 ms** ölçüldü (ilk koleksiyon gelişi 939,31 ms, layout/raster artışı 214,83 ms). Önceki yüklü koşularda ilk UI karesi 946,10 ms ve 14.694,76 ms idi. Donanım/yük/cache kontrol edilmediğinden bunlar karşılaştırılabilir bir algoritma laboratuvar serisi veya tüm diskler için hız garantisi değildir. Özellikle önceki referansın 849,58 sn sürmesi yük etkisini gösterir; 18,94× ya da 7,38× genel hız garantisi değildir. Ham son kayıt: `work/final-v1-tests.log` (yerel, Git dışında).

İlk UI sonucu ayrı aramada gerçek MainWindow/TreeView şablonları, layout ve 1400×900 RenderTargetBitmap raster'ı ile ölçülür; pencere oluşturma/boş kare dışarıda, aramadan ilk dosya satırının çizimine kadar süre içeridedir. Bu başsız STA kare ölçümü fiziksel monitörün scanout süresi değildir. Gerçek masaüstü örnek aramasında da ilk görünür sonuç 289 ms olarak gözlendi (küçük örnek; 50.000 dosyalık ölçüm değildir).

```powershell
. ./build-env.ps1
dotnet test -c Release --filter Category=Performance --logger 'console;verbosity=detailed'
```

Benchmark'ın dosya başına dolgu satır sayısı değiştirilerek toplam ~1 GB'a ölçeklenebilir; varsayılan yaklaşık 804 MB'dır. Tam `dotnet test` performans testini de çalıştırır ve fixture kurma/temizleme nedeniyle birkaç dakika veya disk/yüke göre daha uzun sürebilir. Zamanlar test çıktısına yazılır; eşleşme sayısı referansla aynı ve hızlanma en az 2× olmalıdır.

## Lisanslar

Core/App harici NuGet paketi kullanmaz. Test paketleri Microsoft.NET.Test.Sdk 17.8.0 (MIT), xunit 2.5.3 ve xunit.runner.visualstudio 2.5.3 (Apache-2.0); restore metadata/lisansları doğrulandı. Simge `build/CreateIcon.ps1` ile projeye ait çizimden yeniden üretilebilir.

## v2 — Anlık ad arama ve tepsi

Varsayılan **Ad (anlık)** ekranı, mevcut **İçerik** modu ile aynı pencerededir. Dizin ve tepsi ayarlarından yerel kökler, dışlamalar, kısayol ve açılış modu seçilir. İlk tarama arka plandadır; sonraki açılışlarda cache hemen kullanılabilir. Varsayılan kökler yerel sabit sürücülerdir. Ağ/MFT/USN veya yönetici izni kullanılmaz.

Sonuçlar ad/yol/boyut/tarih/alaka ile artan veya azalan sıralanır. İlk1000 satır hazırlanır, kalanı sınırlı satır önbelleğiyle talep edilir;100.000+ sonuçta liste sanallaştırılır. Seçilenlerin içinde ara / Tüm bulunanların içinde ara dosya kümesini İçerik moduna aktarır (en fazla50.000 dosya; aşımda açıklama, sessiz kırpma yok). Kapsamı temizle kök taramasına döner. Geçici dosya kümesi geçmişe yazılmaz. Enter açar, Ctrl+Enter Gezgin'de gösterir, Ctrl+C yolları kopyalar; sağ tık ve kopyalama amaçlı sürükle-bırak vardır. v1'in bağlantı/özel ad/yürütülebilir/betik güvenliği korunur.

Kapatınca uygulama tepside kalır; menü Aç / Yeniden dizinle / Çıkış sunar. Ctrl+Alt+Space gösterir/gizler; ayarlanabilir, çakışma uyarısı vardır. İkinci örnek mevcut pencereyi açar. Windows ile başlat varsayılan kapalıdır; yalnız ayarlarda açıkça uygulanınca kendi HKCU Run kaydı yazılır. `--tray` gizli başlar, `--quit` aynı kullanıcıya ait çalışan örneğe normal çıkış sinyali gönderir. Gizlenince ön plan işleri iptal edilir, satırlar ve render aboneliği bırakılır; sorgu korunur. Gerçek oyun, DPI/tema ve kullanıcı etkileşimi adımları [MANUEL-TEST](docs/MANUEL-TEST.md) içinde ayrı tutulur.

Durum çubuğu öğe/sonuç sayısını, arama süresini ve tarama sırasında yaklaşık yüzdeyi gösterir. Henüz keşfedilmemiş alt dizinler nedeniyle toplam önceden bilinmez; yüzde, tamamlanan ve bilinen bekleyen dizin/köklerden hesaplanır. En çok250ms aralıkla işçi olayıyla güncellenir; boşta zamanlayıcı yoktur. Yalnız yüzde değişince sorgu tekrar çalıştırılmaz.

Sorgu: boşlukla AND, `!taslak`, `"İŞ rapor"`, alt dize, tüm ad için `* ?`, `ext:txt;md`, ikili birimlerle `size:>10mb`/`size:1kb..5mb`, `dm:bugun`/`dm:son7gun`/ISO tarih aralığı, `dosya:`/`klasor:`, `yol:` ve timeout'lu `regex:`. Düz/joker karşılaştırmada I/İ/ı/i eşittir; regex, sabit Türkçe kültüründe i/İ ve I/ı çiftlerini kullanır. Bozuk sorgu anlamlı hata verir; timeout kısmi sonuç yayımlamaz. Ayrıntılar [SPEC-V2](docs/SPEC-V2.md) varsayımlarındadır.

### Yapı ve hafiflik

`DosyaAra.Core.Index` adları ortak bloklu UTF-16 havuzunda, metadatayı referans içermeyen32baytlık kayıtlarda tutar. Girdi başına tam yol string'i saklanmaz. COW snapshot'lar değişmeyen blokları paylaşır. Sayısal yol/uzunluk sırası hazırlanır; sorgu adları kayıt sırasıyla tarar, yalnız küçük eşleşme bayraklarını sonuç sırasına yerleştirir. Bu yaklaşım dağınık ad havuzu erişimini kaldırır; bütün sonuç ID'leri korunur, kırpılmaz. Yollar yalnız talepte üretilir.

Oluşturucu doğrudan `FileSystemEnumerable` metadata kullanır; v1'in içerik okuyucusu/lease'i kullanılmaz. İşçi sayısı en fazla max(1,CPU/4), BelowNormal ve Windows background-mode'dur. Tam ekran/D3D/sunumda tarama, watcher olayları, cache yazma ve sıralama hazırlama duraklar. Cache açılışta oyun sırasında da aranabilir. Temiz işçi kernel beklemesindedir; gizli UI'de timer/animasyon yoktur. Reparse kök/atalar/çocuklar atlanır; düz metadata taraması eşzamanlı saldırgan değişikliklere karşı atomik/pinli görüntü sağlamaz. İçerik ve kabuk eylemleri v1 güvenli okuyucusundan geçer.

Cache sürüm2/SHA256/konfigürasyon özetiyle doğrulanır; bozuk/eski cache sıfırdan kurulur. No-follow parent-handle göreli temp+atomik değiştirme kullanılır.500ms olay grupları immutable fark yayımlar; kuyruk4096 ile sınırlı, taşma yalnız ilgili kökü yeniler. Tam tarama başlangıç, kullanıcı isteği, taşma veya en erken6saat+boşta durumuyla sınırlıdır. Checkpoint en az60sn aralıklı,5sn sakinleşme veya5dk sürekli değişim ardından yapılır. Ani kapanışta son delta kaybolabilir; başlangıç taraması toparlar.

### v2 ölçümleri — 2 Aralık 2026

Windows/i7-13700H, .NET8.0.34/SDK8.0.428, Release. Sentetik metadata; root/dizinler dahil tam500k/2M kayıt,500dosya/klasör,beş ad kökü (rapor/İŞ/foto/not/yedek),üç uzantı,yıl ve benzersiz sayısal son ek. İçerik dosyası oluşturulmaz. Dizinleme süresi metadata üretimi+sıralama hazırlama+canlı sayısal lookup kurmayı içerir. Orijinal snapshot scope dışına çıktıktan sonra cache yüklemesi ayrıca ölçülür.

| Ölçüm | 500.000 | 2.000.000 |
|---|---:|---:|
| Dizin hazırlama | 913,89ms | 3.556,62ms |
| Cache yükleme | 99,08ms | 294,79ms |
| Cache kayıt | 74,40ms | 260,88ms |
| Kapasite dahil kompakt yapı | 42,61MB | 169,84MB |
| Managed bellek artışı | 50,81MB | 202,69MB |
| Dizin çalışma kümesi artışı | 72,49MB | 217,86MB |
| Bütün console çalışma kümesi | 107,14MB | 252,22MB |

MB=1.000.000bayt. Dizin çalışma kümesi, ısınmış boş console sürecine göre GC sonrası farktır; snapshot, sayısal canlı lookup, hazırlanmış sıralar ve sorgu havuzları dahildir. Bütün süreç ayrıca gösterilir. Bu durağan tek snapshot ölçümü yoğun watcher değişiminde eski okuyucular bitene kadar oluşabilecek geçici ek belleği temsil etmez.

Her sorgu bütün sonuç ID'lerini alaka sırasıyla döndürür.30ısınma sorgusu ardından30örnekte nearest-rank p95 ölçülür. Bir ve iki milyon sorguları eşzamanlı başka test çalıştırmadan ayrı süreçlerde ölçüldü. Disk önbelleği/makinenin diğer işleri kontrol edilmedi; genel donanım garantisi değildir.

| Sorgu | 500k sonuç | 500k p95 ms | 2M sonuç | 2M p95 ms |
|---|---:|---:|---:|---:|
| rapor | 99.800 | 17,73 | 399.202 | 67,23 |
| txt | 166.335 | 14,62 | 665.336 | 78,27 |
| İŞ | 99.800 | 24,22 | 399.201 | 75,75 |
| 2026 | 166.464 | 15,28 | 665.867 | 77,04 |
| olmayan | 0 | 10,30 | 0 | 56,23 |
| rapor 2026 ext:txt | 9.513 | 14,98 | 38.051 | 55,56 |
| *rapor*2026*.txt | 9.513 | 80,58 | 38.051 | 293,05 |
| regex:^rapor.*[.]txt$ | 33.267 | 60,98 | 133.068 | 243,38 |

Tek terimli p95 sınırları30/120ms, dizin belleği90/300MB ve500k yükleme<1sn bu koşuda geçti. Isınma öncesi ilk `rapor` sorgusu43,56/142,37ms idi; p95 tablosu bu ilk sorgunun gecikmesini gizleyen bir soğuk başlangıç iddiası değildir. Önceki üç iyileştirme bu sınırı geçemedi ve durma kuralı uygulandı; hedef yeniden etkinleştirildikten sonra tanı taraması adların sıralı ID üzerinden dağınık okunmasının maliyetini gösterdi (aynı rapor eşleştirmesi sıralı kayıtta7,17ms,dağınık ad erişiminde31,77ms medyan). İlgili başarısız günlükler korunur; geçer sayılmaz.

Ham kayıtlar: `work/index-measurements/500000-001605b55df44c63a0d405215e844228/results.json`, `work/index-measurements/2000000-1737b00a2ff94ba38e5da834d03bba0c/results.json`, tanı `work/v2-scan-diagnostic.log` (Git dışında).

```powershell
. ./build-env.ps1
dotnet run -c Release --project DosyaAra.Benchmarks -- 500000
dotnet run -c Release --project DosyaAra.Benchmarks -- 2000000
dotnet test --filter FullyQualifiedName~IndexV2
```

20.000+ gerçek girdili test, ayrı tek iş parçacıklı `EnumerateFileSystemEntries`+basit referansla tüm DSL operatörlerini, Türkçe harfleri ve sıralamaları karşılaştırır. Cache roundtrip/bozuk dosya/sürüm, canlı oluştur/sil/yeniden adlandır/klasör taşı2sn tutarlılığı, tam ekran durakla/devam ve işçi önceliği testlidir. WPF testleri100k sanal sonuç, input heartbeat, eski sonucu bastırma, gizlenince iptal ve seçili/tüm içerik kümesini doğrular; shell/pano/registry için fake kullanılır.

V1 regresyon karşılaştırmasında eski Core (`c7b7360`, yalnız assembly adı farklı) ve güncel Core aynı süreçte farklı assembly alias'larıyla, aynı50.000 dosya/803.550.000bayt üzerinde çalıştırıldı. İki dışlanan ısınmadan sonra3×ABBA sırası (6eski+6yeni ölçüm) kullanıldı. Dosya/encoding/satır/metin/span/bağlam kümeleri bağımsız beklenen1000eşleşmeyle her koşuda birebir doğrulandı. Medyan eski **4,306395sn**, yeni **4,306150sn**; aynı düzeyde, sayısal olarak yeni/eski0,999943. Fark ölçüm oynaklığı düzeyindedir; genel hızlanma iddiası değildir. Ham sıralı süreler ve assembly SHA256 kimlikleri `work/content-comparison/results-20261202-110501-437bff06.json` içindedir. Fixture üretimi/doğrulama/temizleme zaman dışında; cache tahliyesi/önbellek ve diğer uygulamalar kontrol edilmez. Önceki yük altında15,25sn gibi tek başına elde edilmiş süreler bu eşleştirilmiş ölçümün yerine kullanılmaz.

Boşta CPU: güncel gerçek Release uygulaması `--tray` ile yalnız proje içi80dosyalık kök/özel cache/ayar dizininde başlatıldı. Cache hazır olup2sn sakinleştikten sonra **60,0096059sn** ölçüldü. `Process.TotalProcessorTime` sayacı bu aralıkta artmadı: ölçülen **%0,00** (`100×CPU/wall`, işlemci sayısına bölünmez; her koşulda mutlak sıfır CPU garantisi değildir). HWND görünür değildi; gerçek tepsi/hotkey/tek örnek servisleri açıktı. Kendi `--quit` sinyaliyle normal exit0 yaptı. Bütün WPF sürecinin bu koşudaki çalışma kümesi237,56MB'dı; bu sayı yukarıdaki dizin artışı değildir. İlk bağımsız ölçüm60,05287sn içinde15,625ms CPU,tek çekirdeğe göre%0,0260 vermişti. Ham güncel kayıt `work/idle-app-9655a142a79b48459ef116808b5be238/idle-results.json`, yeniden üretim betiği `work/Measure-Idle.ps1`; önceki kayıt `work/idle-app-b939a8dab3fd4042961f5e8c1cea2fc2/idle-results.json`.60sn sayacı yalnız uygulama sürecini kapsar; aynı makinedeki diğer uygulamaların CPU'sunu ölçmez.

Son kaynak doğrulaması: `dotnet build -c Release` **0uyarı/0hata**, varsayılan `dotnet test` **150/150 başarılı**, atlanan yok, **3,3130dakika** (`work/v2-complete-build.log`, `work/v2-complete-tests.log`). Yeni ilerleme API'si, gözlemci hatası, değişmeyen snapshot'ta sorguyu yeniden başlatmama ve50k uyarısını koruma regresyonları da dahildir. Bağımsız20.045 gerçek girdilik metadata taraması **19,046ms**, **5background işçisi** ile ölçüldü; fixture üretimi ve referans dolaşımı zaman dışındadır, metadata cache'i ısıktır ve disk süresine hedef konmamıştır.

Aynı tam koşuda değişmemiş v1 benchmark'ı50.000 dosya/803.550.000baytta bağımsız referansla aynı1000eşleşmeyi verdi: referans **16,889661sn**, paralel **2,874190sn**, **5,8763×** (2× kapısı geçer),17.396dosya/sn. İlk Core664,03ms,ilk UI koleksiyon gelişi639,93ms,gerçek WPF layout/raster karesi666,08ms. Bu süre farklı koşudaki eski tek bir mutlak süreyle karşılaştırılmaz; regresyon değerlendirmesi yukarıdaki aynı-fixture ABBA karşılaştırmasıdır.
