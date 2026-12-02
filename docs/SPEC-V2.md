# DosyaAra v2 şartnamesi — anlık ad arama (dizin) eklentisi

v1 (docs/SPEC.md) çalışıyor ve testleri geçiyor; ONU BOZMA. v2, mevcut içerik aramaya Everything tarzı **anlık dosya adı arama** modunu ve tepside yaşayan çalışma biçimini ekler. Bu klasör tek başına bir projedir; dışındaki hiçbir şeye dokunma. v1'deki "Kalıcı dizin/indeks servisi kapsam dışı" maddesi v2'de kalkar; diğer kapsam dışı maddeler ve v1'in güvenlik kuralları geçerlidir.

## İşlev referansı
Everything (voidtools) tarzı: bir kez dizinle, sonra adı yazdıkça anlık sonuç. Sadece işlev; ad, simge, arayüz ve kod bize ait.

### Kapsam dışı (v2)
NTFS MFT/USN günlüğü okuma (yönetici izni gerektirir; kesinlikle yapma), ağ/bulut sürücüleri, dosya silme/taşıma/yeniden adlandırma, HTTP/FTP sunucusu, eklenti sistemi, Office/PDF içerik çıkarma.

## Önkoşul
`dotnet --list-sdks`; .NET 8 yoksa DUR ve söyle. Önce `dotnet test` ile v1'in bozulmadığını doğrula; her kilometre taşında v1 testleri yeşil kalmalı.

## Mimari
- `DosyaAra.Core` içine yeni ad alanı `DosyaAra.Core.Index`: dizin yapısı, oluşturucu, sorgu ayrıştırıcı, arama, kalıcılık, izleyici. v1 `Search` ad alanına dokunma (gerekirse yalnız genişlet).
- Dizin oluşturma ve izleme, v1'in güvenli okuyucusunu (`WindowsSearchFileSystem`, dizin kilitleri/lease) KULLANMAZ; bu okuyucu içerik okumak için ağır ve yavaştır. Dizin için düz `FileSystemEnumerable` (salt okuma, yeniden ayrıştırma noktası/junction takip edilmez) kullanılır. İçerik arama v1'deki güvenli okuyucuyla aynen devam eder.
- Arayüz: `MainWindow`'a mod anahtarı: **Ad (anlık)** ve **İçerik** (mevcut ekran). Ad modunda tek metin kutusu + sanallaştırılmış sonuç listesi (ad, yol, boyut, tarih). Varsayılan açılış modu ayarlanabilir (varsayılan: Ad).
- Entegrasyon: Ad modunda bir sonuç seçimi/çoklu seçimi için **"Bulunanların içinde ara"** düğmesi: içerik aramasının kök listesi yerine seçilen dosya kümesini (veya sorgu sonuç kümesinin tamamı, üst sınır 50.000 dosya) kullanır. Core'da `SearchOptions`'a "açık dosya listesi" desteği eklenir (v1 davranışı değişmez).

