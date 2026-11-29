# Codex'e verilecekler (kredi gelince)

Codex'i bu klasörde aç (`Desktop\Dev\dosya-ara`). Önce `kur.bat`'ı çalıştır.

## 1) Normal mesaj
```
docs/SPEC.md dosyasını baştan sona oku. Önkoşulu kontrol et (`dotnet --list-sdks`, .NET 8 yoksa dur ve söyle). Sonra docs/PLAN.md içinde işi kilometre taşlarına böl ve ilk kilometre taşını (çözüm iskeleti, Core'da arama motoru, kodlama tespiti, referans karşılaştırmalı doğruluk testleri) bitir. Çalıştığın klasör bu projenin kökü, dışına dokunma.
```

## 2) İlk taş bitince `/goal`
```
/goal docs/SPEC.md içindeki DosyaAra v1'i tamamla. İşlev referansı FileLocator Pro'nun arama tarafı (sadece işlev; ad, simge, arayüz ve kod bize ait, kapsam dışı listesine uy). Doğrulama: `dotnet build -c Release` hatasız, `dotnet test` hepsi geçmeli; 5.000+ dosyalık gerçek geçici ağaçta eşleşme kümesi bağımsız referans aramayla birebir aynı olmalı; katastrofik regex için zaman aşımı test edilmeli; 50.000 dosyalık sentetik ağaçta arama süresi, referansa göre hızlanma ve ilk eşleşme süresi ölçülüp README.md'ye yazılmalı; README.md ve docs/MANUEL-TEST.md yazılmış olmalı. Kısıtlar: proje klasörü dışına dokunma, hiçbir dosyayı değiştirme/silme/taşıma, sembolik bağlantıları takip etme, testlerde kullanıcının gerçek dosyalarına dokunma, yönetici izni isteme, ağ veya telemetri ekleme, başka uygulamanın adını/kodunu/görselini kopyalama, push etme. Şu durumlarda dur ve rapor ver: ölçütlerin hepsi sağlandığında; SDK veya paket yüzünden ilerleyemediğinde; aynı hata üç denemede düzelmediğinde; şartnamede olmayan geri dönüşü zor bir karar gerektiğinde.
```
