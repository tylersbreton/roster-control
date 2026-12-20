# Yenilikler

Son sürümlerin notları Türkçe. Burada olmayan sürümler İngilizce gösterilir (CHANGELOG.md).

## 1.16.0

- **Draft, League istemcisini takip ediyor (Windows)** — *Ayarlar → League istemcisi entegrasyonu*'nu aç (sen açana kadar kapalıdır; uygulama bir kez sorar) ve Draft sayfası kendini şampiyon seçiminden doldursun: seçimler, yasaklar, takımının rolleri, takım arkadaşlarının üzerine geldiği şampiyonlar (soluk) ve seçim sırası, rol ve şampiyon takasları. Bir şampiyon seçimi başladığında Draft sayfası onu takip edip etmeyeceğini sorar; diğer sayfalarda bir bildirim sayfayı açmayı önerir. Bir takım arkadaşının rolü için tüm şampiyonlar arasından en iyi seçimleri görmek için ona, kendi havuzuna dönmek için kendine tıkla. Yalnızca Sihirdar Vadisi draft'ları sayılır (dereceli, normal seçmeli, Clash); ARAM ve diğer modlara dokunulmaz. Yalnızca okur: Roster Control istemcide asla hiçbir şeye tıklamaz veya değiştirmez ve hiçbir şey bilgisayarından çıkmaz.

## 1.15.1

- **iPhone ve iPad'de Roster Control** — uygulama artık App Store'da, ücretsiz (iOS 15 veya üstü). Kadronu taşımak için onu bir paylaşım koduyla gönder (kadro menüsünde *Paylaş…*) ve QR kodunu iPhone'unun kamerasıyla tara ya da tüm verilerini *Ayarlar → Yedekleme → Kodla gönder…* ile gönder. iPhone ve iPad'de *Ayarlar → Geliştirmeyi destekle* içindeki bahşişler artık kullanılabilir.

## 1.15.0

- **iPhone ve iPad'de bahşişler** — *Ayarlar → Geliştirmeyi destekle* artık App Store üzerinden küçük, orta veya büyük bir bahşiş sunuyor. Bahşişler hiçbir şeyin kilidini açmaz: her şey ücretsiz kalır. Windows'ta hâlâ GitHub Sponsors'ı açar.

## 1.14.1