## Özellikler
1. **Kökler:** Varsayılan tüm yerel sabit sürücüler (`DriveType.Fixed`); kullanıcı sürücü/klasör ekleyip çıkarabilir. Dışlama kalıpları (varsayılan: `$Recycle.Bin`, `System Volume Information`, `Windows\WinSxS`; `node_modules`, `.git` seçmeli). Sembolik bağlantı/junction takip edilmez.
2. **Dizin:** Yönetici izni olmadan paralel tarama. Bellekte sıkıştırılmış yapı: tüm adlar tek büyük havuzda, girdi başına parent indeksi + boyut + son değişme tarihi + bayrak. Tam yol string'i SAKLANMAZ, üst zincirden gerektiğinde üretilir.
3. **Kalıcılık:** `%AppData%\DosyaAra\index.bin` ikili anlık görüntü, atomik yazım (tmp + move). Açılışta yükle (500.000 girdi < 1 sn), arama hemen kullanılabilir; arkada sessiz yeniden tarama ve fark uygulama. Bozuk/eski sürüm dosyada çökmeden sıfırdan dizinler.
4. **Canlı güncelleme:** Kök başına `FileSystemWatcher` (tampon taşarsa o kök için planlı yeniden tarama), olaylar 500 ms'lik toplu işlemle uygulanır. Arama asla bloklanmaz (okuma kilitsiz/immutable segment veya çok kısa kilit).
5. **Sorgu dili:** Boşlukla ayrılmış terimler AND; büyük/küçük harf duyarsız (Türkçe İ/ı doğru) alt dize; joker `*` `?`; `ext:txt;md`, `size:>10mb`, `size:1kb..5mb`, `dm:bugun`/`dm:son7gun`/`dm:2025-01-01..2025-06-30`, `klasor:` (yalnız klasör), `dosya:` (yalnız dosya), `yol:` (tam yolda ara), tırnaklı ifade, `!terim` dışla, `regex:` (zaman aşımlı). Sıralama: ad, yol, boyut, tarih (artan/azalan) ve alaka (ad başında eşleşen ve kısa ad önce).
6. **Sonuç listesi:** sanallaştırılmış (100.000+ sonuçta akıcı), eşleşme vurgulu ad. İlk 1000 sonuç hemen, kalanı tembel.
7. **Eylemler:** Enter aç, Ctrl+Enter Gezgin'de göster, Ctrl+C yolu kopyala, sağ tık menüsü, sürükle-bırak. v1'in kabuk güvenlik kuralları (yürütülebilir/betik uzantıları açılmaz, link/özel ad reddi) aynen geçerli.
8. **Tepsi ve kısayol:** Genel kısayol (varsayılan `Ctrl+Alt+Space`, ayarlanabilir, çakışırsa uyarı) pencereyi açar/kapatır. Pencere kapanınca uygulama tepside çalışmaya devam eder; tepsi menüsü: Aç, Yeniden dizinle, Çıkış. Tek örnek (mutex). "Windows ile başlat" seçeneği (HKCU Run; varsayılan kapalı).
9. **Ayarlar:** v1'in `settings.json`'ına yeni alanlar eklenir (geriye uyumlu; eski dosya bozulmadan okunur). Dizin ayarları: kökler, dışlamalar, kısayol, açılış modu.
10. **Durum çubuğu:** "120.340 öğe • güncel" / "taranıyor %45", sonuç sayısı, arama süresi (ms).

## Hafiflik kuralları (ZORUNLU — kullanıcı oyun oynarken arka planda açık duracak)
- Arka plan tarama/yeniden tarama işçileri `ThreadPriority.BelowNormal` + Windows arka plan modu (`SetThreadPriority(THREAD_MODE_BACKGROUND_BEGIN)`), en çok `max(1, ProcessorCount/4)` iş parçacığı. Kullanıcı aramıyorken CPU %0'a yakın.
- Tam ekran uygulama/oyun ön plandayken (`SHQueryUserNotificationState`: tam ekran/D3D/sunum) arka plan tarama ve izleme olay işleme DURAKLAR, oyun bitince devam eder. Kısayol yine çalışır.
- Pencere gizliyken arayüzde zamanlayıcı/animasyon çalışmaz.
- Çalışma kümesi: 500.000 girdi ≤ 90 MB, 2.000.000 girdi ≤ 300 MB (dizin için; v1 içerik araması ayrı). Gereksiz string tahsisi yok (`ReadOnlySpan<char>`/havuz).
- Sürekli periyodik tam tarama YOK: açılışta bir kez + izleme taşarsa + en çok 6 saatte bir (boştayken).
- DropShadowEffect/gereksiz AllowsTransparency yok.

## Güvenlik kuralları
v1'dekiler aynen: hiçbir kullanıcı dosyasını değiştirme/silme/taşıma/yeniden adlandırma, yönetici izni isteme, ağ/telemetri yok, testler kullanıcının gerçek dosyalarına dokunmaz (yalnız proje içi `work/`). Erişim reddi sessizce atlanır ve sayılır.

