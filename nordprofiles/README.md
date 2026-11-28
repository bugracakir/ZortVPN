# ZortVPN · Windows

Windows 10 ve 11 için koyu temalı NordVPN OpenVPN istemcisi. Kurulum dosyaları x64 Windows içindir.

## Başlangıç

1. `ZortVPN-Setup-x64.exe` dosyasını aç. Kurucu Başlat menüsüne **ZortVPN** kısayolunu ekler. OpenVPN Community Edition eksikse resmi x64 paketini indirir ve paket bütünlüğünü doğrular. OpenVPN zaten kuruluysa doğrudan `ZortVPN-Windows-x64.msi` dosyasını da kullanabilirsin. [OpenVPN Community Edition](https://openvpn.net/community/)
2. Uygulamayı açıp **Servis bilgileri** seçeneğinden NordVPN servis kullanıcı adını ve parolanı gir. Bilgiler yerel Windows Kimlik Bilgileri Yöneticisi’nde tutulur. Uygulama ağ arayüzünü ve rotaları ayarlayabilmek için açılışta yönetici izni ister.
3. Yerel bir profili seç ve **Bağlan** düğmesine bas. Bağlıyken farklı bir sunucu satırına tıklamak geçişi başlatır. Profil eksikse önce indirilip doğrulanır. Varsa mevcut tünel indirme için kullanılır. Birden fazla bağlantı adresi veya portu içeren NordVPN profillerinde her `remote` satırı ayrı doğrulanır. Servis bilgileri tünel açılırken kullanılır. Geçiş sırasında tüneller arasında kısa bir bağlantı aralığı olabilir.
4. Üst listede bir ülke seç ve **Sunucuları getir** düğmesine bas. Ülke filtresi NordVPN’e yapılan isteğe eklenir. Almanya ve ABD seçicinin başındadır. **Ülkeleri yenile** NordVPN’den gelen güncel listeyi kaydeder. Belirli bir sunucu için üstteki arama kutusuna tam adresi yazarak TCP ve UDP seçeneklerini açabilirsin. [NordVPN ülke API’si](https://api.nordvpn.com/v1/servers/countries)
5. Alt listede yerel profilleri görürsün. **Yerelden kaldır** indirilen kopyayı siler ve kurulumla gelen kopyayı listeden kaldırır. Önceki sonuç saklanır. Son denemesi başarısız bir profili yeniden indirmek için açıkça onay vermen gerekir. **OVPN / ZIP içe aktar** ile resmi arşivi veya tek tek profilleri ekleyebilirsin. [NordVPN profil arşivi](https://downloads.nordcdn.com/configs/archives/servers/ovpn.zip)

## Kaldırma

**Ayarlar → Uygulamalar → Yüklü uygulamalar → ZortVPN → Kaldır** yolunu kullan. EXE ile kurduysan aynı kurulum dosyasını tekrar açarak da kaldırabilirsin.

Kaldırmadan önce aktif VPN bağlantısını kesip uygulamayı kapat. Kaldırıcı işlemi başlatan Windows hesabındaki kayıtlı servis bilgilerini temizler. Etkileşimli kaldırmada indirilen profilleri ve test geçmişini de silmeyi seçebilirsin. Sessiz MSI kaldırmada varsayılan olarak profil ve geçmiş saklanır. Silmek için `CLEANUSERDATA=1` özelliğini kullanabilirsin. OpenVPN Community Edition Windows’ta ayrı bir uygulama olarak yönetilir.

Eski sürüm kuruluysa önce uygulamayı kapat ve önceki kurulum türüne uygun yeni dosyayı çalıştır. EXE ile kurulmuş sürümü yeni EXE, MSI ile kurulmuş sürümü yeni MSI yükseltir. Yerel profiller, test geçmişi ve kayıtlı servis bilgileri aynı yerde tutulur.

## Bağlantı sonuçları

**Yerel profilleri test et** seçeneği profilleri sırayla dener ve testi bitirince tüneli kapatır. **Başarılı** sonucu için OpenVPN bağlantısının açılması ve tünel adresine bağlı HTTPS isteğinin tamamlanması gerekir. Zaman aşımı, kimlik doğrulama hatası ve HTTPS erişim hatası ayrı gösterilir. Sonuç ve tarih yerelde saklanır.

Bu paket, bilgisayarda bulunan **16 NordVPN profili** ile açılır. Bunların 4’ü TCP, 12’si UDP’dir. Tüm dosyalar biçim ve NordVPN CA doğrulamasından geçti. OpenVPN 2.6.6 ile bir TCP ve bir UDP profilinin yönetim bağlantısı ve sırayla kapanması doğrulandı. NordVPN servis bilgileriyle gerçek bağlantı ve tünel üzerinden yeni profil indirme, kullanıcı oturumunda doğrulanacak. Resmi arşive yapılan indirme bu ağdan zaman aşımına uğradı.

İlk açılışta çevrimdışı kullanım için 150 ülkenin kodu ve adı paketlenir. Bu kopya, NordVPN ülke verisini yayınlayan veri dosyasından alınmıştır. Uygulama içindeki yenileme doğrudan NordVPN’e gider. [Paketlenen ülke verisinin kaynağı](https://github.com/azinchen/nordvpn/blob/f4b6ee6ffd4686dff572f2b9c6aedaab4aab85f4/root/usr/local/share/nordvpn/data/countries.json)

## Kaynak ve derleme

Kaynak paketi, OpenVPN GUI’nin `2188fd1f9c498272a7965867573d78de03203e5c` revizyonundan oluşturulan yerel fork’u içerir. Windows paketi bu fork’a eklenen ZortVPN arayüzünü çalıştırır. Tünel işlemlerini mevcut OpenVPN Community Edition motoru yürütür.

Windows PowerShell ile kaynak paketindeki `nordprofiles` klasöründe çalıştır:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

OpenVPN kuruluysa `-EngineTest` yönetim bağlantısını da test eder. Lisans metni kaynak paketinin kökündeki `COPYRIGHT.GPL` dosyasındadır. [OpenVPN GUI kaynak kodu](https://github.com/OpenVPN/openvpn-gui)

MSI paketini üretmek için WiX 3.14.1 araçlarının klasörünü `-WixBin` ile belirt. EXE kurucuyu da üretmek için resmi OpenVPN 2.7.9 x64 I002 MSI dosyasını `-OpenVpnMsi` ile ekle. [WiX 3.14.1](https://github.com/wixtoolset/wix3/releases/tag/wix3141rtm) · [Resmi OpenVPN MSI](https://build.openvpn.net/downloads/releases/OpenVPN-2.7.9-I002-amd64.msi)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1 -WixBin C:\Tools\WiX -StageDirectory .\stage -OutputDirectory .\packages
```
