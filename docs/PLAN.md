# DosyaAra uygulama planı

> Uygulayıcı: executing-plans ile bu oturumda uygula. İlk taş e81764e ile tamamlandı; kullanıcının yeni etkin hedefi kalan 2–4. taşlarla DosyaAra v1'in tamamıdır.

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
- [x] Çoklu kök ekleme, tüm seçenek/süzgeçler, canlı sonuç ağacı, iptal ve atlananlar listesi.
- [x] Dosya→satır, vurgu ve önce/sonra bağlam; sağ önizleme ve sanallaştırma.
- [x] Kültür, hızlı arka arkaya arama, eski progress, seçimin korunması, büyük sonuç testi.
- [x] Build, tam test, Türkçe commit.

## 3. Kabuk, ayarlar ve güvenlik bütünleştirmesi

**Dosyalar:** App/Services/, ayar/kabuk testleri; SPEC varsayımları.
- [x] Gezgin'de göster, yolu kopyala, varsayılan programla aç; silme/değiştirme yok.
- [x] Son arama/ayar JSON'u AppData/DosyaAra; geliştirme/testte kök içi enjekte edilen hedef; bozuk JSON ve yazma hatası.
- [x] Gerçek pencere şablonları, erişim hataları, bağlantı ve kapatırken iptal; build/test/commit.

## 4. Performans ve v1 bitişi

- [x] 50.000 gerçek dosyalı, ~1 GB'a ölçeklenebilir sentetik ağaç; oluşturma/temizleme hariç arama/ref süreleri, hızlanma ve ilk sonuç süresi. En az 2× hedefi dürüst raporla; yöntemi/eşleşme sayısını README'ye yaz.
- [x] README kurulum/kullanım/güvenlik/ölçümler; docs/MANUEL-TEST.md gerçek UI, Gezgin, açma, clipboard, DPI/tema listesi.
- [x] Tüm SPEC ölçütleriyle son denetim; Release build, tam test, inceleme ve Türkçe commit. Push yok.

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

## v1 bütünleştirme kaydı