## Doğrulama (bitiş ölçütleri)
- `dotnet build -c Release` hatasız, `dotnet test` hepsi geçmeli (v1 testleri dahil, regresyon yok).
- Doğruluk: ≥ 20.000 girdilik gerçek geçici ağaçta tüm operatör ve sorgu türleri bağımsız saf referansla (tek iş parçacıklı `EnumerateFileSystemEntries` + basit eşleştirme) birebir aynı sonuç. Türkçe karakterler, joker, AND, dışlama, tırnak, ext/size/dm, regex zaman aşımı, bozuk sorgu (kapanmamış tırnak, geçersiz regex) çökmeden anlamlı hata.
- Canlı güncelleme: izlenen kökte dosya oluştur/sil/yeniden adlandır/klasör taşı → dizin 2 sn içinde tutarlı.
- Kalıcılık: kaydet-yükle sonrası dizin referansla aynı; bozuk dosya; sürüm uyuşmazlığı.
- "Bulunanların içinde ara": ad sorgusu sonucuyla içerik araması, tüm kökte içerik aramasının ilgili alt kümesiyle birebir aynı eşleşmeleri verir.
- Performans (README'ye yaz): sentetik 500.000 ve 2.000.000 adlı dizinde ilk dizinleme süresi, anlık görüntü yükleme (500k < 1 sn), bellek, tek terimli sorgu p95 (500k < 30 ms, 2M < 120 ms), 3 terimli AND, joker, regex. Gerçek disk dizinleme süresi raporlanır ama hedefe bağlanmaz. v1'in 50.000 dosyalık içerik arama benchmark'ı bozulmamalı (aynı veya daha iyi).
- Hafiflik: arka plan işçilerinin düşük öncelik/arka plan modunda çalıştığı ve tam ekranda duraklayıp devam ettiği (fake `IUserStateProvider` ile) testle kanıtlanır; boşta 60 sn ölçümde ortalama CPU < %0,5 (yöntem README'de).
- Pencere/tepsi: kapatınca tepside kalma, tek örnek, kısayolla aç/kapa mantığı mümkün olan kısmı testle, kalanı `docs/MANUEL-TEST.md`'ye.
- `README.md` v2 bölümü ve `docs/MANUEL-TEST.md` güncellenir.

## Çalışma kuralları
`docs/PLAN.md` içine v2 kilometre taşlarını ekle; her taşta build+test, sonra Türkçe commit; push etme; klasör dışına dokunma; belirsizlikleri SPEC-V2 sonuna "Varsayımlar" başlığıyla yaz.

## Varsayımlar
- Tarama öncesi toplam alt dizin sayısı bilinmediğinden durum yüzdesi "yaklaşık" olarak etiketlenir: tamamlanan dizinler / (tamamlanan + bilinen bekleyen dizinler ve kökler). Yeni alt dizin keşfinde tahmin değişebilir. Tarama ve snapshot hazırlama bitene kadar en çok%99 gösterilir; ardından güncel durumuna geçer. İlerleme tarama işçisinden en çok250ms arayla gelir, boşta timer yoktur. Snapshot aynıysa yalnız durum metni yenilenir; sorgu yeniden başlatılmaz.
- v2.4 cache biçimi sürüm2'dir: metadata bloklarına sayısal yol sırası ve varsa harf-duyarsız eşitlik grupları eklenir; yüklemede ters sıra/uzunluk sırası türetilir. Metadata değişiminde sıra paylaşılır, eklemelerde yeni ID'ler birleştirilir. Arama öncesi bu hazırlık canlı servisin düşük öncelikli/oyun kapılı işçisinde yapılır. Eski cache yeniden oluşturulur. Kabul ölçümleri ve yöntem PLAN/README'dedir.
- İlk teslim v2.1 Core taşıydı. Etkin tam v2 hedefi kalıcılık, watcher, tepsi/kısayol, ad modu ve içerik köprüsünü de kapsar; bitiş kanıtları PLAN/README'de ayrı kaydedilir. Oluşturucu açık kök listesi alır, varsayılan sabit sürücü seçimi uygulama bütünleştirmesinde yapılır.
- Dizin ortak sanal UTF-16 havuzu ve referans içermeyen32baytlık kayıtlardan oluşur. Havuz65536char, kayıtlar1024öğelik bloklara ayrılır; yalnız değişen blok kopyalanır, diğerleri eski okuyucularla paylaşılır. Ruling: fiziksel tek dev dizi yerine ortak bloklu havuz — sürekli değişimlerde tüm dizini kopyalamamak için — maliyeti blok sonlarında sınırlı boşluk ve bir ek blok adreslemesidir. Yalnız kök kaydında mutlak prefix bulunur. Root/tombstone kayıtları sonuçlara girmez. `StorageBytes` kapasite dahil blokları bildirir, süreç çalışma kümesi değildir. Oluşturucu tek kullanımlıdır; snapshot değişmez.
- Boş sorgu bütün girdileri getirir. Joker tüm ada/yola uygulanır; jokersiz terim alt dizedir. Çift tırnak boşlukları gruplar; ters eğik çizgiler korunur, çift tırnak kaçışı yoktur. `regex:` ad üzerinde çalışır. Dört Türkçe I biçimi düz/joker/yol/uzantı karşılaştırmasında eşittir; regex .NET sözdizimini değiştirmeden sabit tr-TR kültüründe IgnoreCase kullanır: i/İ ve I/ı çiftleri eşleşir; karakter aralıkları, Unicode kaçışları ve inline seçenekler korunur. Aksanlar kaldırılmaz.
- `size` yalnız dosyalarda, ikili KB/MB/GB (1024 tabanı) ve tam bayt olarak çalışır; aralık uçları dahildir. `dm` yerel gün başlangıcı/sonu UTC'ye çevrilir, `son7gun` bugün dahil yedi takvim günüdür; test saati/saat dilimi enjekte edilebilir. `dosya:deger`/`klasor:deger` türün yanında ad filtresi de uygular. Birincil sıralama yönü değiştirilebilir; eşitlikte tam yol artan, son olarak ID kullanılır. Alaka pozitif ad terimlerinin eşleşen prefix sayısı, sonra kısa ad ile belirlenir.
- Sorgu en çok 8192 karakter/128 terim; regex varsayılan 50 ms, izin verilen 1–500 ms. Tek regex timeout bütün sorguyu anlamlı hata ve boş sonuçla bitirir; yanıltıcı kısmi küme yayımlanmaz. Arama sonucu yalnız ID taşır; tam yollar çağıran istediğinde üretilir, arama/sıralama tekrar kullanılan span tamponları kullanır.
- Oluşturucu tek seferliktir; en fazla max(1,CPU/4) özel BelowNormal + Windows background-mode işçisi kullanır; öncelik uygulanamazsa sessizce normal öncelikle sürmez, hata verir. Oyun/tam ekran/sunum durumlarında (native 2/3/4/7) kooperatif bekler; durum en çok 200 ms arayla sorgulanır, duraklama beklemesi 100 ms ve iptal edilebilirdir. OS içinde başlamış bir metadata çağrısı zorla kesilmez. İşçiler tamamlanınca kapanır; kalıcı timer veya yeniden tarama döngüsü kurulmaz.
- Yerel standart sürücü yolları kabul edilir; UNC/özel aygıt/extended prefix ve ağ sürücüleri reddedilir. Seçilen kök dışlama kalıplarından muaftır; normal dizin dışlamaları ad jokeri veya dizin son eki olarak çalışır. Birebir kök tekrarları ordinal karşılaştırmayla birleştirilir. Kök alt ağaçları sırayla, dizinleri paralel taranır; normalde üst kökten görülen seçili alt kök tekrar taranmaz, dışlama/erişim hatası nedeniyle görülmeyen açık alt kök ayrıca denenir; farklı harfle yazılmış aynı kökün alias/volume kimliği tekilleştirmesi bu hafif metadata tarayıcısında yoktur. Reparse kök/ata/çocuk atlanır ve sayılır; IO/erişim hataları sayılır, en çok 32 örnek tutulur.
- Düz FileSystemEnumerable zorunluluğu nedeniyle v1'in pinli dizin kilitleri kullanılmaz; bilinen reparse ve ataları açılış öncesi denetlenir. Tarama atomik dosya sistemi görüntüsü veya eşzamanlı saldırgan yeniden adlandırmaya karşı pinli okuma garantisi vermez; sırada değişen/silinen dizinler atlanır. NTFS dizin metadata önbelleği henüz oluşturulmuş dizinlerde enum ve sonraki GetAttributes zamanlarını farklı gösterebildiğinden referans fixture'ı dosya ve dizin tarihlerini taramadan önce açıkça sabitler. İçerik okuma/kabuk eylemleri v1'in güvenli yolundan devam eder.
- Yeni fixture'lar yalnız proje `work/` altında oluşturulur/temizlenir. 500k sentetik kayıt testi yalnız kompakt dizi depolamasının 90 MB altında olduğunu doğrular; çalışma kümesi, 2M/p95/yükleme ve 60 sn boşta CPU hedefleri v2.4 ölçümleri yapılmadan sağlanmış sayılmaz.
- Kalıcılık sürüm2 ikili bloklar, konfigürasyon özeti ve SHA256 kullanır; doğrulama/IO hatasında boş sonuç+tanı ile yeniden dizinlenir. Temp dosyası no-follow parent-handle göreli açılır, Windows FileRenameInformationEx (replace+POSIX) ile atomik değiştirilir; açık okuyucular eski geçerli dosyayı bitirebilir. Çoklu hardlink/reparse cache dosyaları reddedilir; uygulamanın aranan kullanıcı dosyaları asla yazılmaz. Cache sadece türetilmiş metadatadır; checkpoint en az60sn aralıklı,5sn sakinleşme veya5dk sürekli değişim sonrası yapılır. Ani kapanışta son değişimler cache'e geçmemiş olabilir; sonraki başlangıç taraması toparlar. Normal çıkışta oyun yoksa1sn iptal bütçeli son kayıt denenir, oyunda yazılmaz.
- Cache okumak tarama/olay işlemeden ayrıdır: oyun açıkken de kayıtlı arama hemen kullanılabilir. Tarama, fark uygulama, önbellek yazma ve sıkıştırma düşük öncelikte ve oyun kapısından geçer. İşçi temizken yalnız olay veya altı saatlik bakım zamanına kadar bekler; arayüz timer'ı yoktur. Boşta CPU ölçümünün yöntemi ve sonucu README'dedir.
- Canlı güncellemelerde dosya başına string yerine işçi ömürlü sayısal hash ve parent/çocuk bağlantıları tutulur; en çok4096 geçici olay yolu kuyruklanır. Silinen kayıtlar tombstone olur; en az4096 kayıtta %25 silinme varsa dosya sistemini yeniden taramadan metadata sıkıştırılır. Yoğun snapshot değişiminde eski okuyucular bitene kadar bazı eski bloklar birlikte yaşayabilir; ölçümlerde yöntem açıkça raporlanır.
- `SearchOptions.ExplicitFiles` null ise v1 kök taraması aynen sürer; boş liste hiçbir dosya aramaz. En çok50.000 mutlak dosya yolu kabul edilir; seçilen dizin/linkler kümeyi genişletmez. İçerik yine v1 güvenli okuyucusundan geçer. Bu küme geçicidir; uygulama geçmişine yazılmaz.
