# DosyaAra v1 manuel kontrol listesi

Yalnız kendi oluşturduğunuz deneme klasörlerini kullanın; kullanıcı belgelerini değiştirmeyin. Geliştirmede `. ./build-env.ps1` ile ayarlar/geçici veriler kökte kalır. İşaretlenmemiş madde tamamlanmış sayılmaz.

## Arama ve önizleme

- [x] İki proje içi örnek klasör açılışta yüklendi; kendiliğinden arama başlamadı.
- [x] Ara ile UTF-8 ve UTF-16 örneklerinden sonuçlar geldi; dosya oku satırı açtı.
- [x] Satır 2 seçildiğinde iki eşleşme vurgusu ve önce/sonra bağlam sağda göründü.
- [x] `.git` altındaki deneme dosyası varsayılan dışlamayla sonuçlara girmedi.
- [ ] Klasör seç diyaloğunda ekle/iptal, yol yazarak ekleme ve listeden çıkarma; dosyalar yerinde kalır.
- [ ] `rapor?.txt`, boş içerik (yalnız ad), düz metin, case, tam kelime ve regex seçeneklerini kendi örneklerinizle deneyin.
- [ ] Uzantı/byte boyut/tarih gün sınırlarını değiştirin; geçersiz sayı veya regex açıklama verir ve önceki sonuç korunur.
- [ ] Çok dosyada sonuçlar gelirken pencereyi taşıyın, seçim yapın, iptal edin. Kısmi sonuç ve son sayaçlar tutarlıdır.
- [ ] Atlananlar listesinde erişim/bozuk kodlama/timeout yol ve açıklamaları okunur; ikili sayacı ayrıdır.
- [ ] Çok uzun satırda eşleşme çevresi kırpılır, tam arama sonucu korunur; sıfır uzunluklu regex çizgisi görünür.

## Kabuk ve kalıcılık

- [x] Kendi `notlar.txt` dosyasında Gezgin'de göster doğru örnek dosyayı seçti; açılan örnek Gezgin penceresi kapatıldı.
- [x] Varsayılan programla aç aynı örnek metni Not Defteri'nde açtı; içerik değiştirilmeden kapatıldı.
- [ ] Yolu kopyala, doğru tam yolu panoya yazar. Bu kullanıcı adımı mevcut panoyu değiştirir; otomatik testler panoya dokunmaz.
- [x] Arama sonunda iki kök, sorgu, geçmiş ve pencere konum/boyutu proje içi JSON'da görüldü.
- [ ] Uygulamayı yeniden açın; son aramalar listesinden seçim alanları doldurur, otomatik çalıştırmaz.
- [ ] Bozuk JSON ve yazılamayan ayar dizininde açıklama/default davranışı; arama sırasında kapatmada önce iptal, ardından normal kapanış.
- [ ] Silinmiş/bağlantılı veya çalıştırılabilir dosyada bağlam işlemi hata verir; yükseltme, silme veya dosya değiştirme yapılmaz.

## Ekran ve yük

- [ ] 125/150/200% DPI ve ekranlar arası geçişte alanlar, tarih seçiciler ve önizleme okunur.
- [ ] Windows açık/koyu temasında kontrast, menü ve vurgular okunur. Uygulama kendi açık içerik paletini kullanır.
- [ ] Dar pencerede filtreler ve panel ayırıcısı kullanılabilir; uzun yollar tooltip/kaydırma ile okunur.
- [ ] Büyük sonuç listesinde aç/kapa/seçim akıcı; UI sanallaştırmayı korur.

## Otomatik kanıtın sınırı

Core doğruluk, 5.000 gerçek dosyalı bağımsız referans, regex timeout, iptal ve bağlantı güvenliği testlidir. STA testleri gerçek MainWindow şablonlarını ve 20.000 sonuçta sanallaştırmayı doğrular. 50.000 dosya benchmark'ı ilk dosya callback'ini ve ayrı UI aramasında gerçek layout/bitmap kare süresini ölçer. Bunlar tüm DPI/tema/etkileşim maddelerinin elle yapıldığı anlamına gelmez. Görsel kayıt yalnız proje içinde üretilen örnek verilerle yapılmıştır.

## v2 ad modu ve tepsi

Ad ekranı, içerik köprüsü ve tepsi uygulanmıştır. Aşağıdaki etkileşimler gerçek masaüstünde elle kontrol edilmelidir; otomatik kanıt bunların yerine işaretlenmez.

