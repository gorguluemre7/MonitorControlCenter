# Monitor Control Center

Her marka harici monitörü **DDC/CI** üzerinden Windows'tan kontrol eden ücretsiz, açık kaynak program.
Parlaklık, kontrast, ses, renk ve giriş kaynağını değiştirin; monitörleri açıp kapatın; pencereleri düzenleyin;
saate ve uygulamaya göre otomatik ayar yapın. Kurulum gerektirmez, tek bir exe dosyasıdır.

*A free, open-source Windows app to control any external monitor over DDC/CI. English summary below.*

## İndir

**[Releases](../../releases/latest)** sayfasından `MonitorControlCenter.exe` dosyasını indirip çalıştırın.
Kurulum, .NET veya başka bir şey gerekmez. Windows 10 / 11, 64 bit.

> Windows SmartScreen uyarısı çıkarsa: **Ek bilgi → Yine de çalıştır**. Program imzalı olmadığı için bu uyarı görünür.

Ayrıntılı kullanım kılavuzu: **[BENIOKU.txt](BENIOKU.txt)**

## Özellikler

- **Tüm markalar:** DDC/CI destekleyen her monitör otomatik bulunur (Dell, LG, Samsung, Asus, BenQ, AOC, MSI, Monster…)
- **Görüntü:** parlaklık, kontrast, ses, keskinlik, ön ayar modları; parlaklığı tüm monitörlere birlikte uygulama
- **Renk:** renk sıcaklığı ön ayarları, kırmızı / yeşil / mavi kazancı
- **Giriş kaynağı:** HDMI / DisplayPort / USB-C arasında geçiş
- **Gelişmiş:** monitörün açtığı tüm DDC/CI ayarları; ayarlara kendi isimlerinizi verme
- **Monitör gücü:** monitörleri tek tek veya hep birlikte kapatıp açma (`Ctrl+Alt+End`)
- **Easy Arrange:** Shift ile sürükleyip pencereleri ekran bölgelerine yerleştirme
- **Otomatik Mod:** bir uygulama açılınca monitörün görüntü modunu değiştirme
- **Power Nap:** bilgisayar boştayken parlaklığı düşürme
- **Parlaklık zamanlayıcısı:** gündüz / gece parlaklığı
- **Kısayol tuşları**, sistem tepsisi menüsü, Windows ile başlatma
- **Monster Aryond A27 V2** için monitörün kendi menüsüyle aynı düzende hazır sayfalar

## Gereksinimler

- Windows 10 veya 11 (64 bit)
- Monitör menüsünde **DDC/CI açık** olmalı
- Dizüstü bilgisayarın kendi ekranı DDC/CI desteklemediği için listelenmez

## Kaynak koddan derleme

[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) ile:

```
dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o Cikti
```

`v` ile başlayan bir etiket (ör. `v2.1.0`) gönderildiğinde GitHub Actions exe'yi derleyip Releases sayfasına otomatik ekler.

## English

**Monitor Control Center** controls brightness, contrast, volume, color, input source and power of any DDC/CI-capable
external monitor from Windows. It also offers window zones (Easy Arrange), per-app picture modes, idle dimming,
a day/night brightness schedule and global hotkeys. Download `MonitorControlCenter.exe` from
[Releases](../../releases/latest) and run it; no installation is needed (Windows 10/11 x64).
Make sure DDC/CI is enabled in your monitor's on-screen menu. The user interface is in Turkish.

## Lisans

[MIT](LICENSE)
