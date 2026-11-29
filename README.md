# DosyaAra — ilk kilometre taşı

Windows için salt okunur dosya adı/içerik arama uygulamasının Core motoru, kodlama tespiti ve doğruluk testleri hazırdır. WPF projesi şu anda **yalnız bilgilendirme kabuğudur**; işlevsel arama arayüzü, kabuk işlemleri ve ayar kaydı sonraki kilometre taşlarındadır. [Şartname](docs/SPEC.md), [plan ve uygulama kaydı](docs/PLAN.md).

## Önkoşul ve komutlar

Windows ve .NET 8 SDK gerekir. `dotnet --list-sdks` ile SDK **8.0.428** doğrulandı; global.json bu özellik bandının güncel yamalarını seçer. SDK kendiliğinden kurulmaz. Proje kökünde PowerShell:

```powershell
. ./build-env.ps1
dotnet --list-sdks
dotnet build -c Release
dotnet test --logger 'console;verbosity=detailed'
dotnet run --project DosyaAra.App
```

Her terminalde önce build-env.ps1 yükleyin: CLI home, NuGet önbellekleri ve TEMP/TMP yalnız kökün `.local/` dizinine gider. CLI telemetrisi, sertifika oluşturma, araç PATH ve workload bildirimleri kapatılır. İlk test paketi restore'u NuGet erişimi gerektirebilir; uygulama/Core ağ veya telemetri kodu içermez. `.local/` ve `work/` Git dışında tutulur. Testler Windows gerektirir; fixture'lar yardımcı betik kullanılmasa bile bu projenin `.local/tmp` dizinini bulur ve dışarıda fixture oluşturmayı reddeder.

## Yapı ve Core kullanımı

- DosyaAra.Core (net8.0): WPF/paket bağımlılığı olmadan SearchEngine, ISearchFileSystem, WindowsSearchFileSystem, kodlama ve süzgeçler.
- DosyaAra.App (net8.0-windows, WPF): bu aşamada yalnız açıklama penceresi; dosya taramaz, AppData yazmaz.
- DosyaAra.Tests (net8.0, xUnit): bellekte sahte FS ve kendine ait gerçek geçici dosyalar. Kullanıcı verileri aranmaz/değiştirilmez; kendi fixture'ları sonunda temizlenir.

```csharp
var engine = new SearchEngine(new WindowsSearchFileSystem());
var options = new SearchOptions {
    Roots = new[] { @"C:\benim-klasorum" },
    NamePattern = "*.txt",
    ContentPattern = "aranan metin",
    MaxParallelism = 4
};
var result = await engine.SearchAsync(options,
    matches: new Progress<FileSearchResult>(file => { /* tamamlanmış dosya sonucu */ }),
    cancellationToken: cancellationToken);
```

Options doğrulama/regex derleme IO başlamadan yapılır; arama arka plana geçer. Çoklu kök ve alt klasör seçimi vardır. Windows dizinleri Volume GUID + dosya kimliğiyle tekilleştirilir: farklı harf/uzun yol öneki veya iç içe kökler aynı dizini tekrar aratmaz; büyük/küçük harfe duyarlı ayrı dizinler korunur. Özel reader kimlik sağlamazsa tam yol kullanılır. Varsayılan dışlamalar node_modules, .git, bin, obj'dir ve doğrudan klasör adına joker kalıp olarak uygulanır; açıkça kök verilen klasör dışlanmaz. Ad kalıbı tüm dosya adına uygulanır: `*` herhangi uzunluk, `?` tek karakter; harfe duyarsız ve kültürden bağımsızdır. Uzantılar `txt`/`.txt` listesi; boyut ve UTC değiştirme tarihi sınırları dahildir.

Null/boş ContentPattern yalnız ad/metadata aramasıdır, dosya açılmaz. Dolu içerik sorgusu satır bazındadır: literal veya regex; case ve tam kelime seçilebilir. Regex CultureInvariant'dır; Türkçe İ/ı için Türkçe dilsel eşitleme yapılmaz. Tam kelime sınırında Unicode harf, işaret, rakam ve alt çizgi kelime karakteridir. Regex varsayılan 100 ms, API'de 1–500 ms eşleşme zaman aşımına sahiptir; sonsuz timeout reddedilir. Zaman aşımı dosya hatası olarak sayılır, o dosyanın geçici eşleşmeleri atılır.

Dosya sonuçları satır numarası (1 tabanlı), metin, UTF-16 offset/uzunluk eşleşmeleri ve bir önceki/sonraki satır bağlamını taşır. Sıfır uzunluklu regex eşleşmeleri korunur. Çok satırlı regex araması yoktur. Dosya tamamen doğrulanınca canlı dosya sonucu yayımlanır; bu sayede sondaki NUL/bozuk kodlama önceki satırları yanlış sonuç olarak yayımlamaz. Canlı dosya callback'leri paralel işçilerden gelebilir; alıcı thread-safe olmalı veya UI bağlamında Progress<T> oluşturmalıdır. Sonuç dosyaları sonda deterministik yol sırasındadır; canlı sıra garanti edilmez.