- **Telefonlar ve tabletler** — ekranın sağ kenarından taşan metinler artık alt satıra geçiyor (Draft'taki hasar uyarısı, Meta sekmesindeki maçlar ve değişim, Karşı Seçimler'deki OP.GG notu ve Ayarlar'daki sponsor satırı) ve bir kadro kartının önceliği, kazanma oranının altına taşmak yerine kısaltılıyor. Bir yasağı veya rakibi kaldırmak artık şampiyonu büyük bir × düğmesinin arkasına gizlemiyor, Meta grafiğinin tarihleri Çince, Japonca ve Korecede artık üst üste binmiyor ve bir şampiyonu Meta sekmesinde açmak sekmeleri ona kaydırıyor.
- **Diller** — yeni bir kadronun rol grupları (Üst, Orman vb.) uygulamanın dilinde adlandırılıyor ve Draft'taki *beklenen* ve *genel* etiketleri çevriliyor.

## 1.14.0

- **Diller** — Roster Control artık İngilizce (ABD ve Birleşik Krallık), İspanyolca (İspanya ve Latin Amerika), Brezilya Portekizcesi, Fransızca, Korece, Basitleştirilmiş ve Geleneksel Çince ve Japonca konuşuyor. Cihazının dilinde açılır (bunlardan biri değilse İngilizce); *Ayarlar → Görünüm → Dil* içinden değiştir. Şampiyon, eşya, rün ve yetenek adları ve açıklamaları Riot'un kendi çevirilerinden aynı dilde gelir ve İngilizce adlar ve takma adlarla arama hâlâ çalışır.
- **Geri bildirim gönder** — Ayarlar'ın altındaki *Geri bildirim gönder…* bir hata bildirir veya bir fikir önerir. Projenin GitHub sayfasında takip edebileceğin bir konu olur; uygulama sürümü ve cihaz eklenir. Uygulamanın son kaydını (adın ve klasörlerin kaldırılır) ve yanıt için gizli tutulan ve GitHub'da asla gösterilmeyen bir e-posta adresi ekleyebilirsin.

## 1.13.0

- **Kodla paylaş** — kadro menüsündeki *Paylaş…* artık **Kod al** seçeneğine sahip: bir arkadaşının veya başka bir bilgisayardaki senin, kadroyu eklemek için kadro menüsündeki *Paylaşım kodu gir…* ile girdiği `K7QM-4XPA` gibi bir kod (ve bir QR kod). Bir kod bir kez, 30 dakika boyunca çalışır. Taşıdıkları, anahtar olarak kod kullanılarak bilgisayarında şifrelenir, bu yüzden sunucu kodu veya okuyabileceği hiçbir şeyi asla görmez. Dosya paylaşmak eskisi gibi çalışmaya devam ediyor.
- **Her şeyi başka bir cihaza taşı** — *Ayarlar → Yedekleme → Kodla gönder…* tüm verilerini aynı şekilde gönderir. Kodu diğer cihaza girmek, verilerinin yerine geçmeden önce sorar ve önce bir güvenlik yedeği kaydeder.

## 1.12.2

- **Bir gruba şampiyon ekle** — grupta zaten olan bir şampiyona tıklamak onu yeniden çıkarır, böylece seçicideki yanlış tıklamayı düzeltebilirsin. Grupta zaten olan şampiyonlar vurgulanır.
- Bir kadro kartının sağ tık menüsü, mevcut önceliğinin yanında bir onay işareti gösterir.

## 1.12.1

- Meta sekmesindeki kazanma oranının altındaki değişim, grafikteki gibi puanın yüzde birlerini gösteriyor: 0,03 puanlık bir artış artık "Değişiklik yok" olarak görünmüyor.

## 1.12.0

- **Dar pencereler** — pencere artık oyunun yanında veya ekranın bir köşesinde durması için 420 × 520'ye kadar küçültülebiliyor. Sayfalar sığacak şekilde yeniden düzenlenir: 1100 pikselin altında kenar çubuğu bir simge sırasına dönüşür, 600'ün altında sekmeler alta taşınır, sütunlar üst üste dizilir ve yan paneller pencerenin altından açılır.
- **Meta sekmesi grafiği yakınlaşıyor** — kazanma oranları genellikle puanın onda biri kadar değişir, bu yüzden grafik artık ne kadar değiştiklerine göre ölçekleniyor ve hareket görünür oluyor. Değişmeyen bir kazanma oranı %50 çizgisiyle daha geniş ölçeği korur.
- **Tüm grafik boyunca değişim** — kazanma oranının altındaki değişim artık dünden beri değil, gösterilen en erken günden beri (30 güne kadar). Sıfıra yuvarlandığında "Değişiklik yok" yazar ve düşüşler kırmızıdır (yeşil gösteriliyordu).
- Grafiğin ilk tarihi artık alttaki yüzdeyle üst üste binmiyor.
- **Rastgele seçim**, gruplarının hiçbirinde henüz şampiyon yokken tüm şampiyonlardan çeker ve sen biraz ekleyince geri döner.

## 1.11.0

- **Draft** — şampiyon seçimi için yeni bir sayfa (Ctrl+9 veya kenar çubuğu). Tarafını, seçim sırasındaki yerini ve oynadığın rol grubunu seç, sonra yasakları ve seçimleri oldukça tıklayarak gir: her biri dereceli sıradaki bir sonraki yuvaya gider (yasaklar, sonra B1, R1, R2, B2…) veya herhangi bir yuvaya sürükle. Her adımda o rol için şampiyonların sıralanır:
  - **Kör**, koridor rakibin seçilmeden önce: hâlâ koridorunu oynayabilecek herkese karşı beklenen kazanma oranına göre, OP.GG'nin her birini ne sıklıkla seçilmiş gördüğüne göre ağırlıklı (yasaklanan ve seçilen şampiyonlar çıkar), ona karşı etkili olanların payı için bir cezayla. Olası karşı seçimler her seçimde listelenir.
  - **Koridor rakibine karşı**, seçildiğinde: eşleşme notun karar verir, yoksa OP.GG'nin birebir kazanma oranı. Rakip seçimleri en olası rollerini otomatik olarak alır; belirlemek için bir rol simgesine tıkla.
  - Yıldızların ve önceliğin neredeyse eşit durumları bozar, diğer rakiplere karşı notların biraz sayılır ve havuzunun dışından en fazla 3 şampiyon daha iyi iş çıkaracaklarında gösterilir.
  - Yasaklar sırasında havuzun için yasaklar önerir ve takımın tamamen fiziksel veya tamamen büyü hasarıysa uyarır.
  - Kilitlemek için bir öneriye tıkla.
