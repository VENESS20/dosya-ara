# DosyaAra şartnamesi (v1)

Windows masaüstü uygulaması: seçilen klasörlerde dosya ADLARINDA ve dosya İÇERİKLERİNDE hızlı arama yapar, eşleşmeleri bağlamıyla gösterir. Bu klasör (proje kökü) tek başına bir projedir; dışındaki hiçbir şeye dokunma.

## İşlev referansı
Bu uygulamanın işlev referansı FileLocator Pro'nun arama tarafıdır: çok klasörde içerik arama, düzenli ifade (regex), dosya türü/boyut/tarih süzgeçleri, eşleşme satırlarını önizleme, Gezgin'e geçiş. Sadece bu işlevi örnek al. Ad, simge, arayüz ve kod bize ait olacak.

### Kapsam dışı (v1)
Kalıcı dizin/indeks servisi, arşiv (zip) içi arama, Office/PDF içerik çıkarma, değiştir (replace) işlemi, bulut/ağ, dosya değiştirme/silme.

## Önkoşul
`dotnet --list-sdks`; .NET 8 yoksa DUR ve söyle.

## Teknoloji
C# / .NET 8, WPF, MVVM. `DosyaAra.Core` (arama motoru, kodlama tespiti, süzgeçler; arayüzsüz), `DosyaAra.App`, `DosyaAra.Tests` (xUnit). NuGet yalnız MIT/Apache/BSD. Ağ ve telemetri YOK.

## Özellikler (v1)
1. Birden fazla klasör ekle, alt klasörler dahil/hariç, dışlanacak klasör kalıpları (`node_modules`, `.git`, `bin`, `obj` varsayılan).
2. Ad arama (joker `*`, `?`) ve içerik arama (düz metin, büyük/küçük harf, tam kelime, regex). İkisi birlikte kullanılabilir.
3. Süzgeçler: uzantı listesi, boyut aralığı, değiştirilme tarihi aralığı.
4. Canlı sonuçlar: tarama sürerken eşleşen dosyalar listeye düşer; iptal edilebilir; arayüz donmaz.
5. Sonuç ağacı: dosya → eşleşen satırlar (satır no, vurgulu eşleşme, öncesi/sonrası bağlam satırı). Seçince sağda önizleme.
6. Sağ tık: Gezgin'de göster, yolu kopyala, varsayılan programla aç.
7. Kodlama tespiti: UTF-8/BOM, UTF-16; ikili dosyalar içerik aramasında atlanır (NUL tespiti). Erişilemeyen dosyalar atlanır ve sayılır.
8. Son aramalar ve ayarlar `%AppData%\DosyaAra` altında JSON.

## Güvenlik kuralları
Uygulama hiçbir dosyayı değiştirmez/silmez/taşımaz. Sembolik bağlantı ve junction takip edilmez. Yönetici izni isteme. Testler kullanıcının gerçek dosyalarına dokunmaz.

## Doğrulama (bitiş ölçütleri)
- `dotnet build -c Release` hatasız, `dotnet test` hepsi geçmeli.
- Doğruluk: bilinen içerikli gerçek geçici ağaçta (en az 5.000 dosya, içine gömülü bilinen eşleşmeler) bulunan eşleşme kümesi, bağımsız basit referans aramayla (tek iş parçacıklı `File.ReadLines` + `Regex`) birebir aynı olmalı; satır numaraları doğru olmalı. Regex, tam kelime, büyük/küçük harf, Türkçe karakterler (İ/ı), joker ad arama, süzgeçler, ikili dosya atlama, kodlama (UTF-8/BOM/UTF-16), çok uzun satır, boş dosya, aramanın ortasında silinen dosya, iptal (1 sn altında durma) test edilmeli.
- Performans ölçümü (README'ye yaz): 50.000 dosyalık (toplam ~1 GB'a kadar ölçeklenebilir) sentetik ağaçta içerik arama süresi, çok iş parçacıklı sürümün referansa göre hızı; hedef en az 2 kat hızlı. İlk eşleşmenin ekrana düşme süresi de ölçülsün.
- Hatalı/zararlı regex'e karşı (katastrofik geri izleme) eşleşme başına zaman aşımı (Regex match timeout) olmalı ve test edilmeli.
- `README.md` ve `docs/MANUEL-TEST.md`.

## Çalışma kuralları
`docs/PLAN.md` içinde kilometre taşları; her taşta build+test, sonra Türkçe commit; push etme; klasör dışına dokunma; belirsizlikleri sona "Varsayımlar" başlığıyla yaz.

## Varsayımlar

