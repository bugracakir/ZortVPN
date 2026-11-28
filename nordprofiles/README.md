# ZortVPN · Windows

Windows 10 ve 11 için koyu temalı NordVPN OpenVPN istemcisi. Kurulum dosyaları x64 Windows içindir.

## Başlangıç

1. `ZortVPN-Setup-x64.exe` dosyasını aç. Kurucu Başlat menüsüne **ZortVPN** kısayolunu ekler. OpenVPN Community Edition eksikse resmi x64 paketini indirir ve paket bütünlüğünü doğrular. OpenVPN zaten kuruluysa doğrudan `ZortVPN-Windows-x64.msi` dosyasını da kullanabilirsin. [OpenVPN Community Edition](https://openvpn.net/community/)
2. Uygulamayı açıp **Servis bilgileri** seçeneğinden NordVPN servis kullanıcı adını ve parolanı gir. Bilgiler yerel Windows Kimlik Bilgileri Yöneticisi’nde tutulur. Uygulama ağ arayüzünü ve rotaları ayarlayabilmek için açılışta yönetici izni ister.
3. Sunucu satırına tıklamak yalnızca seçim yapar. Üst listedeki **İndir** düğmesi profili yerel listeye ekler. Varsa mevcut tünel indirme için kullanılır. Yerel listedeki **Bağlan** veya **Sunucuya geç** düğmesi tüneli açar. Geçiş sırasında önceki tünel kapanır.
4. Üst listede bir ülke seç ve **Sunucuları getir** düğmesine bas. Ülke filtresi NordVPN’e yapılan isteğe eklenir. Almanya ve ABD seçicinin başındadır. **Ülkeleri yenile** NordVPN’den gelen güncel listeyi kaydeder. Belirli bir sunucu için üstteki arama kutusuna tam adresi yazarak TCP ve UDP seçeneklerini açabilirsin. [NordVPN ülke API’si](https://api.nordvpn.com/v1/servers/countries)
5. Alt listede yerel profilleri görürsün. **Yerelden kaldır** indirilen kopyayı siler ve kurulumla gelen kopyayı listeden kaldırır. Favori ve önceki sonuç saklanır. Son denemesi başarısız bir profili yeniden indirmek için açıkça onay vermen gerekir. **OVPN / ZIP içe aktar** ile resmi arşivi veya tek tek profilleri ekleyebilirsin. [NordVPN profil arşivi](https://downloads.nordcdn.com/configs/archives/servers/ovpn.zip)

## Favoriler, ayarlar ve bildirim alanı

Satırın başındaki yıldız, seçilen TCP veya UDP profilini favoriye ekler veya çıkarır. Favoriler ilk grupta yer alır. Manuel olarak bağlanılan son başarılı profil kendi grubunun başına taşınır. Toplu testler bu sırayı değiştirmez.

**Ayarlar** üzerinden Windows ile başlatmayı açabilir ve çarpının uygulamayı kapatmasını veya bildirim alanına küçültmesini seçebilirsin. Kurulu uygulama Windows ile başlatıldığında bildirim alanında VPN bağlantısı olmadan açılır.

Bildirim alanında beyaz simge bağlantı olmadığını, yeşil simge açık OpenVPN tünelini gösterir. Simgeye çift tıklamak pencereyi açar. Sağ tık menüsünden yerelde hazır favorilere bağlanabilir, bağlantıyı kesebilir veya uygulamayı tamamen kapatabilirsin. Yerelde hazır olmayan favori, **İndir** düğmesini kullanabileceğin üst listede seçilir. Uygulamayı tamamen kapatmak mevcut tüneli sonlandırır.

## Kaldırma

**Ayarlar → Uygulamalar → Yüklü uygulamalar → ZortVPN → Kaldır** yolunu kullan. EXE ile kurduysan aynı kurulum dosyasını tekrar açarak da kaldırabilirsin.

Kaldırmadan önce aktif VPN bağlantısını kesip uygulamayı kapat. Kaldırıcı işlemi başlatan Windows hesabındaki kayıtlı servis bilgilerini temizler. Etkileşimli kaldırmada indirilen profilleri ve test geçmişini de silmeyi seçebilirsin. Sessiz MSI kaldırmada varsayılan olarak profil ve geçmiş saklanır. Silmek için `CLEANUSERDATA=1` özelliğini kullanabilirsin. OpenVPN Community Edition Windows’ta ayrı bir uygulama olarak yönetilir.

Eski sürüm kuruluysa önce uygulamayı kapat ve önceki kurulum türüne uygun yeni dosyayı çalıştır. EXE ile kurulmuş sürümü yeni EXE, MSI ile kurulmuş sürümü yeni MSI yükseltir. Yerel profiller, test geçmişi ve kayıtlı servis bilgileri aynı yerde tutulur.

## Bağlantı sonuçları

**Yerel profilleri test et** profilleri sırayla dener ve test bitince tüneli kapatır. Tünel açılırsa profil başarılı sayılır. HTTPS kontrolü geçmezse **HTTPS erişilemedi** mesajı sarı gösterilir. Zaman aşımı ve kimlik doğrulama hatası gibi tünelin açılmasını engelleyen sonuçlar kırmızı gösterilir. Sonuç ve tarih yerelde saklanır.

Kurulum paketine yalnızca canlı testten geçmiş profiller alınır. Bunun için adayları içe aktar, **Yerel profilleri test et** seçeneğinden **Başarılı profilleri test sonunda ZIP’e kaydet** kutusunu işaretle ve testi çalıştır. Dışa aktarılan ZIP başarılı bağlantıları, test tarihlerini ve dosya karmalarını içerir. Test sırasında servis bilgileri yerel Windows kasasından kullanılır.

İlk açılışta çevrimdışı kullanım için 150 ülkenin kodu ve adı paketlenir. Bu kopya, NordVPN ülke verisini yayınlayan veri dosyasından alınmıştır. Uygulama içindeki yenileme doğrudan NordVPN’e gider. [Paketlenen ülke verisinin kaynağı](https://github.com/azinchen/nordvpn/blob/f4b6ee6ffd4686dff572f2b9c6aedaab4aab85f4/root/usr/local/share/nordvpn/data/countries.json)

## Kaynak ve derleme

Kaynak paketi, OpenVPN GUI’nin `2188fd1f9c498272a7965867573d78de03203e5c` revizyonundan oluşturulan yerel fork’u içerir. Windows paketi bu fork’a eklenen ZortVPN arayüzünü çalıştırır. Tünel işlemlerini mevcut OpenVPN Community Edition motoru yürütür.

Windows PowerShell ile kaynak paketindeki `nordprofiles` klasöründe çalıştır:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

OpenVPN kuruluysa `-EngineTest` yönetim bağlantısını da test eder. Lisans metni kaynak paketinin kökündeki `COPYRIGHT.GPL` dosyasındadır. [OpenVPN GUI kaynak kodu](https://github.com/OpenVPN/openvpn-gui)

MSI paketini üretmek için WiX 3.14.1 araçlarının klasörünü `-WixBin` ile belirt. EXE kurucuyu da üretmek için resmi OpenVPN 2.7.9 x64 I002 MSI dosyasını `-OpenVpnMsi` ile ekle. Canlı test çıktısı `-VerifiedProfilesZip` ile verildiğinde paket yalnızca bu ZIP’teki doğrulanmış profilleri içerir. Parametre boşsa kurulum profille gelmez. Kaynaktaki `profiles` klasörü otomatik testler için kullanılan örneklerdir. Logo dosyaları `build-icons.ps1` ile yeniden üretilebilir. [WiX 3.14.1](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm) · [Resmi OpenVPN MSI](https://build.openvpn.net/downloads/releases/OpenVPN-2.7.9-I002-amd64.msi)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1 -WixBin C:\Tools\WiX -StageDirectory .\stage -OutputDirectory .\packages
```
