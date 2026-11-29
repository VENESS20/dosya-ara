# DosyaAra uygulama planı

> Uygulayıcı: executing-plans ile bu oturumda uygula; kullanıcının açık talebi ilk taşı bitirmektir. Sonraki taşlar bu teslimin dışındadır.

**Amaç:** SPEC.md'deki salt okunur Windows arama uygulamasını kilometre taşlarıyla geliştirmek.
**Mimari:** Core, enjekte edilen ISearchFileSystem üzerinden dizinleri gezer, sınırlı kuyruktan paralel dosya arar. Kodlama ve içerik eşleştirme arayüzden bağımsızdır; değişmez dosya/satır sonuçları canlı bildirilebilir. WPF ilk taşta yalnız bilgilendirme kabuğudur.
**Teknoloji:** C#/.NET 8, WPF/MVVM, xUnit. **Şartname:** [SPEC.md](SPEC.md).

## Ortak sınırlar

- Tek kök bu projedir; CLI/NuGet/TEMP çıktıları `.local/`, günlükler `work/` altında. Her dotnet çağrısından önce `. ./build-env.ps1`.
- Uygulamada dosya yazma/silme/taşıma, indeks, arşiv/Office/PDF çıkarma, ağ/telemetri, yükseltme ve başka ürünün görünüm/kodu yoktur.
- Test yalnız kendi benzersiz geçici dizinini/fake reader'ı kullanır ve kendi verisini temizler. Reparse/junction izlenmez.
- Her taş Release build + tam test + Türkçe yerel commit; push yok. Başlangıçta Git deposu yoktur; kökte yerel Git oluşturulur.

## İnceleme odağı

1. UTF-16 NUL baytları ikili sanılmamalı; BOM ve BOM'suz sezgi ayrı testlenmeli.
2. Örnekleme penceresinden sonraki NUL veya bozuk kodlama önceki eşleşmeleri yayımlamamalı.
3. Sınırlı kuyruk, iptal veya callback hatasında üretici/işçileri kilitlememeli.
4. Kültür değişince Türkçe İ/ı sonuçları değişmemeli; karakter aralıkları UTF-16 offset olmalı.
5. Çok uzun satır, sıfır uzunluklu regex ve katastrofik geri izleme sınırsız beklememeli.

## 1. Çözüm, Core arama motoru, kodlama ve bağımsız doğruluk

**Dosyalar:** DosyaAra.sln; üç csproj; Core/FileSystem/, Core/Search/, Core/Text/; Tests/EncodingTests.cs, SearchTests.cs, ReferenceTests.cs, WindowsFileSystemTests.cs; README.
**Arayüz:** ISearchFileSystem.GetEntry/EnumerateDirectory/OpenRead(path, token); SearchEngine.SearchAsync(SearchOptions, IProgress<FileSearchResult>?, IProgress<SearchProgress>?, CancellationToken) → Task<SearchResult>. Options çoklu kök, recursion/exclusion, wildcard ad, literal/regex/case/whole-word, uzantı/boyut/UTC tarih ve işçi/timeout sınırlarını taşır. Sonuç: dosya→satır no/metin/UTF-16 eşleşme aralıkları ve bir önceki/sonraki bağlam; hata/ikili sayaçları ve iptal durumu.

- [x] SDK kontrolü ve kök içi ortam; üç proje/referans ve WPF kabuğu.
- [x] Önce API iskeleti ve kırmızı testler: encoding, literal/regex/tam kelime/case/Türkçe, ad wildcard ve metadata süzgeçleri.
- [x] UTF-8/BOM ve UTF-16 LE/BE; BOM'suz UTF-16 için belgeli sezgi; geç NUL/bozuk bayt, boş ve çok uzun satır testleri.
- [x] Salt okunur Windows adaptörü: bağlantı/junction ve ataları takip etme; erişim/silinmiş girdi, uzun/Unicode yol testleri.
- [x] Sınırlı paralel dosya kuyruğu, canlı dosya sonuçları, tutarlı son sayaçlar; çakışan köklerde aynı yol bir kez. İptal <1 sn, fatal callback'te bütün işler durur.
- [x] Regex derleme doğrulaması ve sınırlı match timeout; kötü regex'in dosyayı hatayla atladığı test.
- [x] En az 5.000 gerçek dosyalı ağacın sonuçlarını ayrı File.ReadLines + Regex referansıyla dosya/satır/aralık olarak karşılaştır; bağlam ve satır numaraları ayrıca doğrulansın.
- [x] Release build, tam test, kaynak incelemesi, README'de ilk taşın sınırları ve Türkçe commit.

## 2. MVVM ve canlı WPF arayüzü

**Dosyalar:** App/ViewModels/, Views/, Controls/; STA/viewmodel testleri.
- [ ] Çoklu kök ekleme, tüm seçenek/süzgeçler, canlı sonuç ağacı, iptal ve atlananlar listesi.
- [ ] Dosya→satır, vurgu ve önce/sonra bağlam; sağ önizleme ve sanallaştırma.
- [ ] Kültür, hızlı arka arkaya arama, eski progress, seçimin korunması, büyük sonuç testi.
- [ ] Build, tam test, Türkçe commit.

## 3. Kabuk, ayarlar ve güvenlik bütünleştirmesi

**Dosyalar:** App/Services/, ayar/kabuk testleri; SPEC varsayımları.
- [ ] Gezgin'de göster, yolu kopyala, varsayılan programla aç; silme/değiştirme yok.
- [ ] Son arama/ayar JSON'u AppData/DosyaAra; geliştirme/testte kök içi enjekte edilen hedef; bozuk JSON ve yazma hatası.
- [ ] Gerçek pencere şablonları, erişim hataları, bağlantı ve kapatırken iptal; build/test/commit.

