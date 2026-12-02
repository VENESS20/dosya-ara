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

## v2 — Core geliştirme durumu

`DosyaAra.Core.Index`, v1 içerik aramasından bağımsız ad dizinini sağlar. WPF ekranında **Ad (anlık)** ve **İçerik** modları vardır; açılış varsayılanı Ad'dır. Dizin ve tepsi ayarlarından yerel kökler, dışlamalar, kısayol ve açılış modu seçilir. İlk tarama arka planda yapılır; sonraki açılışlarda kayıtlı dizin hemen kullanılabilir.

Ad sonuçları sanallaştırılır; ilk1000 satır hazırlanır, kalanı sınırlı satır önbelleğiyle talep edilir. Seçilenlerin içinde ara / Tüm bulunanların içinde ara dosya kümesini İçerik moduna aktarır (en fazla50.000 dosya, aşımda açıklama; sessiz kırpma yok). Kapsamı temizle eski kök taramasına döner. Geçici dosya kümesi kalıcı geçmişe yazılmaz. Enter açar, Ctrl+Enter Gezgin'de gösterir, Ctrl+C yolu kopyalar; sağ tık ve kopyalama amaçlı sürükle-bırak da vardır. Shell güvenliği v1 ile aynıdır.

Pencere kapatılınca tepside kalır; tepsi Aç / Yeniden dizinle / Çıkış sunar. Ctrl+Alt+Space gösterir/gizler; ayarlanabilir ve çakışma uyarısı vardır. İkinci örnek mevcut pencereyi etkinleştirir. Windows ile başlat varsayılan kapalıdır; yalnız ayarlarda açıkça uygulanınca kendi HKCU Run kaydı yazılır. `--tray` gizli başlar, `--quit` aynı kullanıcıya ait çalışan örneğe normal çıkış sinyali gönderir. Gizlenirken ön plan aramaları iptal edilir, satırlar ve render aboneliği bırakılır; sorgu metni korunur.

```csharp
using DosyaAra.Core.Index;

var built = await new FileIndexBuilder().BuildAsync(new IndexBuildOptions
{
    Roots = new[] { @"C:\ornek" }
}, cancellationToken: token);
var query = IndexQueryParser.Parse("rapor ext:txt;md !taslak size:1kb..5mb");
var result = new IndexSearchEngine().Search(built.Index, query, IndexSort.Name,
    cancellationToken: token);
if (!result.Succeeded) Console.WriteLine(result.Error);
foreach (int id in result.Ids.Take(1000)) Console.WriteLine(built.Index.GetPath(id));
```

Adlar ortak bloklu UTF-16 havuzunda, metadata referans içermeyen 32 baytlık kayıtlarda tutulur; dosya başına tam yol string'i yoktur. Snapshot değişmez; eşzamanlı aramalar paylaşabilir. Yol filtreleri ve sıralama tekrar kullanılan span tamponlarıyla çalışır. Oluşturucu düz `FileSystemEnumerable` metadata kullanır; v1'in ağır içerik okuyucusunu veya lease cache'ini çağırmaz. İşçi sayısı en çok CPU/4 (en az 1), BelowNormal ve Windows background-mode; tam ekran/D3D/sunumda duraklar. İş bitince işçiler kapanır, boşta timer/polling bırakılmaz. Reparse kök/atalar/çocuklar atlanır; düz enumerasyon eşzamanlı saldırgan dosya sistemi değişikliklerine karşı atomik/pinli görüntü sağlamaz.

Sorgular boşlukla AND, `!`, çift tırnak, alt dize, tüm ad için `* ?`, `ext:txt;md`, ikili birimle `size:>10mb`/`size:1kb..5mb`, `dm:bugun`/`dm:son7gun`/ISO tarih aralığı, `dosya:`/`klasor:`, `yol:` ve ad üzerinde timeout'lu `regex:` destekler. Düz/joker sorguda Türkçe I/İ/ı/i eşittir; regex Türkçe i/İ ve I/ı çiftlerini kullanır. Detaylı gramer/sınırlar [SPEC-V2](docs/SPEC-V2.md) varsayımlarındadır. Geçersiz sorgu `TryParse` ile anlamlı hata verir; regex timeout bütün sorguyu hatayla bitirir. Ad/yol/boyut/tarih ve alaka sıralaması vardır.