- İlk taşta App yalnız bilgilendirme WPF kabuğudur. İşlevsel MVVM/arama arayüzü, kabuk, ayar JSON'u ve 50.000 dosya performansı sonraki taşlarda yapılır; ilk taş gerçek okuyucu ve 5.000 dosya doğruluğunu içerir.
- Ad/exclusion kalıbı tüm dosya/klasör adına uygulanır; alt klasör kalıpları yol değil son klasör adıdır. Açıkça seçilmiş kök dışlanmaz. Adlar harfe duyarsız, kültürden bağımsız eşleşir. Aynı tam yol tekrar görülürse bir kez aranır; hardlink yolları ayrı kalır.
- Null/boş içerik sorgusu ad/metadata aramasıdır. İçerik eşleşmesi satır bazlı; satır no 1 tabanlı, karakter aralığı .NET UTF-16 offsetidir. Önce/sonra birer bağlam satırı tutulur. Regex CultureInvariant; tam kelimede Unicode harf/işaret/rakam/alt çizgi kullanılır. Boyut/tarih aralıkları dahildir.
- Kodlama BOM öncelikli UTF-8/UTF-16 LE/BE'dir; BOM'suz UTF-16 yalnız belgeli ASCII ağırlıklı NUL sütun sezgisiyle tanınır. Geç NUL/bozuk kodlama tüm dosyanın geçici eşleşmelerini iptal eder. UTF-32/legacy ANSI kapsam dışıdır; kesin otomatik kodlama garantisi yoktur.
- Canlı sonuç bir dosya tamamen doğrulandıktan sonra yayımlanır. İptal yalnız tamamlanmış dosya sonuçlarını korur; callback hatası diğer işleri durdurur. Regex timeout 100 ms varsayılan, 1–500 ms aralığındadır. Beklenmeyen programlama hataları atlanan dosya sayılmaz.
- Native okuyucu bağlantılı ataları kontrol edip okuma sırasında handle ile sabitler; yeniden adlandırma geçici engellenebilir. Dosyalar yalnız okunur. Test fixture temizliği yalnız kendine ait proje içi geçici dizinleri kapsar; kullanıcı dosyalarına yazma değildir.
- Windows dizinleri Volume GUID ve file ID ile tekilleştirilir; yol harfi/uzun yol öneki farkı yinelenen tarama üretmez. Bu kimlik dosyalara uygulanmaz, hardlink yolları ayrı aranır. UNC/extended UNC ve ağ sürücüleri IO öncesi reddedilir. Özel dosya sistemi adaptörü kimlik vermezse tam yol tekilleştirmesi kullanılır.
- v1 arayüzü sanallaştırılmış dosya→satır TreeView ve salt okunur vurgulu önizlemedir. Dosya callback'leri dispatcher'a en çok 128'lik gruplarla aktarılır; son aktarımda da input/layout'a sıra verilir. UI canlı geliş sırasını, Core son görüntüsü yol sırasını korur.
- Uzun satır UI'de ilk eşleşmenin çevresinden kısaltılır: sonuç satırında yaklaşık 240, önizlemede 12.000, bağlamda 2.000 karakter ve en çok 256 görünür vurgu. Core tam satırda arar ve sonuçları kısaltmaz; sıfır uzunluklu eşleşme UI'de dik çizgiyle gösterilir.
- UI boyutları tam bayt, tarihleri seçilen yerel günün başlangıcı/sonu dahil olarak alır ve UTC'ye çevirir. Son 12 arama saklanır; açılış/geçmiş seçimi yalnız alanları doldurur. Geliştirmede DOSYAARA_SETTINGS_DIRECTORY ile proje içi hedef kullanılır. Ayar JSON'u 1 MB ile, kalıcı sorgu listeleri 128 öğe ile sınırlıdır; geçersiz alanlarda son geçerli kayıt korunur.
- Ayar dizini top-down native lease ile sabit tutulur; eksik doğrudan çocuk yalnız parent pinned iken oluşturulur. Yükleme no-follow dosya handle'ıyla yapılır; Save JSON'u önce bellekte hazırlar; native no-follow dosya handle'ında normal dosya ve tek hardlink doğrulamasından sonra doğrudan yazar. Dizin yazma/reparse koruması kayıt boyunca tutulur. Kayıt atomik değildir; ani kesinti/IO hatası JSON'u bozabilir ve sonraki açılışta varsayılanlar kullanılır. Bu ayar yazımı şartnamedeki AppData gereksiniminin istisnasıdır; aranan dosyalar değiştirilmez.
- Kabuk işlemleri yalnız gerçek yerel dosyalarda çalışır. Link, sondaki nokta/boşluk ve aygıt adı gibi Shell'in farklı yorumlayabileceği yollar reddedilir; bilinen yürütülebilir/betik uzantıları varsayılan açma menüsünden başlatılmaz. Diğer uzantı ilişkileri ve açılan programın davranışı varsayılan uygulamaya aittir. Silme/taşıma/replace komutu yoktur.
- 50.000 dosyalı benchmark varsayılan yaklaşık 804 MB'tır (64 dolgu satırı/dosya); satır sayısı 83'e çıkarılarak yaklaşık 1,04 GB'a ölçeklenebilir. Kurulum/temizleme hariç, referans önce paralel sonra ölçülür; cache/yük kontrol edilmez. İlk UI kare ölçümü ayrı aynı-fixture aramasında gerçek WPF layout+bitmap raster ile yapılır; fiziksel monitör scanout süresi değildir.