- Yeni etkin hedefle 2–4. taşlar uygulandı. WPF/MVVM, çoklu kök ve bütün süzgeçler, toplu canlı sonuç, ağaç/satır/bağlam, uzun satır kırpma, üç kabuk işlemi, ayarlar/geçmiş ve özgün simge eklendi. Kaynaklar aynı çalışma ağacında birlikte bütünleştirildi; bağımlı App servisleri arayüzle birlikte geliştirilir, güvenlik ve ölçüm kanıtları ayrı commit'lerle kaydedilir.
- ViewModel'in üç ilk testi eksik API'de kırmızı görüldü, uygulama sonrası geçti. Uzun satır vurgu testi de kırmızıdan yeşile geçirildi. Gerçek STA MainWindow şablonları, seçim/geçmiş/JSON, 20.000 isim sonucunda sanallaştırma doğrulandı.
- Son aktarımda UI input'unu bekleten toplu Drain(all) davranışı yeni input-heartbeat testiyle kırmızı görüldü; 128'lik gruplar arası UI yield ile düzeltildi. Geçersiz sayı girilip kapanınca son başarılı sorgunun korunması için regression kırmızı→yeşil yapıldı. Geç gelen progress son durumun üstüne yazmaz.
- İncelemenin önemli bulgusu ayar dizinindeki check/use junction yarışıydı. Kökten aşağı native lease, pinli parent altında tek çocuk oluşturma, no-follow dosya okuma ve CreateNew temp/atomik JSON ile kapatıldı. Dizin yeniden adlandırma ve junction hedefinin okunmaması/yazılmaması testleri geçti; inceleyici düzeltmede önemli açık bulmadı.
- NUL içeren tek uzunluklu BOM'suz örneğin UTF-16 sayılması regression ile kırmızı görüldü; BOM'suz sezgi yalnız çift uzunlukta uygulanır. BOM'lu bozuk UTF-16 hâlâ encoding hatasıdır. Eşleşmeyen satırlarda tahsis azaltımı (ArrayPool, Regex.EnumerateMatches) bağımsız 5.000 dosya referansından geçer.
- İlk 50.000/803.550.000 bayt Release ölçümü 2,0601× geçti; yüklü Debug ölçümü 12,1193× geçti ve ayrı UI raster karesi 14.694,76 ms ölçüldü. Sonraki daha hızlı referans koşusunda 0,9979× nedeniyle test başarısız oldu (40 testten39 geçti). Eşik/dataset düşürülmedi; per-file parent açılışı maliyeti aramaya özel 128 girişli LRU lease cache'iyle azaltıldı.
- Session testi önce eksik factory/motor kullanımıyla 5/5 kırmızı oldu; uygulama sonrası mevcut testlerle 44/44 non-performance geçti. Dizin veri yazma handle'ını engelleme testi kırmızıdan geçirildi; dir handle paylaşımı yalnız Read oldu. Aktif borrower evict edilmez, dispose/eviction pinleri bırakır; başarı/iptal/fatal oturum çıkışları testlidir. Son delta bağımsız incelemede önemli kusur göstermedi.
- Ruling: kalıcı indeks yerine yalnız arama ömürlü güvenli LRU — tekrar eden native ancestor maliyetini azaltırken reparse güvenliğini korumak için — maliyeti en fazla128 dizinin/atalarının geçici handle'ları ve dizin mutation paylaşım kısıtıdır. Scope tüm worker'lar bitince kapanır; farklı aramalar cache paylaşmaz.
- Son paylaşım düzeltmesi: tüm atalarda yalnız Read paylaşımı ayar JSON'unun atomik değişimini ve evict edilen dizinin yeniden adlandırılmasını engelledi (eski tam koşuda dört test). Kısıt yalnız cache'teki gerçek içerik klasörüne daraltıldı; atalar ve doğrudan ayar lease'leri Read|Write paylaşır, Delete paylaşmaz. Güncel Release non-performance testleri 45/45 geçti (`work/leaf-share-tests.log`); son kaynakla tam koşu ayrıca kaydedilir.
- Görsel kontrol yalnız üretilmiş proje içi iki klasörde yapıldı: UTF-8/UTF-16, satır açma, iki vurgu ve önce/sonra bağlam görüldü. Kendi notlar.txt örneği Gezgin'de seçildi, varsayılan Not Defteri'nde açılıp değiştirilmeden kapatıldı. UI ilk kare289 ms gösterdi (küçük örnek). Pano değiştirilmedi; DPI/tema maddeleri manuel listede açık. Ayarlar .local/preview-settings hedefindeydi, gerçek AppData kullanılmadı.
- Bir ek Debug derleme çalışan tam testin DLL'lerini kilitledi; bu tek yapılandırma çakışmasıydı. Canlı tam koşu durdurulmadı; diğer yapılandırmada küçük testler tamamlandı ve sonraki tam doğrulamalar sıraya alındı. Aktif süreç/session handle'ları doğrulanarak beklendi, gözlem zaman aşımı nedeniyle koşu yeniden başlatılmadı.

## Son doğrulama — v1

