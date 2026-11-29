# Telefon Ekranı

Ekranı kırık Android telefonu bilgisayardan kullanmayı sağlayan küçük bir Windows aracı.
Telefonun görüntüsünü [scrcpy](https://github.com/Genymobile/scrcpy) ile aktarır, fare ve klavyeyle kontrol edersiniz.

![Arayüz](screenshot.png)

## Ne yapıyor

- Telefonu USB'den bulur ve ekranı ayrı bir pencerede açar.
- Tek tıkla açar/kapatır; kablo takılınca **otomatik** başlatır.
- **Tek adb kuralı:** yalnızca paketin içindeki `tools\adb.exe` kullanılır. Açılışta çalışan bütün adb sunucuları kapatılır, sunucu bu sürümle yeniden başlatılır. Böylece bilgisayardaki farklı adb sürümlerinin birbirini devre dışı bırakması engellenir.
- **Anahtar kontrolü:** bilgisayarın ADB anahtarının parmak izini gösterir. Telefon bu anahtarı tanımıyorsa net bir **"Anahtar uyuşmuyor"** uyarısı verir ve ne yapılacağını söyler.

## İndirme ve çalıştırma

1. [Releases](../../releases) sayfasından `TelefonEkrani-v1.0.0-win64.zip` indir, bir klasöre çıkart.
2. Telefonu USB ile bağla (telefon açık, USB hata ayıklama açık olmalı).
3. `TelefonEkrani.exe` dosyasına çift tıkla.

Cihaz hazırsa ekran kendiliğinden açılır. Kurulum gerekmez: adb ve scrcpy paketin içinde.

## Dosyalar

| Dosya | İşi |
|---|---|
| `TelefonEkrani.exe` | Arayüz (tek dosya, C# WinForms) |
| `tools\adb.exe` | Kullanılan **tek** adb |
| `tools\AdbWinApi.dll`, `tools\AdbWinUsbApi.dll` | adb'nin USB sürücü katmanı |
| `tools\scrcpy.exe` + `tools\*.dll` | Görüntü aktarımı ve kod çözme |
| `tools\scrcpy-server` | Telefona itilen scrcpy sunucusu |
| `data\` | Çalışma anında oluşur (adb geçici dosyaları) |
| `OKUBENI.txt` | Kısa kullanım notu |
| `src\Program.cs` | Kaynak kodun tamamı |
| `build.ps1` | Derleme + ikon + paketleme betiği |
| `screenshot.png` | Bu README'deki görüntü |

Çalışma anında üretilenler: `data\adb.log`, `selftest.txt` (yalnızca `--selftest` ile).

## Arayüz

- **Kalite** — Hızlı (800) / Dengeli (1024) / Yüksek (1600). Düşük değer daha akıcıdır.
- **Kablo takılınca otomatik aç** — varsayılan açık.
- **Yenile** — cihaz listesini hemen tazeler.
- **Kablosuz bağlan** — `adb tcpip 5555` yapar, telefonun IP'sini bulur, bağlanır. Sonrasında kabloyu çıkarabilirsin.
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

## Notlar

- Windows 10/11 64-bit. Ek kurulum yok.
- EXE imzasız olduğu için SmartScreen "Yine de çalıştır" diyebilir.
- Fiziksel ekran tamirinin yerini tutmaz; kullanım ve veri kurtarma içindir.
- Program hiçbir veriyi dışarı göndermez; ağa yalnızca `adb connect` (kablosuz mod) sırasında çıkar.

## Lisans

MIT