- [ ] Varsayılan Ad modunda `rapor`, `rapor ext:txt;md`, `"İŞ rapor"`, `!taslak`, `yol:deneme`, `size:>1kb`, `dm:son7gun`, `regex:^rapor` sorgularını kendi örneklerinizde deneyin. Geçersiz sorgu açıklama verir.
- [ ] Yazarken pencereyi taşıyın ve sonuçları kaydırın; sıralama/yön değişsin, ad eşleşmeleri vurgulansın. Uzun yol tooltip/kaydırmayla okunabilsin.
- [ ] Birden çok dosya seçip Seçilenlerin içinde ara'ya basın; İçerik modunda dosya kümesi görünür. Kapsamı temizle kök moduna döner. Tüm bulunanlar 50.000 dosyayı aşınca açıklama verilir, sessiz kırpılmaz.
- [ ] Enter, Ctrl+Enter ve sağ tık eylemlerini kendi metin dosyalarınızda deneyin. Ctrl+C panoyu değiştirir; sürükle-bırak hedefi kopyalama olarak sunulur. Yürütülebilir, betik, link ve özel ad açılmamalıdır.
- [ ] Pencereyi kapatınca tepside kalsın; Aç ve Ctrl+Alt+Space ile geri gelsin. Küçültülmüş pencere kısayolla görünür olsun. İkinci uygulama örneği mevcut pencereyi açsın.
- [ ] Kısayol çakışmasında uyarı görünsün ve önceki kısayol çalışsın. Ayarlardan değiştirip tekrar deneyin.
- [ ] Dizin ve tepsi ayarlarında yalnız kendi örnek köklerinizi seçin; dışlama ekleyip Yeniden dizinle'yi deneyin. Kökleri çıkarınca eski sonuçlar kaybolsun.
- [ ] Tararken durum çubuğunda yaklaşık yüzde ilerlesin; aynı sorgu sonuçları sırf yüzde değiştiği için silinip yeniden gelmesin. Gizliyken durum güncellemeleri UI işi başlatmasın.
- [ ] Windows ile başlat varsayılan kapalıdır. İsteğe bağlı olarak açıkça etkinleştirip kendi Run kaydını, ardından kapatıp kaldırılmasını kontrol edin. Otomatik testler gerçek kayıt defterine yazmaz.
- [ ] Gerçek tam ekran oyun/D3D/sunum açınca tarama ve watcher işleme duraklasın; çıkınca devam etsin, global kısayol çalışsın. Fake sağlayıcılı durakla/devam testleri ayrıca vardır.
- [ ] Tepsi Çıkış işlemi bütün işçileri ve simgeyi kapatsın; sonraki başlatmada cache hemen kullanılsın ve arka planda tazelensin.
- [ ] 125/150/200% DPI, dar pencere, Windows açık/koyu tema ve yüksek kontrastta etiketleri kontrol edin.

Otomatik WPF testleri 100.000 sonuçta sınırlı satır nesnesi/sanallaştırma, input heartbeat, eski sorgunun yeni sonucu ezmemesi, gizlenince iptal, seçili/tüm kapsam ve fake kabuk/kopyalama işlemlerini doğrular. Yerel bitmap `work/v2-name-preview.png` gerçek şablonlardan, yalnız sentetik veriden üretilir. Native tepsi/hotkey/tek örnek politikası fake'ler ve benzersiz test mutex/event adlarıyla sınanır. Gerçek oyun ve bütün DPI kontrollerinin elle yapıldığı iddia edilmez.

Gizli gerçek uygulama, proje içi 80 dosyalık kök ve ayar/cache hedefiyle 60,053 saniye ölçüldü: tek çekirdeğe göre %0,0260 CPU (15,625 ms işlemci süresi). Pencere görünür değildi; kendi `--quit` sinyaliyle normal çıktı. Bu ölçüm 500k/2M bellek kanıtı değildir. Ayrıntılı yöntem ve büyük dizin ölçümleri README'de tutulur.

2 Aralık güncel ölçümü60,0096059sn içinde CPU sayacında artış göstermedi (%0,00 ölçülen değer); uygulama yine gizli ve gerçek tepsi/hotkey servisleriyle çalışıp normal çıktı. İlerleme testleri işçi bitince yeni olay/timer olmadığını; durum bildiriminin aynı snapshot sorgusunu yeniden çalıştırmadığını ve50.000dosya sınırı uyarısını silmediğini doğrular. Tam ekran ve bütün DPI/tema kontrolleri yine manuel maddelerdir.