- Entegre kodla `dotnet build -c Release`: **0 uyarı, 0 hata** (`work/verified-v1-build.log`). Ardından `dotnet test --logger 'console;verbosity=detailed'`: **46/46 başarılı**, atlanan yok; 17,7586 dakika (`work/verified-v1-tests.log`). Son ayar koruması deltası aşağıda ayrıca kaydedilir.
- 5.000 gerçek dosyalı bağımsız File.ReadLines+Regex karşılaştırması dosya/satır/metin/aralık kümesini birebir doğruladı. Katastrofik regex timeout, <1 sn iptal, bağlantı güvenliği, tüm süzgeçler, kodlamalar, canlı sonuç ve gerçek WPF şablon/sanallaştırma testleri geçti.
- Önceki cache'li 50.000 dosya / **803.550.000 bayt** koşusunda referans **849,576897 sn**, paralel **44,865583 sn**, hızlanma **18,9360×**, **1.114 dosya/sn**; aynı **1.000 eşleşme** doğrulandı. İlk Core sonucu **881,44 ms**; ayrı aynı-fixture UI aramasında ilk koleksiyon gelişi **920,06 ms**, gerçek layout/raster ilk karesi **946,10 ms** (artış **26,04 ms**). Yük/cache denetlenmediğinden genel hız garantisi değildir; önceki başarısız ölçüm README'de korunur.
- Test fixture'ları kendi proje içi ağaçlarını temizledi. Gerçek kullanıcı verisi/pano/AppData değiştirilmedi. SDK/paket engeli yok; ağ/telemetri/yükseltme/push eklenmedi. Manuel DPI/tema ve pano kullanıcı adımları MANUEL-TEST.md'de işaretlenmeden bırakıldı; tümünün elle yapıldığı iddia edilmez.
- 2–4. taşlar aynı bütünleşik çalışma ağacında geliştirildi ve yukarıdaki ortak build/tam test ile doğrulandı; her commit için ayrı checkout/benchmark koşulmadı. İkinci taş App+bağımlı servisler/Core iyileştirmelerini, üçüncü taş güvenlik/ayar testleri ve varsayımları, dördüncü taş ölçüm testi ve bitiş belgelerini kaydeder. İlk taşın e81764e kaydı korunur; push yapılmaz.
- Son inceleme, settings leaf'te share3'ün yerinde reparse değişimini engellemediğini gösterdi. Gerçek GENERIC_WRITE açma testi kırmızı oldu; ayar lease leaf'i share1'e geri döndü. Atomik File.Move bu korumayla çakıştığından JSON önce bellekte hazırlanıp OPEN_ALWAYS|OPEN_REPARSE_POINT, share0 native handle'ında doğrulandıktan sonra doğrudan yazılır. Hardlink hedefini değiştirmeme testi de kırmızı görüldü; normal dosya ve Links==1 doğrulaması truncate öncesine eklendi. Cache/motor/benchmark yolu değişmedi. Bu geri alınabilir tercih ayar kaydının atomikliğinden vazgeçer; kesintide bozuk JSON varsayılanlarla açılır, SPEC/README bu sınırı açıklar. İnceleyici junction düzeltmesinde başka önemli kusur bulmadı.
- **Son kaynak doğrulaması:** `dotnet build -c Release` **0 uyarı/0 hata**, `dotnet test --logger 'console;verbosity=detailed'` **46/46 başarılı**, atlanan yok, **2,8645 dakika** (`work/final-v1-build.log`, `work/final-v1-tests.log`). Son 50.000 dosya ölçümü: referans **22,497924 sn**, paralel **3,047099 sn**, **7,3834×**, **16.409 dosya/sn**, aynı **1.000 eşleşme**; ilk Core **559,24 ms**, ilk UI koleksiyon gelişi **939,31 ms**, ilk gerçek layout/raster karesi **1.154,14 ms**, artış **214,83 ms**. Son değişiklikten sonra tüm testler yeniden çalıştı; ardından yalnız belgeler ve commit kayıtları değişti.

# DosyaAra v2 kilometre taşları

**Kapsam:** [SPEC-V2.md](SPEC-V2.md). İlk teslim v2.1 idi; etkin tam v2 hedefiyle v2.2–v2.4 sürdürülür. v1 Search ve testlerinin davranışı korunur; mevcut kullanıcı ikon tercihi değiştirilmez. NuGet bağımlılığı eklenmez. Bütün yeni test ağaçları ve günlükleri proje içi `work/` altındadır.