FilesExamined içerik/metadata süzgeci uygulanmadan önce işçi tarafından ele alınan gerçek dosyaları, FilesMatched yayımlanan başarılı dosyaları sayar. BinaryFilesSkipped ayrı, erişim/dizin/bozuk kodlama/regex timeout Issues ve Errors altında sayılır. İptal exception yerine IsCancelled ve tamamlanmış dosyalardan tutarlı kısmi sonuç döndürür; yarım dosya yayımlanmaz. Beklenmeyen programlama/callback hatası diğer işleri iptal eder ve hepsi durduktan sonra çağırana iletilir.

## Kodlama ve güvenlik sınırları

- UTF-8 (BOM'lu/BOM'suz), UTF-16 LE/BE desteklenir. İlk 8192 baytta BOM önceliklidir. BOM'suz UTF-16 için en az iki bayt çifti, bir sütunda en az %30 NUL, diğerinde en çok %5 NUL olan ASCII ağırlıklı sezgi kullanılır. BOM'suz keyfi metnin kodlamasını kesin bilmek mümkün değildir; CJK ağırlıklı BOM'suz UTF-16 tanınmayabilir. Legacy ANSI/Windows-1254 ve UTF-32 bu sürümün kapsamı değildir.
- UTF-16 tespitinden önce ham NUL kontrolü yapılmaz. UTF-8 örneklemesinde veya çözülmüş metnin herhangi yerinde NUL ikili sayılır; bozuk kodlama hata olarak atlanır. Örneklemenin ortasında kesilen UTF-8 karakteri sonraki baytlarla tamamlanır. Seek gerekmeyen akışlar desteklenir.
- Native Windows okuyucusu reparse/junction hedefini ve bağlantılı ataları izlemez. Dizinleri kökten aşağı OPEN_REPARSE_POINT ile açıp türünü kontrol eder; no-share-delete handle'larıyla okuma boyunca yeniden adlandırmayı engeller. Dosya açılışı da reparse hedefini takip etmez. Geçici paylaşım kısıtı bitiş/iptalde kalkar. Unicode ve uzun `\\?\` yollar desteklenir.
- UNC, extended UNC ve ağ sürücüsü kökleri açılmadan reddedilir; ağ bu sürümün kapsamı dışındadır.
- Yalnız metadata/içerik okuma vardır. Dosya yazma/değiştirme/silme/taşıma, yönetici izni, indeks, kabuk işlemleri ve AppData kaydı bu taşta yoktur. Testte silinen/taşınan veriler yalnız testin kendi oluşturduğu fixture'lardır. Dosya içeriğinin dış süreç tarafından değiştirilmesi engellenmez; arama atomik disk görüntüsü değildir. Farklı hardlink yolları ayrı aranır.
- Dosya bütünü metin olarak belleğe alınmaz; satır akışı kullanılır. Ancak tek çok uzun satır ve bütün eşleşmeler/bağlamları bellekte tutulur; sınırsız büyüklükte girdi için sabit bellek garantisi verilmez. Sınırlı dosya kuyruğu varsayılan 256, işçi sayısı 2–16 (API'de 1–64). Bloke işletim sistemi IO'su zorla kesilemez; iptal testleri iptale duyarlı okuyucuyla <1 sn doğrulanır.

## Doğrulama

Önce eksik API'ye karşı 19 testin beklenen başarısızlığı görüldü. İlk uygulamada 19/19; Windows güvenlik testleriyle 23/23 geçti. İnceleme ve ek sınır testleriyle **28/28** oldu. Dizin takma yol regresyonu düzeltmeden önce 2 yerine 6 sonuç üreterek başarısız oldu; kimlikle tekilleştirmeden sonra geçti. Son doğrulama kaydı PLAN.md'dedir.

5.000 gerçek dosya, 25 alt klasör, UTF-8/BOM ve UTF-16 LE/BE karışımıyla dört bağımsız karşılaştırma yapılır: literal case-insensitive, literal case-sensitive, tam kelime ve regex/Türkçe. Referans ayrı Directory.EnumerateFiles + File.ReadLines + Regex döngüsüdür; üretim kodlama/matcher/süzgeç/traversal kodunu kullanmaz. Her eşleşmenin tam yolu, satır no, metni, başlangıcı ve uzunluğu birebir karşılaştırılır; önce/sonra bağlam ayrıca doğrulanır.

Diğer testler: wildcard ve metadata sınırları, Türkçe kültür, sıfır uzunluklu regex, 300.000 karakterli satır, geç NUL/bozuk kodlama, eksik/kilitli dosya, junction döngüsü ve bağlantılı ata, Unicode/uzun yol, canlı sonuç, sınırlı paralellik, dolu kuyrukta iptal ve fatal callback, kötü/katastrofik regex.

50.000 dosya/1 GB ölçek ve **2× hızlanma**, ilk sonucun ekranda görünme süresi henüz ölçülmedi; bunlar sonraki taşın ölçütleridir. Buradaki doğruluk testi çalışma süresi bir performans/hızlanma iddiası değildir. İşlevsel UI, ayarlar, kabuk ve manuel UI/DPI kontrol listesi sonraki taşlara aittir.

## Paket lisansları

Yalnız test projesi paket kullanır: Microsoft.NET.Test.Sdk 17.8.0 (MIT), xunit 2.5.3 ve xunit.runner.visualstudio 2.5.3 (Apache-2.0). Core/App yalnız .NET/WPF kullanır.