## 4. Performans ve v1 bitişi

- [ ] 50.000 gerçek dosyalı, ~1 GB'a ölçeklenebilir sentetik ağaç; oluşturma/temizleme hariç arama/ref süreleri, hızlanma ve ilk sonuç süresi. En az 2× hedefi dürüst raporla; yöntemi/eşleşme sayısını README'ye yaz.
- [ ] README kurulum/kullanım/güvenlik/ölçümler; docs/MANUEL-TEST.md gerçek UI, Gezgin, açma, clipboard, DPI/tema listesi.
- [ ] Tüm SPEC ölçütleriyle son denetim; Release build, tam test, inceleme ve Türkçe commit. Push yok.

## Tasarım kararları (ilk taş)

Belleğe bütün dosyayı almak yerine StreamReader satır akışı seçildi; çok dosyada sınırlı paralellik ve kuyruk kullanılır. Salt ad araması içerik açmaz. Regex CultureInvariant ve timeout'ludur; tam kelimede Unicode harf/işaret/rakam/alt çizgi sınırı kullanılır. Alternatif kalıcı indeks kapsam dışıdır; tek işçi uygulaması bağımsız referansa bırakılır. Belirsizlikler SPEC sonuna kaydedilir; kullanıcı ilk taşı uygulamayı zaten yetkilendirdiğinden ek tasarım onayı istenmez.

## İlk taş uygulama ve doğrulama kaydı — 29 Kasım 2026

- Önkoşul `dotnet --list-sdks`: 8.0.428 ve 10.0.403 görüldü; global.json ile .NET 8 seçildi. Başlangıçta kaynak/çözüm/Git yoktu; kullanıcının kökte çalışma talimatıyla yerinde çalışıldı, başka worktree oluşturulmadı. Yerel Git kökte oluşturuldu; push yapılmaz.
- API iskeletine karşı ilk 19/19 test beklenen NotImplementedException ile kırmızı oldu (`work/red-tests.log`). İlk uygulama 19/19, Windows bağlantı/uzun yol/silinmiş dosya testleri 23/23; kısa okumalar, parçalanan UTF-8 karakteri, geç UTF-16 NUL/bozuk veri ve eşzamanlı bağımsız aramalar eklenince 25/25 geçti.
- İnceleme tek önemli kusur buldu: aynı dizin farklı harfle veya extended-prefix ile verilince tekrar taranıyordu. Gerçek regresyon 2 yerine 6 dosya bulup kırmızı oldu (`work/alias-red.log`). Windows Volume GUID + file ID ile yalnız dizinler tekilleştirildi; harfe duyarlı ayrı dizinler/hardlink dosya yolları korunur. İlgili test yeşile döndü. UNC/ağ kökleri açılmadan reddedilir; ek iki testle 28/28 oldu. İnceleyici düzeltmeyi yeniden okudu, başka önemli açık bildirmedi.
- Ruling: Windows fiziksel dizin kimliği, özel reader'da opsiyonel kimlik/tam yol — harf duyarlı dizinleri yanlış birleştiren IgnoreCase yol karşılaştırmasından kaçınmak için — maliyeti dizin başına ek metadata sorgusudur. Ağ özelliği kapsam dışı olduğundan UNC ve ağ sürücüleri reddedilir.
- Son `dotnet build -c Release`: **0 uyarı/0 hata** (`work/verified-release-build.log`). Son `dotnet test` Debug tam koşusu **28/28 başarılı**, atlanan yok (`work/review-fixed-tests.log`, 28,0830 sn). `dotnet test -c Release --no-build` de **28/28 başarılı** (`work/release-tests.log`, 27,9170 sn). Son kaynak değişikliğinden sonra alınan kanıttır; sonrasında yalnız belgeler güncellendi.
- Bağımsız gerçek referans: 5.000 dosya/25 alt klasör, dört kodlama (UTF-8/BOM, UTF-16 LE/BE); literal case-sensitive/insensitive, tam kelime ve regex/Türkçe için File.ReadLines+Regex eşleşme kümesi dosya/satır/metin/başlangıç/uzunluk olarak birebir eşleşti. Önce/sonra bağlam ayrıca doğrulandı; referans Core yardımcılarını çağırmaz.
- İptal testi <1 sn sınırını sağlar; dolu kuyrukta iptal/fatal callback testleri bitişte bütün işlerin durduğunu sınar. Katastrofik `(a+)+$` 30.000 karakterde 10 ms timeout ile atlanır. Yalnız kendi geçici dosyaları oluşturuldu; junction hedefi izlenmedi, native handle'lar kapandıktan sonra fixture'lar temizlendi. Test fixture kökü yardımcı betik olmadan da projenin `.local/tmp` dizinine sabitlenir.
- Core WPF/paket bağımsızdır; test paketlerinin MIT/Apache lisansları kök içindeki restore metadata/lisanslarından doğrulandı. App yalnız bilgi penceresidir. Kullanıcı verisi aranmadı/değiştirilmedi, gerçek AppData'ya yazılmadı; ağ/telemetri/yükseltme/kalıcı dosya işlemi eklenmedi.
- İlk taş tamamlandı. İşlevsel WPF/MVVM, kabuk/ayarlar, manuel UI listesi, 50.000 dosyada ≥2× hızlanma ve ilk sonucun ekrana düşmesi ölçümleri **2–4. taşlarda açık** bırakıldı; bunlar tamamlandı/ölçüldü diye gösterilmez.
