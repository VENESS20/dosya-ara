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

## v2 ilk Core taşı ve sonraki manuel kontroller

v2.1 yalnız `DosyaAra.Core.Index` ekler; mevcut WPF ekranında yeni ad modu/tepsi henüz yoktur. Yeni metadata/sorgu doğruluğu, düşük öncelik ve sahte tam ekran duraklama kontrolleri otomatik testlerdedir. Aşağıdakiler v2.3–v2.4 için açık kalır:

- [ ] Gerçek tam ekran oyun/D3D/sunum açınca tarama ve watcher işleme durur; çıkınca devam eder, global kısayol çalışır.
- [ ] Gizli pencerede UI timer/animasyon yok; 60 saniye boşta CPU ve çalışma kümesi ölçülür.
- [ ] Tepsiye kapanma, tek örnek, kısayol çakışması ve yeniden açılma; Windows başlangıcı varsayılan kapalı.
- [ ] Ad sonuçlarında sanallaştırma, kabuk eylemleri ve seçili sonuçlarda içerik araması.

Bu kullanıcı etkileşimleri ilk Core taşında elle doğrulanmış sayılmaz.