Yeni doğruluk testleri `work/` altında 20.000 gerçek dosya ve alt klasörlerde ayrı tek iş parçacıklı `EnumerateFileSystemEntries` + basit eşleştirme referansı kullanır; tüm DSL operatörlerini ve artan/azalan sıralamayı karşılaştırır. Türkçe I, kötü sorgu, gerçek katastrofik regex, timezone/gün sınırı, concurrent arama, iptal, junction, işçi önceliği ve oyun sırasında duraklama/devam test edilir. 500k sentetik kayıtta kapasite dahil kompakt dizi depolaması≤90MB kontrol edilir; bu süreç çalışma kümesi ölçümü değildir. 2M bellek/latency, ikili yükleme ve 60 sn idle CPU ölçümleri sonraki taşlarda açık kalır.

```powershell
. ./build-env.ps1
dotnet test --filter FullyQualifiedName~IndexV2
```

1 Aralık 2026 doğrulaması: .NET SDK 8.0.428; değişiklik öncesi v1 **46/46**, son tam `dotnet test` **78/78** (32 yeni test dahil, atlanan yok, 2,6438 dakika). Son `dotnet build -c Release` **0 uyarı/0 hata**. Yerel ham günlükler `work/v2-v1-baseline.log`, `work/v2-final-build.log`, `work/v2-final-tests.log` içindedir (Git dışı).

v1'in değişmemiş 50.000 dosya/803.550.000 bayt benchmark'ı aynı 1.000 eşleşmeyi doğruladı: başlangıç paralel 2,377915sn, son paralel 2,292714sn; son referans 7,538885sn, hızlanma 3,2882× (2× eşiği korunur). Son ilk Core sonucu 578,22ms, gerçek WPF layout/raster karesi 753,21ms. Kaynak/dataset/eşik değişmedi; yük ve disk önbelleği kontrol edilmediğinden bu fark genel bir hızlanma garantisi değildir. v2 büyük dizin/idle CPU hedefleri yukarıda belirtildiği gibi henüz ölçülmemiştir.

v2.2 Core: sürümlü/SHA256 doğrulamalı cache no-follow parent-handle göreli temp+atomik değiştirme ile tutulur. Canlı izleyici 500ms olay gruplarını immutable COW bloklarla yayımlar; kuyruk4096 ile sınırlıdır, taşma ilgili kökü yeniler. Oyun sırasında tarama/olay işleme/yazma durur; kayıtlı sonuçlar açılışta aramaya hazırdır. Checkpoint en az60sn aralıklı,5sn sakinleşme veya5dk sürekli değişimden sonra; ani kapanışta son delta cache'e geçmemiş olabilir, başlangıç taraması toparlar. Yeni ayar/arayıcı bütünleştirmesi henüz tamamlanmış sayılmaz.

v2.2 son doğrulama: Release **0 uyarı/0 hata**, tam test **93/93**,9,4063dakika (work/v2-stage2-build.log ve work/v2-stage2-full.log). V1'in aynı50k dosya benchmark'ı referans370,143585sn/paralel6,547404sn,56,5329× ve aynı1000eşleşme verdi; ilk Core489,79ms/gerçek WPF kare577,53ms.2× kapısı geçer; mutlak paralel süre başlangıçtaki2,377915sn'den uzundur. Yük/cache kontrol edilmediğinden bu kayıt mutlak performans regresyonu olmadığının kanıtı sayılmaz; son karşılaştırma ve v2 büyük dizin/idle ölçümleri açık kalır.
