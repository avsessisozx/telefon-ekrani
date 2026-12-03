param(
    [string]$Version = "1.2.0",
    [string]$ScrcpyDir = "E:\deepseek\denememe\tools\scrcpy-win64-v5.0.1",
    [string]$FastbootExe = "C:\adb\platform-tools\fastboot.exe"
)

$ErrorActionPreference = "Stop"
$root  = Split-Path -Parent $MyInvocation.MyCommand.Path
$build = Join-Path $root "build"
$dist  = Join-Path $root "dist\TelefonEkrani"
$rel   = Join-Path $root "release"

New-Item -ItemType Directory -Force -Path $build | Out-Null
New-Item -ItemType Directory -Force -Path $rel   | Out-Null

# ---------------------------------------------------------------- 1) IKON
Add-Type -AssemblyName System.Drawing

function New-AppIcon([string]$path) {
    $size = 256
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g   = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # yuvarlak kare arka plan
    $rad = 58; $d = $rad * 2
    $bg = New-Object System.Drawing.Drawing2D.GraphicsPath
    $bg.AddArc(0, 0, $d, $d, 180, 90)
    $bg.AddArc($size - $d, 0, $d, $d, 270, 90)
    $bg.AddArc($size - $d, $size - $d, $d, $d, 0, 90)
    $bg.AddArc(0, $size - $d, $d, $d, 90, 90)
    $bg.CloseFigure()

    $p1 = [System.Drawing.Point]::new(0, 0)
    $p2 = [System.Drawing.Point]::new($size, $size)
    $c1 = [System.Drawing.Color]::FromArgb(110, 130, 255)
    $c2 = [System.Drawing.Color]::FromArgb(88, 101, 242)
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new($p1, $p2, $c1, $c2)
    $g.FillPath($brush, $bg)

    # telefon govdesi
    $pw = 96; $ph = 156
    $px = ($size - $pw) / 2; $py = ($size - $ph) / 2
    $pen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, 12)
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $phone = New-Object System.Drawing.Drawing2D.GraphicsPath
    $rr = 20; $dd = $rr * 2
    $phone.AddArc($px, $py, $dd, $dd, 180, 90)
    $phone.AddArc($px + $pw - $dd, $py, $dd, $dd, 270, 90)
    $phone.AddArc($px + $pw - $dd, $py + $ph - $dd, $dd, $dd, 0, 90)
    $phone.AddArc($px, $py + $ph - $dd, $dd, $dd, 90, 90)
    $phone.CloseFigure()
    $g.DrawPath($pen, $phone)

    # ekran cizgileri
    $line = [System.Drawing.Pen]::new([System.Drawing.Color]::White, 10)
    $line.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $line.EndCap   = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($line, ($px + 26), ($py + 58), ($px + $pw - 26), ($py + 58))
    $g.DrawLine($line, ($px + 26), ($py + 88), ($px + $pw - 40), ($py + 88))

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $png = $ms.ToArray()

    $fs = [System.IO.File]::Create($path)
    $bw = [System.IO.BinaryWriter]::new($fs)
    $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]1)
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$png.Length); $bw.Write([UInt32]22)
    $bw.Write($png)
    $bw.Close(); $fs.Close()

    $g.Dispose(); $bmp.Dispose()
    Write-Host "  ikon olusturuldu"
}

$ico = Join-Path $build "app.ico"
New-AppIcon $ico

# ---------------------------------------------------------------- 2) DERLE
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe bulunamadi: $csc" }

$src     = Join-Path $root "src\Program.cs"
$srcBom  = Join-Path $build "Program.cs"
$text    = [System.IO.File]::ReadAllText($src, [System.Text.Encoding]::UTF8)
[System.IO.File]::WriteAllText($srcBom, $text, (New-Object System.Text.UTF8Encoding($true)))

$exe = Join-Path $build "TelefonEkrani.exe"
if (Test-Path $exe) { Remove-Item $exe -Force }

Write-Host "  derleniyor..."
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:$ico /out:$exe `
       /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
       $srcBom

if (-not (Test-Path $exe)) { throw "derleme basarisiz" }
Write-Host ("  exe: {0:N0} bayt" -f (Get-Item $exe).Length)

# ---------------------------------------------------------------- 3) PAKET
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dist | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $dist "tools") | Out-Null

Copy-Item $exe $dist -Force
Copy-Item (Join-Path $ScrcpyDir "*") (Join-Path $dist "tools") -Recurse -Force
# fastboot: bootloader modunu gormek ve oradan yeniden baslatmak icin
if (Test-Path $FastbootExe) {
    Copy-Item $FastbootExe (Join-Path $dist "tools") -Force
    $pt = Join-Path (Split-Path $FastbootExe) "libwinpthread-1.dll"
    if (Test-Path $pt) { Copy-Item $pt (Join-Path $dist "tools") -Force }
} else { Write-Host "  UYARI: fastboot.exe yok, bootloader algilanmaz" }

$okube = @"
TELEFON EKRANI  v$Version
=========================

Ne ise yarar?
  Ekrani kirik Android telefonu bilgisayardan kullanmanizi saglar.
  Goruntuyu scrcpy ile aktarir, fare ve klavyeyle kontrol edersiniz.

Nasil kullanilir?
  1. Telefonu USB kablosuyla bilgisayara takin.
  2. Telefon acik olsun ve USB hata ayiklama acik olsun.
  3. TelefonEkrani.exe dosyasina cift tiklayin.
  4. Telefon bagliysa ekran otomatik acilir, degilse "Ekran Ac" dugmesine basin.

Ilk seferde izin isterse:
  Ekran kirik oldugu icin "Izin ver" penceresine basamazsiniz.
  Bir kez recovery uzerinden anahtar eklenmesi gerekir; ayrintilar README'de.

Gereksinimler:
  Windows 10/11 (64 bit). Baska bir sey kurmaniz gerekmez.
  adb ve scrcpy bu paketin icinde gelir.

Ayarlar:
  Kalite  : Hizli (800) / Dengeli (1024) / Yuksek (1600)
  Otomatik: Kablo takilinca kendiliginden acilir.

Kurtarma (v1.2.0):
  Telefon recovery / bootloader'a duserse kart kirmizi olur, ses calar.
  "Android'i baslat" telefonu normal acar. Wipe / Format'a dokunmayin.
  "Recovery ekranini gor" recovery ekraninin goruntusunu gosterir.
  "Ne oldu?" pil, kablo, acilis nedenleri ve sunucu gunlugunu gosterir.
  Telefon "yanit vermiyor" derse guc tusuna 15 sn basili tutun.

Github: https://github.com/avsessisozx
"@
[System.IO.File]::WriteAllText((Join-Path $dist "OKUBENI.txt"), $okube, (New-Object System.Text.UTF8Encoding($false)))

$zip = Join-Path $rel "TelefonEkrani-v$Version-win64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $dist "*") -DestinationPath $zip -CompressionLevel Optimal

Write-Host ""
Write-Host ("PAKET  : {0}" -f $zip)
Write-Host ("BOYUT  : {0:N1} MB" -f ((Get-Item $zip).Length / 1MB))
Write-Host ("EXE    : {0}" -f $exe)
