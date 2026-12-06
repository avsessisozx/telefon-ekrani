# Telefon Ekranı

**Türkçe** · [English](README.md)

Ekranı kırık Android telefonu bilgisayardan kullanmayı sağlayan küçük bir Windows aracı.
Telefonun görüntüsünü [scrcpy](https://github.com/Genymobile/scrcpy) ile aktarır, fare ve klavyeyle kontrol edersiniz.

![Arayüz](screenshot.png)

## Ne yapıyor

- Telefonu USB'den ya da **kablosuz** (Wi-Fi ADB, port 5555) bulur ve ekranı ayrı bir pencerede açar.
- Tek tıkla açar/kapatır; telefon bağlanınca **otomatik** başlatır.
- **Kablosuz:** son kullanılan IP'yi hatırlar; açılışta ve bağlantı koparsa o IP'ye kendisi bağlanır. Telefon her açılışta 5555'te dinliyorsa (ör. [Redmi Sunucu](https://github.com/avsessisozx/redmi-sunucu) modülü) kablo hiç gerekmez.
- **Tek adb kuralı:** yalnızca paketin içindeki `tools\adb.exe` kullanılır. Açılışta çalışan bütün adb sunucuları kapatılır, sunucu bu sürümle yeniden başlatılır. Böylece bilgisayardaki farklı adb sürümlerinin birbirini devre dışı bırakması engellenir.
- **Anahtar kontrolü:** bilgisayarın ADB anahtarının parmak izini gösterir. Telefon bu anahtarı tanımıyorsa net bir **"Anahtar uyuşmuyor"** uyarısı verir ve ne yapılacağını söyler.
- **Durum uyarısı (v1.2.0):** telefon recovery'ye, bootloader'a (fastboot) ya da sideload'a düşerse kart kırmızı olur, pencere öne gelir ve ses çalar. Telefon 30 sn bulunamazsa "USB kablosunu tak", 90 sn "offline" kalırsa (donmuş) "güç tuşuna 15 sn bas" der.
- **Kurtarma düğmeleri:** *Android'i başlat*, *Recovery*, *Bootloader*. Her biri onay ister; recovery/bootloader'dan normal açılış adb ya da fastboot ile yapılır. Silme/format düğmesi **yoktur**.
- **Recovery ekranını gör:** telefon OrangeFox recovery'deyken ekranın görüntüsünü 3 sn'de bir gösterir (yalnız bakmak için; dokunma yok). Telefon recovery'den çıkınca kendiliğinden durur.
- **Ne oldu? (rapor):** pil, kablo/şarj kaynağı, açık kalma süresi, son açılış nedenleri ve Redmi Sunucu günlüğünün son satırları. Android'de ve recovery'de çalışır; *Kopyala* ile paylaşılır.

## İndirme ve çalıştırma

1. [Releases](../../releases) sayfasından `TelefonEkrani-vX.Y.Z-win64.zip` indir, bir klasöre çıkart.
2. Telefonu USB ile bağla (telefon açık, USB hata ayıklama açık olmalı) ya da kablosuz için 4. adıma geç.
3. `TelefonEkrani.exe` dosyasına çift tıkla.
4. Kablosuz: **Kablosuz bağlan**'a tıkla, telefonun IP'sini yaz (ilk seferde bir kez). Sonraki açılışlarda kendiliğinden bağlanır.

Cihaz hazırsa ekran kendiliğinden açılır. Kurulum gerekmez: adb ve scrcpy paketin içinde.

## Dosyalar

| Dosya | İşi |
|---|---|
| `TelefonEkrani.exe` | Arayüz (tek dosya, C# WinForms) |
| `tools\adb.exe` | Kullanılan **tek** adb |
| `tools\AdbWinApi.dll`, `tools\AdbWinUsbApi.dll` | adb'nin USB sürücü katmanı |
| `tools\scrcpy.exe` + `tools\*.dll` | Görüntü aktarımı ve kod çözme |
| `tools\scrcpy-server` | Telefona itilen scrcpy sunucusu |
| `tools\fastboot.exe`, `tools\libwinpthread-1.dll` | Bootloader modunu görmek ve oradan yeniden başlatmak |
| `data\` | Çalışma anında oluşur (adb geçici dosyaları, hatırlanan kablosuz IP: `kablosuz-ip.txt`) |
| `OKUBENI.txt` | Kısa kullanım notu |
| `src\Program.cs` | Kaynak kodun tamamı |
| `build.ps1` | Derleme + ikon + paketleme betiği |
| `screenshot.png` | Bu README'deki görüntü |

Çalışma anında üretilenler: `data\adb.log`, `selftest.txt` (yalnızca `--selftest` ile).

## Arayüz

- **Kalite** — Hızlı (800) / Dengeli (1024) / Yüksek (1600). Düşük değer daha akıcıdır.
- **Bağlanınca otomatik aç** — varsayılan açık (USB ya da kablosuz).
- **Yenile** — cihaz listesini hemen tazeler.
- **Kablosuz bağlan** — kablo takılıysa telefonun IP'sini bulur; telefon zaten 5555'te dinlemiyorsa `adb tcpip 5555` yapar, sonra bağlanır. Kablo yoksa IP sorar ve doğrudan bağlanır. Başarılı IP hatırlanır.
- **Tanılama** — adb yolu/sürümü, anahtar parmak izi, kapatılan adb süreçleri, cihaz listesi.

Kapatmak için büyük düğme **Durdur** olur; tıklayınca görüntü penceresi kapanır.

## Sorun giderme

### "Anahtar uyuşmuyor"

Telefon, bu bilgisayarın ADB anahtarını tanımıyor. Ekran kırık olduğu için telefondaki
"İzin ver" penceresine basılamaz. Bir kez recovery'den anahtar eklenir:

```bat
:: 1) Telefonu kapat (güç 10 sn). Ses Açma + Güç ile OrangeFox recovery'ye gir.
:: 2) Aşağıdaki komutları KENDİ adb'mizle çalıştır:
cd tools
adb devices
adb push %USERPROFILE%\.android\adbkey.pub /tmp/k.pub
adb shell "cat /tmp/k.pub >> /data/misc/adb/adb_keys"
adb shell "chown system:shell /data/misc/adb/adb_keys"
adb shell "chmod 640 /data/misc/adb/adb_keys"
adb shell "restorecon /data/misc/adb/adb_keys"
adb reboot
```

`adb devices` çıktısında `recovery` görünüyorsa doğru yerdesin. `data` şifreliyse
recovery'nin decrypt ekranından PIN girilmesi gerekir.

### "Telefon bağlı değil"

- Kablo **veri kablosu** olmalı (şarj-only kablo görünmez).
- Telefon açık olmalı; kapalıyken yalnızca şarj animasyonu çıkar.
- USB hata ayıklama açık olmalı.
- Kabloyu doğrudan anakart portuna tak, hub kullanma.

### "Telefon recovery'de"

Android kapalıdır, ekran aktarılamaz. **Wipe / Format'a dokunma.** "Recovery ekranını gör" ile
ne gösterdiğine bak, "Ne oldu?" ile açılış nedenlerini oku, "Android'i başlat" ile normal aç.
Pil bittiğinde ya da tuşlar takılı kalınca telefon recovery'de açılabilir.

### "Telefon yanıt vermiyor"

USB'de görünüyor ama adb "offline" kalıyor. Android yine de açık olabilir. En sık nedeni,
iki adb kullanan programın (ör. iki Telefon Ekranı) aynı anda açık olmasıdır; v1.2.1'den
beri ikinci kopya hiç açılmaz. Kabloyu çıkarıp tak; düzelmezse güç tuşuna 15 sn basılı tut.

### Telefonun IP'si değişti

Modem telefona yeni IP verirse kablosuz bağlantı eski adreste kalır. Telefon USB'ye bir kez
takılınca program yeni IP'yi okur ve kaydeder. Kalıcı çözüm: modemde telefona sabit IP ver
(DHCP rezervasyonu).

### adb çakışması

Program her açılışta çalışan adb süreçlerini kapatır ve kendi `tools\adb.exe`'siyle
sunucuyu yeniden başlatır. Tanılama ekranında kaç süreç kapatıldığı görünür.

## Kaynaktan derleme

Gereken: Windows + .NET Framework 4.x (Windows'ta hazırdır) ve `tools` klasöründe scrcpy.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Çıktı: `release\TelefonEkrani-v<surum>-win64.zip`

`--selftest` ile arayüz açmadan kontrol:

```powershell
TelefonEkrani.exe --selftest
type selftest.txt
```

Diğer komut satırı seçenekleri: `--rapor` (rapor.txt yazar), `--recovery-ekran` (recovery.png yazar),
`--recovery-gor` (yalnız recovery görüntüleyicisini açar).

## Notlar

- Windows 10/11 64-bit. Ek kurulum yok.
- EXE imzasız olduğu için SmartScreen "Yine de çalıştır" diyebilir.
- Fiziksel ekran tamirinin yerini tutmaz; kullanım ve veri kurtarma içindir.
- Program hiçbir veriyi dışarı göndermez; ağa yalnızca `adb connect` (kablosuz mod) sırasında çıkar.

## Lisans

MIT