## v2.1 — Sıkıştırılmış Core dizini, oluşturucu ve sorgu
**Dosyalar:** Core/Index/CompactFileIndex.cs, FileIndexBuilder.cs, BackgroundWork.cs, IndexQuery.cs, IndexQueryParser.cs, IndexSearchEngine.cs; Tests/IndexV2/*; README v2 ilk taş bölümü.
**Arayüzler:** CompactFileIndex (tek char havuzu + 32 baytlık kayıtlar; parent/name-offset/length/size/UTC-ticks/flags), GetName(id) span, GetPath(id) talepte string. FileIndexBuilder.BuildAsync(IndexBuildOptions, IUserStateProvider?, CancellationToken) → IndexBuildResult. IndexQueryParser.TryParse/Parse; IndexSearchEngine.Search(snapshot, query, sort, descending, token) → IndexSearchResult (yalnız ID dizisi/hata).
- [x] Her iki şartnameyi tam oku, SDK kontrolü ve değişiklikten önce v1 tam test: 46/46 yeşil (`work/v2-v1-baseline.log`).
- [x] Önce kompakt model/sorgu API iskeleti ve kırmızı testler; parent zinciri/yol, immutable snapshot, Unicode ve tam yol saklamama.
- [x] FileSystemEnumerable ile doğrudan metadata taraması; reparse kök/ata/çocuk, ağ ve dışlamalar; erişim/silinme sayacı. v1 WindowsSearchFileSystem/lease kullanılmaz.
- [x] Ayrı BelowNormal + Windows background-mode işçileri, en fazla max(1,CPU/4); fake kullanıcı durumu ile tam ekran durakla/devam/iptal. Boşta işçi/timer bırakma.
- [x] AND, !, tırnak, alt dize/joker, ext/size/dm, dosya/klasor/yol, timeout'lu regex; anlamlı hatalar ve tüm sıralamalar.
- [x] work altında en az 20.000 gerçek girdide bağımsız EnumerateFileSystemEntries referansı; bütün sorgu/operatörler, Türkçe I, sınırlar, bozuk sorgu, timeout ve iptal.
- [x] Yapı tahsis/bellek kanıtı (tam yol tutulmaması, kayıt 32 bayt); Release build + v1 dahil tam test, kaynak incelemesi, Türkçe yerel commit; push yok.

## v2.2 — Kalıcılık, güncellemeler ve arka plan yaşam döngüsü
- Uygulama ayrıntısı: immutable 1024 kayıt/65536 char blokları, COW güncellemeler; işçi içinde sayısal hash+çocuk bağlantıları, dosya başına yol/string yok. Root/metadata tekrar taraması aynı düşük öncelikli işçide en fazla CPU/4 toplam tarama işçisiyle çalışır.
- Önbellek: sürüm/konfigürasyon anahtarı/SHA256, doğrulanmış ham bloklar; no-follow ve parent-handle göreli CreateNew temp + FileRenameInformationEx atomik değiştirme. Mevcut kullanıcı dosyalarına yazılmaz; yalnız uygulamanın index.bin dosyası.
- Olay kuyruğu en fazla4096, sabit500ms pencere; taşma yalnız ilgili kökü yeniler. Tam tarama başlangıç/taşma/kullanıcının isteği/altı saat+boşta ile sınırlıdır. Temizken tek işçi kernel beklemesindedir. Checkpoint en az60sn arayla,5sn sakinleşme veya5dk sürekli değişimden sonra; tam ekran durumunda yazma da durur.
- [x] Sürümlü/doğrulamalı index.bin, atomik tmp+move; bozuk/eski sürüm testleri. Ayar JSON alanları UI ile v2.3 içinde bütünleştirilir.
- [x] Kök başına no-follow izleme, 500ms toplu olaylar, immutable fark/snapshot; oluştur/sil/yeniden adlandır/taşı2sn tutarlılık ve taşma toparlama.
- [x] Oyun sırasında olay işleme de duraklar; açılış/taşma/boşta en erken6saat dışında tam tarama yok; build/test/commit.

## v2.3 — Ad modu, içerik köprüsü ve tepsi
- [x] Varsayılan Ad/İçerik modu, tek kutu, vurgulu sanal100k+ sonuç, ilk1000 ve tembel kalanlar, sayaç/süre.
- [x] Açık dosya kümesi desteğini v1 Search'e geriye uyumlu genişlet; seçili/tüm en fazla50k sonuçta içerik eşleşmesi altküme testi.
- [x] Shell eylemleri/kopyalama/sürükleme v1 güvenliğiyle; tepsi/tek örnek/ayarlanabilir Ctrl+Alt+Space/HKCU Run varsayılan kapalı.
- [x] Gizliyken UI timer/animasyon ve gereksiz transparency/shadow yok; v1 regresyon + UI/lifecycle testleri, build/test/commit.

## v2.4 — Ölçümler ve tam v2 bitişi
- [x] 500k/2M sentetik metadata: dizinleme, yükleme500k<1sn, bellek≤90/300MB; sorgu p95<30/120ms, üç terim/joker/regex ve gerçek disk tarama süresi.
- [x] Boşta60sn CPU ortalaması<%0,5; native öncelik ve fake tam ekran yaşam döngüsü; v1 50k içerik benchmark regresyonu yok.
- [x] README ve MANUEL-TEST v2, tüm ölçütlerin son denetimi, Release build + tam test, Türkçe commit; push yok.

## v2.3 doğrulama kaydı

- Ad/İçerik anahtarı, sanal sonuçlar, içerik kümesi, ayarlar ve tepsi bütünleşti. Eski MainWindow kurucusu v1 testlerinin İçerik davranışını korur. Gizliyken ön plan işi iptal edilir, render aboneliği ve satırlar bırakılır; başlangıç kaydı yalnız açık ayar uygulamasında yazılır.
- Release build0uyarı/0hata (`work/v2-stage3-build.log`), v1 dahil tam Release test **144/144**,13,3723dakika (`work/v2-stage3-release-full.log`). Aynı50k/803.550.000bayt v1 ölçümü referans577,962070sn,paralel15,252336sn,37,8933×,aynı1000eşleşme; ilk Core542,36ms,UIkare643,23ms. Bu yüklü koşu mutlak regresyon yokluğunu kanıtlamaz; eşleştirilmiş karşılaştırma v2.4'te açık.
- STA testlerinde100k sonuçta sanallaştırma/sınırlı satır önbelleği,inputheartbeat,eski sonucu bastırma,gizlenince iptal,içerik köprüsü ve fake kabuk eylemleri geçti. Bitmap incelemesinde saydam ad paneli zemini açık palete sabitlendi; güncel IndexV2 odaklı koşu99/99 geçti.
- Gerçek gizli Release uygulaması80proje içi dosya ile60,0528701sn bekledi:15,625ms CPU,tek çekirdeğe göre%0,0260187; pencere görünmedi,kendi--quit komutuyla exit0. Ham kayıt `work/idle-app-b939a8dab3fd4042961f5e8c1cea2fc2/idle-results.json`. Büyük dizin belleği/gecikmesi bu kanıtla sağlanmış sayılmaz.

## v2.4 durma kaydı — 2 Aralık 2026 (geçmiş)

- Üç iyileştirme denemesi: sayısal yol/uzunluk sırası ve hazırlanmış literal eşleştirme; sorgu tamponlarının havuzlanması; kayıt/span erişim kopyalarının azaltılması. Son500k rapor/txt/İŞ p95 sırasıyla64,07/47,48/61,02ms;30ms sınırı geçilmedi. Üç denemede dur talimatı uyarınca yeni düzeltme/ölçüm başlatılmadı. Sonuçlar README'de; bu taş tamamlanmadı.
- Son kaynakla performans dışı Release test145/145 geçti.500k dizin çalışma kümesi artışı79.597.568bayt/yükleme76,72ms hedef içindedir; bununla gecikme başarısı iddia edilmez. Sayısal cache/arama optimizasyonları ve benchmark projesi henüz commit edilmemiş çalışma ağacındadır.
- Açık:500k p95,2M ölçümleri,gerçek disk süre raporu,v1 eşleştirilmiş50k regresyon karşılaştırması,güncel kaynakla son tam build/test ve tamamlanma denetimi. ABBA aracı `work/content-comparison/` altında derlendi; çalıştırılmadı. v2.3'ün c996a84 commit'i korunur; push yapılmadı.

## v2.4 yeniden başlama ve son kabul — 2 Aralık 2026

Yukarıdaki durma kaydı geçmiş koşuyu anlatır. Kullanıcı hedefi yeniden etkinleştirince çalışma sürdürüldü. Ayrı tanı koşusunda aynı500k literal tarama, kayıt sırasıyla7,17ms; sıralanmış ID üzerinden dağınık ad havuzu erişimiyle31,77ms medyan verdi. Sorgu kayıt/ad havuzunu sırayla tarayıp yalnız sayısal eşleşme bayraklarını önceden hazırlanmış sıraya yerleştirecek biçimde düzeltildi. Bütün sonuçlar korunur. Sayısal cache sırası snapshot hazırlamada hesaplanır ve sürüm2 ile saklanır; metadata güncellemesinde paylaşılır, eklemelerde yeni ID'ler birleştirilir.

- 500k/2M tek terim en yüksek p95 **24,22/78,27ms**; sınırlar30/120ms. Dizin çalışma kümesi artışı **72,49/217,86MB**, sınırlar90/300MB.500k yükleme **99,08ms**, hedef<1sn. Üç terim/joker/regex,ilk sorgu,dizin hazırlama ve bellek yöntemleri/ham JSON yolları README'dedir. İlk sorgu43,56/142,37ms olduğu ayrıca belirtilir; p95 soğuk başlangıç garantisi değildir.
- V1 aynı50k/803.550.000bayt fixture'da3×ABBA ile6eski+6yeni koşuda aynı1000dosya/encoding/satır/metin/span/bağlam kümelerini verdi. Eski medyan4,30639495sn,yeni4,3061504sn; ölçüm oynaklığı düzeyinde aynı performans. Ham sıralar ve assembly kimlikleri `work/content-comparison/results-20261202-110501-437bff06.json` içindedir; genel hızlanma iddiası yapılmaz.
- Son durum çubuğu denetimiyle tarama yüzdesi eklendi; bilinmeyen toplam nedeniyle yaklaşık olarak etiketlenir. İşçi en çok250ms aralıkla olay üretir, boşta timer yoktur. Gözlemci IO hatası fataldir; aynı snapshot'ta yalnız durum değişince sorgu tekrar çalışmaz. İki regresyon RED→GREEN oldu;50k uyarısının durum yenilemesinde kaybolmaması ayrıca RED→GREEN doğrulandı. İlk fazdaki fazladan dispatcher beklemesi mevcut kuyruklu testte deadlock yaptı; yalnız kendi ProgressVerify testhost'u durduruldu, fazladan bekleme kaldırıldı, ilgili29test ve ardından tüm testler geçti. Bu yarım koşu başarı sayılmaz.
- Son kaynakla **Release0uyarı/0hata**, varsayılan **dotnet test150/150**, atlanan yok, **3,3130dakika** (`work/v2-complete-build.log`, `work/v2-complete-tests.log`).20.045 gerçek girdide bütün DSL sorguları bağımsız referansla aynı; gerçek disk metadata taraması **19,046ms/5background işçisi**, fixture/referans dışında ölçüldü. V1 değişmemiş50k testi referans16,889661sn/paralel2,874190sn,5,8763× ve aynı1000eşleşme verdi; ilk Core664,03ms/gerçek WPF kare666,08ms.
- Son Release uygulaması gerçek tepsi/hotkey/mutex ile yalnız80proje içi dosyada gizli başladı. Cache hazır+2sn sonrası **60,0096059sn** CPU sayacı artmadı: ölçülen%0,00<%0,5 (mutlak sıfır garantisi değildir). Kendi--quit sinyaliyle normal exit0. Bütün WPF süreci237,56MB; bu değer dizin artışıyla karıştırılmaz. Ham kayıt `work/idle-app-9655a142a79b48459ef116808b5be238/idle-results.json`.
- Öncelik/native background mode,fake tam ekran durakla/devam,2sn watcher,bozuk/eski cache,50k içerik altkümesi,100k WPF sanallaştırma/input ve gizlenince iş bırakma testleri geçti. Güncel kaynak incelemesinde kritik/önemli kusur kalmadı. Gerçek oyun/DPI/kullanıcı OS etkileşimleri MANUEL-TEST'te işaretlenmeden bırakılır; otomatik/fake kanıt elle yapılmış gibi gösterilmez. Kaynaklar ve belgeler son Türkçe yerel commit ile kaydedilir; push yapılmaz. Kullanıcının mevcut harici ikon ayarı commit dışındadır.

## v2.1 tasarım kararları
Adlar tek UTF-16 char havuzuna kopyalanır; kayıt başına string/nesne yoktur. Root prefix yalnız root kaydında bulunur, dosya yolları parent zincirinden yazılır. Geçici çalışma kuyruğu yalnız dizin ID'leri taşır. Native enum doğrudan span'ı havuza kopyalar; FileInfo/DirectoryInfo veya dosya başına tam yol üretilmez. Sorgular immutable snapshot üstünde kilitsiz okur; yol yalnız yol filtresi/sıralaması ya da çağıran istediğinde scratch buffer/string olarak üretilir. UI/kalıcılık/izleyici bu taşta başlatılmaz.

## v2.1 doğrulama ve bitiş kaydı — 1 Aralık 2026

- SDK8.0.428 mevcut. Her iki şartname tam okundu; kaynak değişmeden `dotnet test` v1 **46/46** geçti (`work/v2-v1-baseline.log`,2,0561dakika). Yeni kod yalnız Core/Index ve Tests/IndexV2 altındadır; v1 Search/okuyucu/test kaynakları değiştirilmedi. Kullanıcının App csproj ikon değişikliği korunup commit dışında bırakıldı.
- İlk contract koşusu eksik parser API'sinde derleme hatasıyla kırmızı görüldü (`work/v2-contract-red.log`); model/parser sonrası5 test geçti. Bağımsız gerçek fixture20.000 dosya ve alt dizinlerdir; tüm DSL operatörleri ve dört metadata sıralamasının iki yönü ayrı EnumerateFileSystemEntries + basit referansla eşleşti. Tarih sıralamasındaki ilk fark NTFS'nin yeni dizin metadata okumalarından çıktı; fixture tarihleri açıkça sabitlenip her kaydın UTC ticks'i de referansla karşılaştırıldı.
- Bağımsız inceleme üç önemli kusuru buldu: literal dışlamanın alt dize sayılması, MoveNext içindeki atlanan girdilerde pause/cancel eksikliği ve regex kaynak normalizasyonunun aralık/kaçış semantiğini değiştirmesi. Üç ayrı regression **3/3 kırmızı**, düzeltmeler **4/4 yeşil** oldu (`work/v2-review-red.log`, `work/v2-review-green.log`). Regex artık deseni değiştirmeden sabit Türkçe kültürünün i/İ ve I/ı çiftlerini kullanır; çağıranın kültürü finally ile korunur.
- Ek incelemede açık seçilen iç kökün üst dışlaması/erişim hatasıyla kaybolması düzeltildi: ayrı regression kırmızı, hariç tutulan alt kök ve ACL-engelli üst dizin testleri yeşil (`work/v2-nested-red.log`, `work/v2-nested-green.log`). Ziyaret takibi yalnız seçilen köklerde tutulur; tüm dizin yolları için set kurulmaz. Son sınırlı yeniden incelemede açık önemli kusur bulunmadı.
- İlk77 testlik tam koşuda76 geçti; yalnız yeni ACL fixture temizliği başarısızdı, v1 benchmark'ı geçti. Testin unmodified ACL nesnesini geri yazmasının etkisiz olması giderildi; yalnız kendine ait deny kuralı kaldırılarak kirli ACL geri yazılır. Kalan kendi boş fixture'ı doğrulanmış iki boş dizin silme işlemiyle temizlendi. Son koşuda bütün fixture'lar kendi proje içi verisini temizledi.
- **Son kaynakla** `dotnet build -c Release`: **0 uyarı/0 hata** (`work/v2-final-build.log`). Ardından tam `dotnet test --logger 'console;verbosity=detailed'`: **78/78 başarılı**, atlanan yok, **2,6438 dakika** (`work/v2-final-tests.log`).32 yeni test; gerçek referans,32bayt referanssız kayıt/500k kompakt depolama≤90MB, öncelik/background-mode, başlangıç/orta/atlanan girdide tam ekran pause, devam ve iptal, junction/ata/kök, ACL/hata sayacı, regex timeout/semantik ve eşzamanlı aramalar kapsanır.
- Değişmeyen v1 benchmark:50.000 dosya/803.550.000bayt/1.000 eşleşme; başlangıç paralel2,377915sn, son paralel2,292714sn; son referans7,538885sn, **3,2882×**, ilk Core578,22ms, ilk gerçek WPF layout/raster753,21ms. Veri ve2× eşiği korunur; yük/cache denetlenmediğinden genel hız garantisi değildir.
- Yalnız v2.1 tamamlandı. Kalıcılık/watcher/ad UI/tepsi ve500k/2M süreç çalışma kümesi/p95/60sn CPU kapıları sonraki taşlarda açıktır. README/SPEC-V2 varsayımları/MANUEL-TEST kapsamı güncellendi. Türkçe yerel commit; push yok.

## v2.2 doğrulama kaydı — 1 Aralık 2026

- Tam v2 hedefiyle kalıcılık/canlı dizin uygulandı; COW bloklar, sayısal lookup, bounded olay kuyruğu, 500ms toplama, oyun kapısı, 6saat/boşta bakım ve kök başına taşma toparlama testlidir. Ruling: ayar JSON alanları UI'deki kullanımlarıyla birlikte v2.3'e taşındı; Core cache konfigürasyon anahtarı alır, uygulama kök/dışlama anahtarını oluşturur.
- Katman değişimleri eski snapshot'ı değiştirmez; 20k dosyalı bağımsız sorgu/sıralama referansı tekrar geçti. Cache sürüm/bozulma/konfigürasyon değişimi, 20k kayıt roundtrip, eşzamanlı eski/yeni okuyucu, yazarken iptal/temp temizliği, junction ve hardlink hedefini değiştirmeme doğrulandı.
- İnceleme bulguları oyun açıkken cache yüklemesinin de durması ve sonradan erişilen kökte watcher eksikliğiydi; iki regression kırmızıdan yeşile döndü (work/v2-live-review-red.log, work/v2-live-review-green.log). Son yeniden incelemede önemli bulgu kalmadı. Cache checkpoint'leri en az60sn aralıklı birleştirilir; temizken polling yoktur.
- İçerik köprüsünün Core hazırlığı da testlidir: ExplicitFiles null/boş/50k sınırı, v1 güvenli okuyucuyla sorgu altkümesi, eksik/dizin/tekrar ve süzgeç davranışı. WPF köprüsü bu kayıtta tamamlanmış sayılmaz.
- dotnet build -c Release: **0 uyarı/0 hata** (work/v2-stage2-build.log). Ardından tam dotnet test: **93/93 başarılı**, atlanan yok, **9,4063 dakika** (work/v2-stage2-full.log). Bu koşu v2.3 arayüz dosyaları derlenmeden alınmıştır; bu commit'in Core/test kapsamı için kanıttır.
- Aynı50k/803.550.000bayt/1000eşleşme v1 benchmark'ı referans370,143585sn/paralel6,547404sn,56,5329×; ilk Core489,79ms, gerçek WPF kare577,53ms. 2× kapısı geçti; bu yüklü koşunun mutlak paralel süresi başlangıçtaki2,377915sn'den uzundur. Yük/cache kontrol edilmedi; aynı/daha iyi mutlak performans kanıtı olarak sunulmaz, v2.4'te karşılaştırma açık kalır.
