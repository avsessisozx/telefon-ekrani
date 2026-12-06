using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace TelefonEkrani
{
    // ---------------------------------------------------------------- dil
    // Windows arayuz dili Turkce ise Turkce, degilse Ingilizce.
    internal static class L
    {
        // TE_LANG=en / tr ile elle secilebilir (deneme icin).
        public static readonly bool TR =
            (Environment.GetEnvironmentVariable("TE_LANG") ??
             System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) == "tr";
        public static string T(string tr, string en) { return TR ? tr : en; }
    }
    // ---------------------------------------------------------------- cihaz
    internal class DeviceInfo
    {
        public string Serial = "";
        public string State = "";
        public string Model = "";
        public bool Fastboot;
    }

    // ---------------------------------------------------------------- araclar
    internal static class Tool
    {
        public static string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static string AdbPath = "adb";
        public static string ScrcpyPath = "scrcpy";
        public static string FastbootPath = null;
        public static bool AdbBundled;

        // adb, calisma klasorune yazamazsa (kisitli TEMP) sunucu hic acilmaz.
        // Bu yuzden adb/scrcpy'ye kendi yazilabilir gecici klasorumuzu veriyoruz.
        public static string EnvDir
        {
            get { return Path.Combine(BaseDir, "data"); }
        }

        public static void ApplyEnv(ProcessStartInfo psi)
        {
            try
            {
                string d = EnvDir;
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                psi.EnvironmentVariables["TMP"] = d;
                psi.EnvironmentVariables["TEMP"] = d;
            }
            catch { }
        }

        public static void Locate()
        {
            // TEK ADB KURALI: once paketin icindeki tools\adb.exe
            AdbPath = First(new string[] {
                Path.Combine(BaseDir, @"tools\adb.exe"),
                Path.Combine(BaseDir, @"tools\platform-tools\adb.exe"),
                Path.Combine(BaseDir, "adb.exe")
            });
            AdbBundled = (AdbPath != null);
            if (AdbPath == null) AdbPath = "adb";   // son care: PATH

            ScrcpyPath = First(new string[] {
                Path.Combine(BaseDir, @"tools\scrcpy.exe"),
                Path.Combine(BaseDir, @"tools\scrcpy\scrcpy.exe"),
                Path.Combine(BaseDir, "scrcpy.exe")
            });
            if (ScrcpyPath == null) ScrcpyPath = "scrcpy";

            FastbootPath = First(new string[] {
                Path.Combine(BaseDir, @"tools\fastboot.exe"),
                Path.Combine(BaseDir, "fastboot.exe")
            });
        }

        private static string First(string[] paths)
        {
            for (int i = 0; i < paths.Length; i++)
                if (File.Exists(paths[i])) return paths[i];
            return null;
        }

        public static string Run(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                ApplyEnv(psi);

                Process p = new Process();
                p.StartInfo = psi;

                StringBuilder sb = new StringBuilder();
                object gate = new object();
                DataReceivedEventHandler h = delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (gate) { sb.AppendLine(e.Data); }
                };
                p.OutputDataReceived += h;
                p.ErrorDataReceived += h;

                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                }
                Thread.Sleep(120);
                lock (gate) { return sb.ToString(); }
            }
            catch (Exception ex)
            {
                return "HATA: " + ex.Message;
            }
        }

        // Ciktiyi bayt olarak okur (ekran goruntusu gibi ikili veriler icin).
        public static byte[] RunBinary(string exe, string args, int timeoutMs, out string err)
        {
            err = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                ApplyEnv(psi);
                Process p = Process.Start(psi);
                StringBuilder eb = new StringBuilder();
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (eb) { eb.AppendLine(e.Data); } };
                p.BeginErrorReadLine();
                MemoryStream ms = new MemoryStream();
                Thread reader = new Thread(new ThreadStart(delegate
                {
                    try { p.StandardOutput.BaseStream.CopyTo(ms); } catch { }
                }));
                reader.IsBackground = true;
                reader.Start();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    err = L.T("zaman asimi", "timed out");
                }
                reader.Join(3000);
                lock (eb) { if (err.Length == 0) err = eb.ToString().Trim(); }
                return ms.ToArray();
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return new byte[0];
            }
        }

        // Fastboot (bootloader) modundaki cihazlar adb'de gorunmez; ayrica sorulur.
        public static List<DeviceInfo> FastbootDevices()
        {
            List<DeviceInfo> list = new List<DeviceInfo>();
            if (FastbootPath == null) return list;
            string o = Run(FastbootPath, "devices", 5000);
            string[] lines = o.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || parts[1] != "fastboot") continue;
                DeviceInfo d = new DeviceInfo();
                d.Serial = parts[0];
                d.State = "bootloader";
                d.Fastboot = true;
                list.Add(d);
            }
            return list;
        }

        // Kucuk bir kabuk betigini telefona yazip calistirir (tirnak sorunu olmasin diye).
        // root: Android'de su ile calistir. Recovery zaten root.
        public static string RunScript(DeviceInfo d, string script, bool root, int timeoutMs)
        {
            string local = Path.Combine(EnvDir, "betik.sh");
            try
            {
                if (!Directory.Exists(EnvDir)) Directory.CreateDirectory(EnvDir);
                File.WriteAllText(local, script.Replace("\r", ""), new UTF8Encoding(false));
            }
            catch (Exception ex) { return "HATA: " + ex.Message; }
            string remote = d.State == "recovery" ? "/tmp/te_betik.sh" : "/data/local/tmp/te_betik.sh";
            Run(AdbPath, "-s " + d.Serial + " push \"" + local + "\" " + remote, 15000);
            string cmd = (root && d.State == "device") ? "su -c 'sh " + remote + "'" : "sh " + remote;
            string o = Run(AdbPath, "-s " + d.Serial + " shell \"" + cmd + "; rm -f " + remote + "\"", timeoutMs);
            return o;
        }

        public static List<DeviceInfo> Devices()
        {
            List<DeviceInfo> list = new List<DeviceInfo>();
            string o = Run(AdbPath, "devices -l", 6000);
            string[] lines = o.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("List of devices")) continue;
                if (line.StartsWith("*")) continue;
                if (line.StartsWith("HATA")) continue;

                string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;

                DeviceInfo d = new DeviceInfo();
                d.Serial = parts[0];
                d.State = parts[1];
                if (!IsKnownState(d.State)) continue;
                for (int k = 2; k < parts.Length; k++)
                {
                    if (parts[k].StartsWith("model:"))
                        d.Model = parts[k].Substring(6).Replace("_", " ");
                }
                list.Add(d);
            }
            return list;
        }

        public static bool IsKnownState(string s)
        {
            return s == "device" || s == "offline" || s == "unauthorized" ||
                   s == "recovery" || s == "bootloader" || s == "sideload" ||
                   s == "host" || s == "no";
        }

        // ---- kablosuz: son kullanilan IP'yi hatirla
        public static string IpFile
        {
            get { return Path.Combine(EnvDir, "kablosuz-ip.txt"); }
        }

        public static string LoadIp()
        {
            try
            {
                if (!File.Exists(IpFile)) return "";
                string s = File.ReadAllText(IpFile).Trim();
                return IsIp(s) ? s : "";
            }
            catch { return ""; }
        }

        public static void SaveIp(string ip)
        {
            try
            {
                if (!Directory.Exists(EnvDir)) Directory.CreateDirectory(EnvDir);
                File.WriteAllText(IpFile, ip);
            }
            catch { }
        }

        public static bool IsIp(string s)
        {
            return Regex.IsMatch(s ?? "", @"^\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}$");
        }

        public static bool IsWireless(string serial)
        {
            return serial.IndexOf(':') > 0 && !serial.StartsWith("emulator-");
        }

        // Telefon 5555'te dinliyorsa (Redmi Sunucu modulu ya da daha once tcpip) kablosuz baglanir.
        public static bool Connect(string ip, out string output)
        {
            Run(AdbPath, "disconnect " + ip + ":5555", 4000);   // eski "offline" kaydini temizle
            output = Run(AdbPath, "connect " + ip + ":5555", 7000).Trim();
            string o = output.ToLowerInvariant();
            return o.Contains("connected to") && !o.Contains("cannot") && !o.Contains("failed");
        }

        // Oncelik: Android > recovery > bootloader/sideload > yetkisiz > baglaniyor.
        public static int Rank(string state)
        {
            switch (state)
            {
                case "device": return 0;
                case "recovery": return 1;
                case "bootloader": return 2;
                case "sideload": return 3;
                case "unauthorized": return 4;
                case "offline": return 6;
                default: return 5;
            }
        }

        public static DeviceInfo Pick(List<DeviceInfo> list)
        {
            DeviceInfo best = null;
            for (int i = 0; i < list.Count; i++)
            {
                DeviceInfo d = list[i];
                if (d.Serial.StartsWith("emulator-")) continue;
                if (best == null || Rank(d.State) < Rank(best.State)) best = d;
            }
            return best;
        }

        public static List<DeviceInfo> AllDevices()
        {
            List<DeviceInfo> l = Devices();
            l.AddRange(FastbootDevices());
            return l;
        }
    }

    // ---------------------------------------------------------------- adb koruma
    internal static class AdbGuard
    {
        public static List<string> Notes = new List<string>();
        public static List<string> OtherAdb = new List<string>();
        public static string ClientVersion = "?";
        public static bool VersionClashFixed;

        public static string KeyPubPath
        {
            get
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(home, @".android\adbkey.pub");
            }
        }

        public static bool KeyExists
        {
            get { try { return File.Exists(KeyPubPath); } catch { return false; } }
        }

        public static DateTime KeyDate
        {
            get { try { return File.GetLastWriteTime(KeyPubPath); } catch { return DateTime.MinValue; } }
        }

        public static string Fingerprint
        {
            get
            {
                try
                {
                    if (!KeyExists) return L.T("(anahtar yok)", "(no key)");
                    string text = File.ReadAllText(KeyPubPath).Trim();
                    string[] parts = text.Split(' ');
                    if (parts.Length < 1) return L.T("(okunamadi)", "(unreadable)");
                    byte[] raw = Convert.FromBase64String(parts[0]);
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] h = sha.ComputeHash(raw);
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("X2"));
                        return sb.ToString();
                    }
                }
                catch { return L.T("(okunamadi)", "(unreadable)"); }
            }
        }

        // Tek adb'yi garantile: baska sunuculari kapat, kendi sunucumuzu baslat.
        public static void EnsureSingle(string adbPath)
        {
            Notes.Clear();
            OtherAdb.Clear();

            string selfFull = "";
            try { selfFull = Path.GetFullPath(adbPath).ToLowerInvariant(); } catch { }

            // 1) Calisan TUM adb sureclerini kapat (surum cakismasi bunlardan cikiyor)
            Process[] procs = Process.GetProcessesByName("adb");
            int killed = 0;
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    OtherAdb.Add("pid " + procs[i].Id);
                    procs[i].Kill();
                    killed++;
                }
                catch { }
            }
            if (killed > 0)
                Notes.Add(killed + L.T(" adet calisan adb sunucusu kapatildi.", " running adb server(s) stopped."));

            // 2) PATH'te baska adb kopyasi var mi (bilgi amacli)
            int pathCopies = 0;
            try
            {
                string envPath = Environment.GetEnvironmentVariable("PATH");
                string[] dirs = envPath.Split(';');
                for (int i = 0; i < dirs.Length; i++)
                {
                    string d = dirs[i].Trim().Trim('"');
                    if (d.Length == 0) continue;
                    string cand = Path.Combine(d, "adb.exe");
                    if (!File.Exists(cand)) continue;
                    string full = "";
                    try { full = Path.GetFullPath(cand).ToLowerInvariant(); } catch { }
                    if (full == selfFull) continue;
                    pathCopies++;
                }
            }
            catch { }
            if (pathCopies > 0)
                Notes.Add(L.T("PATH'te ", "PATH has ") + pathCopies + L.T(" adet baska adb.exe var (kullanilmiyor).", " other adb.exe (not used)."));

            // 3) Kendi sunucumuzu sifirla ve baslat
            Tool.Run(adbPath, "kill-server", 8000);
            Thread.Sleep(700);
            string startOut = Tool.Run(adbPath, "start-server", 15000);
            if (startOut.IndexOf("doesn't match", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                VersionClashFixed = true;
                Notes.Add(L.T("Surum cakismasi bulundu, sunucu bu surumle yeniden baslatildi.", "Version clash found, server restarted with this version."));
            }

            bool serverOk = false;
            for (int i = 0; i < 6; i++)
            {
                string chk = Tool.Run(adbPath, "devices", 6000);
                if (chk.IndexOf("List of devices attached") >= 0) { serverOk = true; break; }
                Thread.Sleep(600);
            }
            if (!serverOk)
                Notes.Add(L.T("UYARI: adb sunucusu baslatilamadi (port mesgul olabilir).", "WARNING: adb server could not start (port may be busy)."));

            // 4) Surum
            string v = Tool.Run(adbPath, "version", 8000);
            string[] vlines = v.Replace("\r", "").Split('\n');
            for (int i = 0; i < vlines.Length; i++)
            {
                string l = vlines[i].Trim();
                if (l.StartsWith("Version "))
                {
                    ClientVersion = l.Substring(8).Trim();
                    break;
                }
            }

            // 5) PC anahtari yoksa olustur
            if (!KeyExists)
            {
                Notes.Add(L.T("PC anahtari yok, olusturuluyor...", "No PC key, creating one..."));
                try
                {
                    string dir = Path.GetDirectoryName(KeyPubPath);
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    Tool.Run(adbPath, "keygen \"" + Path.Combine(dir, "adbkey") + "\"", 8000);
                }
                catch { }
                if (!KeyExists) Tool.Run(adbPath, "devices", 8000);
                Notes.Add(KeyExists ? L.T("Anahtar olusturuldu.", "Key created.") : L.T("DIKKAT: anahtar olusturulamadi!", "WARNING: key could not be created!"));
            }

            Notes.Add("adb: " + Path.GetFileName(adbPath) + L.T("  surum ", "  version ") + ClientVersion);
            Notes.Add(L.T("PC anahtari: ", "PC key: ") + Fingerprint + "  (" +
                      (KeyDate == DateTime.MinValue ? "-" : KeyDate.ToString("dd.MM.yyyy")) + ")");
        }
    }

    // ---------------------------------------------------------------- recovery ekrani
    // Recovery'de screencap yok. OrangeFox ekrani once kendi bellegindeki bir yuzeye cizer;
    // bu yuzey /proc/<pid>/mem uzerinden okunur. Redmi Note 10 Pro (sweet) + OrangeFox R12.1 icin.
    internal static class RecoveryScreen
    {
        public const int Width = 1080, Height = 2400, Stride = 4352, Header = 0x1000;
        public const int RegionSize = Stride * Height + Header;

        private const string Script = @"
import os, sys
out = sys.stdout.buffer
def hata(m):
    out.write(b'HATA:' + m.encode()); out.flush(); sys.exit(0)
pid = None
for p in os.listdir('/proc'):
    if p.isdigit():
        try:
            if os.readlink('/proc/%s/exe' % p).endswith('/recovery'):
                pid = p; break
        except OSError:
            pass
if pid is None:
    hata('recovery sureci bulunamadi')
start = None
for line in open('/proc/%s/maps' % pid):
    f = line.split(None, 5)
    a, b = [int(x, 16) for x in f[0].split('-')]
    if b - a == SIZE and f[1] == 'rw-p' and 'scudo:secondary' in line:
        start = a; break
if start is None:
    hata('ekran yuzeyi bulunamadi')
fd = os.open('/proc/%s/mem' % pid, os.O_RDONLY)
off, end = start + HEADER, start + SIZE
while off < end:
    d = os.pread(fd, min(1 << 20, end - off), off)
    if not d:
        break
    out.write(d)
    off += len(d)
out.flush()
";

        private static bool pushed;

        // Yeni recovery oturumunda /tmp bostur; betik yeniden gonderilsin.
        public static void Reset() { pushed = false; }

        public static Bitmap Capture(string serial, out string err)
        {
            err = "";
            if (!pushed)
            {
                string local = Path.Combine(Tool.EnvDir, "recovery_ekran.py");
                try
                {
                    if (!Directory.Exists(Tool.EnvDir)) Directory.CreateDirectory(Tool.EnvDir);
                    File.WriteAllText(local, Script.Replace("SIZE", RegionSize.ToString()).Replace("HEADER", Header.ToString()).Replace("\r", ""), new UTF8Encoding(false));
                }
                catch (Exception ex) { err = ex.Message; return null; }
                string po = Tool.Run(Tool.AdbPath, "-s " + serial + " push \"" + local + "\" /tmp/te_ekran.py", 15000);
                if (po.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0) { err = po.Trim(); return null; }
                pushed = true;
            }
            byte[] data = Tool.RunBinary(Tool.AdbPath, "-s " + serial + " exec-out python3 /tmp/te_ekran.py", 30000, out err);
            if (data.Length >= 5 && data[0] == 'H' && data[1] == 'A' && data[2] == 'T' && data[3] == 'A' && data[4] == ':')
            {
                err = Encoding.UTF8.GetString(data, 5, Math.Min(200, data.Length - 5));
                return null;
            }
            if (data.Length < Stride * Height)
            {
                pushed = false;   // recovery yeniden baslamis olabilir, betik yeniden gonderilsin
                if (err.Length == 0) err = L.T("eksik veri (", "incomplete data (") + data.Length + L.T(" bayt)", " bytes)");
                return null;
            }
            err = "";
            Bitmap bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            System.Drawing.Imaging.BitmapData bd = bmp.LockBits(new Rectangle(0, 0, Width, Height),
                System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            byte[] row = new byte[bd.Stride];
            for (int y = 0; y < Height; y++)
            {
                int src = y * Stride;
                for (int x = 0; x < Width; x++)
                {
                    int i = src + x * 4, o = x * 4;
                    row[o] = data[i + 2];      // RGBA -> BGRA
                    row[o + 1] = data[i + 1];
                    row[o + 2] = data[i];
                    row[o + 3] = 255;
                }
                Marshal.Copy(row, 0, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), Width * 4);
            }
            bmp.UnlockBits(bd);
            return bmp;
        }
    }

    // ---------------------------------------------------------------- "ne oldu?" raporu
    internal static class Report
    {
        private const string Common = @"
echo ""--- pil ---""
for f in capacity status temp; do echo ""$f: $(cat /sys/class/power_supply/battery/$f 2>/dev/null)""; done
echo ""kablo (usb/present): $(cat /sys/class/power_supply/usb/present 2>/dev/null)""
echo ""kaynak (usb/real_type): $(cat /sys/class/power_supply/usb/real_type 2>/dev/null)  (USB = bilgisayar portu)""
echo ""--- acik kalma suresi ---""
awk '{printf ""%d sa %d dk\n"", $1/3600, ($1%3600)/60}' /proc/uptime
echo ""--- Redmi Sunucu gunlugu (son 25 satir) ---""
tail -n 25 /data/adb/redmi-sunucu/gunluk.txt 2>&1
";

        private const string AndroidPart = @"
echo ""--- acilis nedenleri (yeniden eskiye) ---""
getprop persist.sys.boot.reason.history
echo ""bu acilis: $(getprop sys.boot.reason)""
";

        private const string RecoveryPart = @"
echo ""--- acilis nedenleri (yeniden eskiye) ---""
if [ -f /data/property/persistent_properties ]; then
  strings /data/property/persistent_properties 2>/dev/null | grep -A8 boot.reason.history | head -9
else
  echo ""/data okunamiyor (sifreli olabilir)""
fi
";

        public static string Build(DeviceInfo d)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(L.T("Telefon Ekranı raporu  ", "Telefon Ekrani report  ") + DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss"));
            if (d == null)
            {
                sb.AppendLine(L.T("Durum: telefon görünmüyor (USB'de de Wi-Fi'de de yok).", "Status: phone not visible (neither on USB nor on Wi-Fi)."));
                sb.AppendLine(L.T("Olası nedenler: şarjı bitmiş ya da kapalı; Wi-Fi'den düşmüş; USB kablosu takılı değil.", "Possible causes: battery empty or powered off; dropped from Wi-Fi; USB cable not connected."));
                sb.AppendLine(L.T("Yapılacak: USB kablosunu tak. Telefon kapalıysa şarja takıp güç tuşuna uzun bas.", "What to do: plug in the USB cable. If the phone is off, charge it and long-press the power button."));
                return sb.ToString();
            }
            sb.AppendLine(L.T("Cihaz: ", "Device: ") + d.Serial + L.T("   durum: ", "   state: ") + StateName(d.State) + (Tool.IsWireless(d.Serial) ? L.T("   (kablosuz)", "   (wireless)") : "   (USB)"));
            if (d.State == "bootloader")
            {
                sb.AppendLine(L.T("Telefon bootloader (fastboot) modunda; Android ve recovery kapalı.", "Phone is in bootloader (fastboot) mode; Android and recovery are off."));
                sb.AppendLine(Tool.Run(Tool.FastbootPath, "-s " + d.Serial + " getvar current-slot", 6000).Trim());
                sb.AppendLine(L.T("Yapılacak: \"Android'i başlat\" düğmesi.", "What to do: press \"Start Android\"."));
                return sb.ToString();
            }
            if (d.State == "unauthorized")
            {
                sb.AppendLine(L.T("Telefon bu bilgisayarın anahtarını tanımıyor; bilgi okunamıyor. README > Anahtar onarımı.", "The phone does not trust this PC's key; nothing can be read. See README > Key repair."));
                return sb.ToString();
            }
            if (d.State != "device" && d.State != "recovery")
            {
                sb.AppendLine(L.T("Bu durumda bilgi okunamıyor.", "Nothing can be read in this state."));
                if (d.State == "offline")
                    sb.AppendLine(L.T("Telefon USB'de görünüyor ama adb cevap vermiyor. Android yine de açık olabilir\r\n", "The phone shows on USB but adb does not answer. Android may still be running\r\n") +
                                  L.T("(sunucu çalışıyor olabilir). Kabloyu çıkarıp tak; düzelmezse güç tuşuna 15 sn bas.", "(a server may be running). Unplug and replug the cable; if that fails, hold power for 15 s."));
                return sb.ToString();
            }
            string script = Common + (d.State == "recovery" ? RecoveryPart : AndroidPart);
            sb.Append(Tool.RunScript(d, script, true, 20000).Replace("\r", "").Replace("\n", "\r\n"));
            return sb.ToString();
        }

        public static string StateName(string s)
        {
            switch (s)
            {
                case "device": return L.T("Android açık", "Android running");
                case "recovery": return "recovery";
                case "bootloader": return "bootloader (fastboot)";
                case "sideload": return "sideload";
                case "unauthorized": return L.T("yetkisiz (anahtar uyuşmuyor)", "unauthorized (key mismatch)");
                case "offline": return L.T("bağlantı kuruluyor", "connecting");
                default: return s;
            }
        }
    }

    // ---------------------------------------------------------------- arayuz
    public class MainForm : Form
    {
        private static readonly Color BG = Color.FromArgb(23, 24, 28);
        private static readonly Color CARD = Color.FromArgb(35, 37, 43);
        private static readonly Color ACCENT = Color.FromArgb(88, 101, 242);
        private static readonly Color OK = Color.FromArgb(87, 217, 138);
        private static readonly Color WARN = Color.FromArgb(250, 176, 40);
        private static readonly Color ERR = Color.FromArgb(237, 82, 82);
        private static readonly Color TXT = Color.FromArgb(240, 242, 245);
        private static readonly Color MUTED = Color.FromArgb(150, 157, 168);

        private Label lblStatus;
        private Label lblDetail;
        private Button btnOpen;
        private ComboBox cmbQuality;
        private CheckBox chkAuto;
        private LinkLabel lnkWireless;
        private LinkLabel lnkRefresh;
        private LinkLabel lnkDiag;
        private Panel card;
        private Button btnBootAndroid;
        private Button btnBootRecovery;
        private Button btnBootLoader;
        private Button btnRecScreen;
        private Button btnReport;
        private TextBox txtLog;
        private System.Windows.Forms.Timer tmr;

        private Process scrcpyProc;
        private DateTime scrcpyStart;
        private bool triedNoAudio;
        private string lastAuto = "";
        private bool busy;
        private bool unauthorizedLogged;
        private string savedIp = "";
        private volatile bool connecting;
        private DateTime lastConnectTry = DateTime.MinValue;
        private DateTime missingSince = DateTime.MinValue;
        private DateTime offlineSince = DateTime.MinValue;
        private bool offlineLogged;
        private string ipCheckedFor = "";
        private string lastState = "";
        private DeviceInfo current;
        private RecoveryViewer viewer;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        public MainForm()
        {
            BuildUi();
            Tool.Locate();
        }

        private void BuildUi()
        {
            this.Text = "Telefon Ekranı  v" + Version;
            this.ClientSize = new Size(424, 520);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = BG;
            this.Font = new Font("Segoe UI", 9f);

            card = new Panel();
            card.Location = new Point(16, 16);
            card.Size = new Size(392, 104);
            card.BackColor = CARD;
            this.Controls.Add(card);

            lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(16, 14);
            lblStatus.Size = new Size(360, 28);
            lblStatus.Font = new Font("Segoe UI Semibold", 12f);
            lblStatus.ForeColor = MUTED;
            lblStatus.BackColor = CARD;
            lblStatus.Text = L.T("●  Hazırlanıyor...", "●  Starting...");
            card.Controls.Add(lblStatus);

            lblDetail = new Label();
            lblDetail.AutoSize = false;
            lblDetail.Location = new Point(16, 44);
            lblDetail.Size = new Size(360, 52);
            lblDetail.Font = new Font("Segoe UI", 8.25f);
            lblDetail.ForeColor = MUTED;
            lblDetail.BackColor = CARD;
            lblDetail.Text = "";
            card.Controls.Add(lblDetail);

            btnOpen = new Button();
            btnOpen.Location = new Point(16, 132);
            btnOpen.Size = new Size(392, 56);
            btnOpen.FlatStyle = FlatStyle.Flat;
            btnOpen.FlatAppearance.BorderSize = 0;
            btnOpen.BackColor = ACCENT;
            btnOpen.ForeColor = Color.White;
            btnOpen.Font = new Font("Segoe UI Semibold", 13f);
            btnOpen.Text = L.T("▶   Ekranı Aç", "▶   Open Screen");
            btnOpen.Cursor = Cursors.Hand;
            btnOpen.Click += new EventHandler(OnMainButton);
            this.Controls.Add(btnOpen);

            Label lblQ = new Label();
            lblQ.Text = L.T("Kalite", "Quality");
            lblQ.Location = new Point(16, 202);
            lblQ.Size = new Size(48, 22);
            lblQ.ForeColor = MUTED;
            this.Controls.Add(lblQ);

            cmbQuality = new ComboBox();
            cmbQuality.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbQuality.Location = new Point(66, 199);
            cmbQuality.Size = new Size(130, 24);
            cmbQuality.FlatStyle = FlatStyle.Flat;
            cmbQuality.BackColor = CARD;
            cmbQuality.ForeColor = TXT;
            cmbQuality.Items.Add(L.T("Hızlı (800)", "Fast (800)"));
            cmbQuality.Items.Add(L.T("Dengeli (1024)", "Balanced (1024)"));
            cmbQuality.Items.Add(L.T("Yüksek (1600)", "High (1600)"));
            cmbQuality.SelectedIndex = 1;
            this.Controls.Add(cmbQuality);

            chkAuto = new CheckBox();
            chkAuto.Text = L.T("Bağlanınca otomatik aç", "Auto-open on connect");
            chkAuto.Location = new Point(210, 199);
            chkAuto.Size = new Size(198, 24);
            chkAuto.ForeColor = TXT;
            chkAuto.BackColor = BG;
            chkAuto.Checked = true;
            this.Controls.Add(chkAuto);

            lnkRefresh = new LinkLabel();
            lnkRefresh.Text = L.T("Yenile", "Refresh");
            lnkRefresh.Location = new Point(16, 232);
            lnkRefresh.Size = new Size(60, 20);
            lnkRefresh.LinkColor = ACCENT;
            lnkRefresh.ActiveLinkColor = Color.White;
            lnkRefresh.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkRefresh.LinkClicked += new LinkLabelLinkClickedEventHandler(delegate { RefreshState(); });
            this.Controls.Add(lnkRefresh);

            lnkWireless = new LinkLabel();
            lnkWireless.Text = L.T("Kablosuz bağlan", "Connect wirelessly");
            lnkWireless.Location = new Point(76, 232);
            lnkWireless.Size = new Size(120, 20);
            lnkWireless.LinkColor = ACCENT;
            lnkWireless.ActiveLinkColor = Color.White;
            lnkWireless.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkWireless.LinkClicked += new LinkLabelLinkClickedEventHandler(OnWireless);
            this.Controls.Add(lnkWireless);

            lnkDiag = new LinkLabel();
            lnkDiag.Text = L.T("Tanılama", "Diagnostics");
            lnkDiag.Location = new Point(200, 232);
            lnkDiag.Size = new Size(80, 20);
            lnkDiag.LinkColor = ACCENT;
            lnkDiag.ActiveLinkColor = Color.White;
            lnkDiag.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkDiag.LinkClicked += new LinkLabelLinkClickedEventHandler(OnDiagnostics);
            this.Controls.Add(lnkDiag);

            Label lblKurtar = new Label();
            lblKurtar.Text = L.T("Kurtarma", "Recovery tools");
            lblKurtar.Location = new Point(16, 262);
            lblKurtar.Size = new Size(392, 18);
            lblKurtar.ForeColor = MUTED;
            this.Controls.Add(lblKurtar);

            btnBootAndroid = SmallButton(L.T("Android'i başlat", "Start Android"), 16, 282, 150);
            btnBootAndroid.Click += new EventHandler(delegate { Reboot("", L.T("Telefon normal açılışla (Android) yeniden başlatılsın mı?", "Reboot the phone normally (into Android)?")); });
            btnBootRecovery = SmallButton("Recovery", 172, 282, 115);
            btnBootRecovery.Click += new EventHandler(delegate { Reboot("recovery", L.T("Telefon recovery'ye yeniden başlatılsın mı?", "Reboot the phone into recovery?")); });
            btnBootLoader = SmallButton("Bootloader", 293, 282, 115);
            btnBootLoader.Click += new EventHandler(delegate { Reboot("bootloader", L.T("Telefon bootloader'a (fastboot) yeniden başlatılsın mı?", "Reboot the phone into bootloader (fastboot)?")); });
            btnRecScreen = SmallButton(L.T("Recovery ekranını gör", "View recovery screen"), 16, 318, 190);
            btnRecScreen.Click += new EventHandler(OnRecoveryScreen);
            btnReport = SmallButton(L.T("Ne oldu? (rapor)", "What happened? (report)"), 212, 318, 196);
            btnReport.Click += new EventHandler(OnReport);

            txtLog = new TextBox();
            txtLog.Location = new Point(16, 360);
            txtLog.Size = new Size(392, 144);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(16, 17, 20);
            txtLog.ForeColor = MUTED;
            txtLog.BorderStyle = BorderStyle.FixedSingle;
            txtLog.Font = new Font("Consolas", 8f);
            this.Controls.Add(txtLog);

            UpdateRescueButtons(null);

            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 2500;
            tmr.Tick += new EventHandler(delegate { RefreshState(); });
        }

        public const string Version = "1.3.0";

        private Button SmallButton(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 30);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(60, 63, 72);
            b.BackColor = CARD;
            b.ForeColor = TXT;
            b.Cursor = Cursors.Hand;
            this.Controls.Add(b);
            return b;
        }

        private void UpdateRescueButtons(DeviceInfo d)
        {
            bool canReboot = d != null && (d.State == "device" || d.State == "recovery" || d.State == "sideload" || d.State == "bootloader");
            btnBootAndroid.Enabled = canReboot;
            btnBootRecovery.Enabled = canReboot;
            btnBootLoader.Enabled = canReboot;
            btnRecScreen.Enabled = d != null && d.State == "recovery";
            btnRecScreen.BackColor = btnRecScreen.Enabled ? ACCENT : CARD;
            btnBootAndroid.BackColor = (d != null && (d.State == "recovery" || d.State == "bootloader")) ? ACCENT : CARD;
        }

        // Yeniden baslatma: Android/recovery'de adb, bootloader'da fastboot ile.
        private void Reboot(string target, string question)
        {
            DeviceInfo d = current;
            if (d == null) { Log(L.T("Telefon görünmüyor; yeniden başlatılamaz.", "Phone not visible; cannot reboot.")); return; }
            if (MessageBox.Show(this, question, "Telefon Ekranı", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string exe, args;
            if (d.Fastboot)
            {
                exe = Tool.FastbootPath;
                args = "-s " + d.Serial + " reboot" + (target.Length > 0 ? " " + target : "");
            }
            else
            {
                exe = Tool.AdbPath;
                args = "-s " + d.Serial + " reboot" + (target.Length > 0 ? " " + target : "");
            }
            Log(L.T("Yeniden başlatılıyor", "Rebooting") + (target.Length > 0 ? " (" + target + ")" : " (Android)") + "...");
            Thread t = new Thread(new ThreadStart(delegate
            {
                string o = Tool.Run(exe, args, 20000).Trim();
                try { this.BeginInvoke((MethodInvoker)delegate { if (o.Length > 0) Log(o); RefreshState(); }); } catch { }
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void OnRecoveryScreen(object sender, EventArgs e)
        {
            if (current == null || current.State != "recovery") { Log(L.T("Telefon recovery'de değil.", "Phone is not in recovery.")); return; }
            if (viewer == null || viewer.IsDisposed)
            {
                viewer = new RecoveryViewer(current.Serial);
                viewer.Show(this);
            }
            else viewer.Activate();
        }

        private void OnReport(object sender, EventArgs e)
        {
            DeviceInfo d = current;
            btnReport.Enabled = false;
            Log(L.T("Rapor hazırlanıyor...", "Preparing report..."));
            Thread t = new Thread(new ThreadStart(delegate
            {
                string r;
                try { r = Report.Build(d); } catch (Exception ex) { r = L.T("Rapor hazırlanamadı: ", "Report failed: ") + ex.Message; }
                try
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        btnReport.Enabled = true;
                        ShowReport(r);
                    });
                }
                catch { }
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void ShowReport(string text)
        {
            Form f = new Form();
            f.Text = L.T("Ne oldu?", "What happened?");
            f.ClientSize = new Size(620, 520);
            f.StartPosition = FormStartPosition.CenterParent;
            f.BackColor = BG; f.ForeColor = TXT; f.Font = this.Font;
            TextBox tb = new TextBox();
            tb.Multiline = true; tb.ReadOnly = true; tb.ScrollBars = ScrollBars.Both; tb.WordWrap = false;
            tb.Location = new Point(12, 12); tb.Size = new Size(596, 456);
            tb.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            tb.BackColor = Color.FromArgb(16, 17, 20); tb.ForeColor = TXT; tb.Font = new Font("Consolas", 8.5f);
            tb.Text = text;
            f.Controls.Add(tb);
            Button kop = new Button();
            kop.Text = L.T("Kopyala", "Copy"); kop.Location = new Point(508, 478); kop.Size = new Size(100, 30);
            kop.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            kop.FlatStyle = FlatStyle.Flat; kop.BackColor = ACCENT; kop.ForeColor = Color.White;
            kop.Click += new EventHandler(delegate { try { Clipboard.SetText(text); kop.Text = L.T("Kopyalandı", "Copied"); } catch { } });
            f.Controls.Add(kop);
            f.Show(this);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Log("Telefon Ekranı v" + Version);
            Log("adb    : " + Tool.AdbPath);
            Log("scrcpy : " + Tool.ScrcpyPath);
            if (Tool.FastbootPath == null) Log(L.T("Not: tools\\fastboot.exe yok, bootloader modu algılanmaz.", "Note: tools\\fastboot.exe missing, bootloader mode will not be detected."));
            if (!Tool.AdbBundled)
                Log(L.T("UYARI: tools\\adb.exe yok, PATH'teki adb kullanılıyor (sürüm çakışması olabilir).", "WARNING: tools\\adb.exe missing, using adb from PATH (version clash possible)."));

            savedIp = Tool.LoadIp();
            Thread t = new Thread(new ThreadStart(delegate
            {
                AdbGuard.EnsureSingle(Tool.AdbPath);
                string connOut = "";
                bool connOk = false;
                if (savedIp.Length > 0)
                {
                    lastConnectTry = DateTime.Now;
                    connOk = Tool.Connect(savedIp, out connOut);
                }
                this.BeginInvoke((MethodInvoker)delegate
                {
                    for (int i = 0; i < AdbGuard.Notes.Count; i++) Log(AdbGuard.Notes[i]);
                    if (savedIp.Length > 0)
                        Log(connOk ? L.T("Kablosuz bağlandı: ", "Connected wirelessly: ") + savedIp + ":5555"
                                   : L.T("Kablosuz bağlanılamadı (", "Wireless connection failed (") + savedIp + "): " + connOut);
                    RefreshState();
                    tmr.Start();
                });
            }));
            t.IsBackground = true;
            t.Start();
        }

        private void Log(string s)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + s + "\r\n";
            txtLog.AppendText(line);
            if (txtLog.TextLength > 24000) txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 14000);
        }

        private void SetStatus(string head, Color c, string detail)
        {
            lblStatus.Text = head;
            lblStatus.ForeColor = c;
            lblDetail.Text = detail;
        }

        private void SetCardAlert(bool alert)
        {
            Color c = alert ? Color.FromArgb(70, 38, 38) : CARD;
            card.BackColor = c; lblStatus.BackColor = c; lblDetail.BackColor = c;
        }

        private void RefreshState()
        {
            if (busy) return;
            busy = true;
            try
            {
                List<DeviceInfo> list = Tool.AllDevices();
                DeviceInfo d = Tool.Pick(list);
                current = d;
                UpdateRescueButtons(d);

                string st = d == null ? "" : d.State;
                if (st != lastState)
                {
                    if (st.Length > 0 && st != "offline") Log(L.T("Durum: ", "State: ") + Report.StateName(st) + "  (" + d.Serial + ")");
                    if (st == "recovery" || st == "bootloader" || st == "sideload")
                    {
                        // Ekrani olmayan telefon icin dikkat cek
                        try { this.WindowState = FormWindowState.Normal; this.Activate(); } catch { }
                        System.Media.SystemSounds.Exclamation.Play();
                    }
                    lastState = st;
                }
                SetCardAlert(st == "recovery" || st == "bootloader" || st == "sideload" || (d == null && MissingLong()));

                if ((d == null || d.State != "device") && savedIp.Length > 0)
                    TryReconnectInBackground();

                if (d == null)
                {
                    if (missingSince == DateTime.MinValue) missingSince = DateTime.Now;
                    if (MissingLong() && savedIp.Length > 0)
                        SetStatus(L.T("●  Telefon bulunamadı", "●  Phone not found"), WARN,
                            L.T("Wi-Fi'de (", "No answer on Wi-Fi (") + savedIp + L.T(") yanıt yok: kapalı, şarjı bitmiş ya da ağdan düşmüş olabilir.\r\n", "): it may be off, out of battery or off the network.\r\n") +
                            L.T("USB kablosunu tak; takınca kendiliğinden devam eder. \"Ne oldu?\" ile bak.", "Plug in the USB cable; it continues on its own. Check \"What happened?\"."));
                    else
                        SetStatus(L.T("●  Telefon bağlı değil", "●  Phone not connected"), MUTED,
                            savedIp.Length > 0
                                ? L.T("Kablosuz aranıyor: ", "Searching wirelessly: ") + savedIp + L.T(":5555  (ya da USB kablosunu tak)", ":5555  (or plug in the USB cable)")
                                : L.T("USB kablosunu tak ya da \"Kablosuz bağlan\" ile IP gir.", "Plug in the USB cable or enter an IP with \"Connect wirelessly\"."));
                    lastAuto = "";
                    unauthorizedLogged = false;
                    UpdateButton();
                    return;
                }
                missingSince = DateTime.MinValue;
                if (d.State != "offline") { offlineSince = DateTime.MinValue; offlineLogged = false; }

                if (d.State == "unauthorized")
                {
                    SetStatus(L.T("●  Anahtar uyuşmuyor", "●  Key mismatch"), WARN,
                        L.T("Telefondaki izin listesinde bu bilgisayarın anahtarı yok.\r\n", "This PC's key is not in the phone's allowed list.\r\n") +
                        L.T("İz: ", "Fingerprint: ") + AdbGuard.Fingerprint + L.T("   •   README > Anahtar onarımı", "   •   README > Key repair"));
                    if (!unauthorizedLogged)
                    {
                        unauthorizedLogged = true;
                        Log(L.T("ANAHTAR UYUSMUYOR: cihaz adb baglantisini reddediyor.", "KEY MISMATCH: the device rejects the adb connection."));
                        Log(L.T("  Bu PC'nin anahtari: ", "  This PC's key: ") + AdbGuard.Fingerprint +
                            " (" + (AdbGuard.KeyDate == DateTime.MinValue ? "-" : AdbGuard.KeyDate.ToString("dd.MM.yyyy")) + ")");
                        Log(L.T("  Telefondaki /data/misc/adb/adb_keys icinde bu anahtar yok.", "  This key is not in /data/misc/adb/adb_keys on the phone."));
                        Log(L.T("  Cozum: README > 'Anahtar onarimi' (recovery'den tek seferlik).", "  Fix: README > 'Key repair' (one time, from recovery)."));
                    }
                    lastAuto = "";
                    UpdateButton();
                    return;
                }

                unauthorizedLogged = false;

                if (d.State == "device")
                {
                    string name = string.IsNullOrEmpty(d.Model) ? d.Serial : d.Model;
                    SetStatus(L.T("●  Bağlı — ", "●  Connected — ") + name, OK,
                        d.Serial + "   •   " + (Tool.IsWireless(d.Serial) ? L.T("kablosuz", "wireless") : "USB") + L.T("   •   hazır", "   •   ready"));
                    if (!Tool.IsWireless(d.Serial) && savedIp.Length > 0 && ipCheckedFor != d.Serial)
                    {
                        // Modem telefona yeni IP verdiyse kayitli kablosuz adresi tazele
                        ipCheckedFor = d.Serial;
                        string a = Tool.Run(Tool.AdbPath, "-s " + d.Serial + " shell ip -4 addr show wlan0", 6000);
                        Match mi = Regex.Match(a, @"inet (\d+\.\d+\.\d+\.\d+)/");
                        if (mi.Success && mi.Groups[1].Value != savedIp)
                        {
                            Log(L.T("Telefonun Wi-Fi IP'si değişmiş: ", "Phone's Wi-Fi IP changed: ") + savedIp + " -> " + mi.Groups[1].Value + L.T(" (kaydedildi).", " (saved)."));
                            savedIp = mi.Groups[1].Value;
                            Tool.SaveIp(savedIp);
                        }
                    }
                    if (chkAuto.Checked && d.Serial != lastAuto && !IsScrcpyRunning())
                    {
                        lastAuto = d.Serial;
                        StartMirror(false, true);
                    }
                }
                else if (d.State == "recovery")
                {
                    lastAuto = "";
                    SetStatus(L.T("●  Telefon recovery'de", "●  Phone is in recovery"), ERR,
                        L.T("Android kapalı, ekran aktarılamaz. Wipe / Format'a dokunma.\r\n", "Android is off, the screen cannot be mirrored. Do not touch Wipe / Format.\r\n") +
                        L.T("Çıkmak için: \"Android'i başlat\". Bakmak için: \"Recovery ekranını gör\".", "To leave: \"Start Android\". To look: \"View recovery screen\"."));
                }
                else if (d.State == "bootloader")
                {
                    lastAuto = "";
                    SetStatus(L.T("●  Telefon bootloader'da (fastboot)", "●  Phone is in bootloader (fastboot)"), ERR,
                        L.T("Android ve recovery kapalı. \"Android'i başlat\" ile normal aç.", "Android and recovery are off. Use \"Start Android\" to boot normally."));
                }
                else if (d.State == "sideload")
                {
                    lastAuto = "";
                    SetStatus(L.T("●  Telefon sideload modunda", "●  Phone is in sideload mode"), ERR,
                        L.T("Recovery güncelleme bekliyor. \"Android'i başlat\" ile normal aç.", "Recovery is waiting for an update. Use \"Start Android\" to boot normally."));
                }
                else if (d.State == "offline")
                {
                    if (offlineSince == DateTime.MinValue) offlineSince = DateTime.Now;
                    if ((DateTime.Now - offlineSince).TotalSeconds >= 90)
                    {
                        SetCardAlert(true);
                        SetStatus(L.T("●  Telefon yanıt vermiyor", "●  Phone not responding"), ERR,
                            L.T("USB'de görünüyor ama adb cevap vermiyor. Kabloyu çıkarıp tak;\r\n", "Visible on USB but adb does not answer. Unplug and replug the cable;\r\n") +
                            L.T("düzelmezse güç tuşuna 15 sn basılı tut (zorla yeniden başlatır).", "if that fails, hold power for 15 s (forces a reboot)."));
                        if (!offlineLogged)
                        {
                            offlineLogged = true;
                            Log(L.T("Telefon 90 sn'dir 'offline'. Kabloyu cikar-tak; olmazsa guc tusuna 15 sn bas.", "Phone has been 'offline' for 90 s. Replug the cable; if that fails, hold power for 15 s."));
                            System.Media.SystemSounds.Exclamation.Play();
                        }
                    }
                    else
                        SetStatus(L.T("●  Bağlantı kuruluyor...", "●  Connecting..."), WARN, d.Serial + "   •   " + d.State);
                }
                else
                {
                    SetStatus("●  " + d.State, WARN, d.Serial);
                }
                UpdateButton();
            }
            finally
            {
                busy = false;
            }
        }

        private bool MissingLong()
        {
            return missingSince != DateTime.MinValue && (DateTime.Now - missingSince).TotalSeconds >= 30;
        }

        // Kayitli IP'ye arka planda yeniden baglan (en sik 8 sn'de bir; arayuz donmasin)
        private void TryReconnectInBackground()
        {
            if (connecting) return;
            if ((DateTime.Now - lastConnectTry).TotalSeconds < 8) return;
            connecting = true;
            lastConnectTry = DateTime.Now;
            string ip = savedIp;
            Thread t = new Thread(new ThreadStart(delegate
            {
                string o;
                bool ok = false;
                try { ok = Tool.Connect(ip, out o); } catch { }
                connecting = false;
                if (ok)
                {
                    try
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            Log(L.T("Kablosuz bağlandı: ", "Connected wirelessly: ") + ip + ":5555");
                            RefreshState();
                        });
                    }
                    catch { }
                }
            }));
            t.IsBackground = true;
            t.Start();
        }

        private bool IsScrcpyRunning()
        {
            try { return scrcpyProc != null && !scrcpyProc.HasExited; }
            catch { return false; }
        }

        private void UpdateButton()
        {
            bool running = IsScrcpyRunning();
            btnOpen.Text = running ? L.T("■   Durdur", "■   Stop") : L.T("▶   Ekranı Aç", "▶   Open Screen");
            btnOpen.BackColor = running ? ERR : ACCENT;
        }

        private void OnMainButton(object sender, EventArgs e)
        {
            if (IsScrcpyRunning())
            {
                try { scrcpyProc.Kill(); } catch { }
                Log(L.T("Durduruldu.", "Stopped."));
                UpdateButton();
                return;
            }
            StartMirror(false, false);
        }

        private int SelectedMaxSize()
        {
            if (cmbQuality.SelectedIndex == 0) return 800;
            if (cmbQuality.SelectedIndex == 2) return 1600;
            return 1024;
        }

        private void StartMirror(bool noAudio, bool auto)
        {
            DeviceInfo d = Tool.Pick(Tool.Devices());
            if (d == null || d.State != "device")
            {
                Log(L.T("Cihaz hazır değil, ekran açılamadı.", "Device not ready, screen not opened."));
                return;
            }

            string args = "-s " + d.Serial;
            args += " --max-size=" + SelectedMaxSize();
            args += " --window-title=\"Telefon Ekranı\"";
            args += " --stay-awake";
            if (noAudio) args += " --no-audio";

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Tool.ScrcpyPath, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Path.GetDirectoryName(Tool.ScrcpyPath);
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                Tool.ApplyEnv(psi);
                // scrcpy "adb"yi PATH'ten cagirir; kendi adb'miz onde olsun
                try
                {
                    string toolsDir = Path.GetDirectoryName(Tool.ScrcpyPath);
                    string oldPath = Environment.GetEnvironmentVariable("PATH");
                    psi.EnvironmentVariables["PATH"] = toolsDir + ";" + oldPath;
                }
                catch { }

                scrcpyProc = new Process();
                scrcpyProc.StartInfo = psi;
                scrcpyProc.EnableRaisingEvents = true;
                scrcpyProc.OutputDataReceived += new DataReceivedEventHandler(OnScrcpyOut);
                scrcpyProc.ErrorDataReceived += new DataReceivedEventHandler(OnScrcpyErr);
                scrcpyProc.Exited += new EventHandler(OnScrcpyExit);
                scrcpyProc.Start();
                scrcpyProc.BeginOutputReadLine();
                scrcpyProc.BeginErrorReadLine();

                scrcpyStart = DateTime.Now;
                triedNoAudio = noAudio;
                Log(auto ? L.T("Otomatik açılıyor...", "Opening automatically...") : L.T("Ekran açılıyor...", "Opening screen..."));
            }
            catch (Exception ex)
            {
                Log(L.T("scrcpy başlatılamadı: ", "scrcpy failed to start: ") + ex.Message);
            }
            UpdateButton();
        }

        private void OnScrcpyOut(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null) Log(e.Data);
        }

        private void OnScrcpyErr(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null) Log(e.Data);
        }

        private void OnScrcpyExit(object sender, EventArgs e)
        {
            bool quick = (DateTime.Now - scrcpyStart).TotalSeconds < 6;
            int code = 0;
            try { code = scrcpyProc.ExitCode; } catch { }

            this.BeginInvoke((MethodInvoker)delegate
            {
                UpdateButton();
                if (quick && code != 0 && !triedNoAudio)
                {
                    Log(L.T("Ses kanalı açılamadı, sessiz modda tekrar deneniyor...", "Audio failed, retrying without audio..."));
                    StartMirror(true, false);
                }
                else
                {
                    Log(L.T("scrcpy kapandı (kod ", "scrcpy closed (code ") + code + ").");
                }
            });
        }

        private void OnWireless(object sender, LinkLabelLinkClickedEventArgs e)
        {
            DeviceInfo d = Tool.Pick(Tool.Devices());
            string o;

            // Kablo yok (ya da sadece kablosuz bagli): IP sor ve dogrudan baglan
            if (d == null || d.State != "device" || Tool.IsWireless(d.Serial))
            {
                string ip = AskIp(savedIp);
                if (ip == null) return;
                Log(L.T("Kablosuz bağlanılıyor: ", "Connecting wirelessly: ") + ip + ":5555 ...");
                if (Tool.Connect(ip, out o))
                {
                    savedIp = ip;
                    Tool.SaveIp(ip);
                    Log(L.T("Bağlandı. Bu adres hatırlanacak.", "Connected. This address will be remembered."));
                    RefreshState();
                }
                else
                {
                    Log(L.T("Bağlanılamadı: ", "Could not connect: ") + o);
                    Log(L.T("Telefon 5555'te dinlemiyor olabilir. Bir kez USB ile bağlayıp tekrar dene.", "The phone may not be listening on 5555. Connect once over USB and try again."));
                }
                return;
            }

            // USB ile bagli: IP'yi bul; telefon zaten 5555'te dinlemiyorsa tcpip ac
            Log(L.T("Kablosuz mod hazırlanıyor...", "Preparing wireless mode..."));
            string route = Tool.Run(Tool.AdbPath, "-s " + d.Serial + " shell ip route", 8000);
            Match m = Regex.Match(route, @"src (\d+\.\d+\.\d+\.\d+)");
            if (!m.Success)
            {
                Log(L.T("IP bulunamadı. Telefonun Wi-Fi'ye bağlı olduğundan emin ol.", "No IP found. Make sure the phone is on Wi-Fi."));
                return;
            }
            string usbIp = m.Groups[1].Value;
            string port = Tool.Run(Tool.AdbPath, "-s " + d.Serial + " shell getprop service.adb.tcp.port", 6000).Trim();
            if (port == "5555")
            {
                Log(L.T("Telefon zaten kablosuz dinliyor (5555).", "Phone is already listening wirelessly (5555)."));
            }
            else
            {
                Tool.Run(Tool.AdbPath, "-s " + d.Serial + " tcpip 5555", 10000);
                Thread.Sleep(1500);
            }
            if (Tool.Connect(usbIp, out o))
            {
                savedIp = usbIp;
                Tool.SaveIp(usbIp);
                Log(L.T("Kablosuz bağlandı: ", "Connected wirelessly: ") + usbIp + L.T(":5555. Artık kabloyu çıkarabilirsin.", ":5555. You can unplug the cable now."));
            }
            else
            {
                Log(L.T("Bağlanılamadı: ", "Could not connect: ") + o);
            }
        }

        // Basit IP sorma penceresi
        private string AskIp(string def)
        {
            using (Form f = new Form())
            {
                f.Text = L.T("Kablosuz bağlan", "Connect wirelessly");
                f.ClientSize = new Size(320, 120);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MaximizeBox = false; f.MinimizeBox = false;
                f.BackColor = BG; f.ForeColor = TXT; f.Font = this.Font;

                Label l = new Label();
                l.Text = L.T("Telefonun IP adresi (port 5555):", "Phone IP address (port 5555):");
                l.Location = new Point(12, 12); l.Size = new Size(296, 20);
                f.Controls.Add(l);

                TextBox tb = new TextBox();
                tb.Text = def;
                tb.Location = new Point(12, 36); tb.Size = new Size(296, 24);
                tb.BackColor = CARD; tb.ForeColor = TXT;
                f.Controls.Add(tb);

                Button ok = new Button();
                ok.Text = L.T("Bağlan", "Connect");
                ok.DialogResult = DialogResult.OK;
                ok.Location = new Point(208, 76); ok.Size = new Size(100, 30);
                ok.FlatStyle = FlatStyle.Flat; ok.BackColor = ACCENT; ok.ForeColor = Color.White;
                f.Controls.Add(ok);
                f.AcceptButton = ok;

                while (true)
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return null;
                    string ip = tb.Text.Trim();
                    int c = ip.IndexOf(':');
                    if (c > 0) ip = ip.Substring(0, c);
                    if (Tool.IsIp(ip)) return ip;
                    MessageBox.Show(this, L.T("Geçerli bir IP yaz (ör. 192.168.1.11).", "Enter a valid IP (e.g. 192.168.1.11)."), L.T("Kablosuz bağlan", "Connect wirelessly"));
                }
            }
        }

        private void OnDiagnostics(object sender, LinkLabelLinkClickedEventArgs e)
        {
            Log("--- TANILAMA ---");
            Log("adb yolu      : " + Tool.AdbPath);
            Log(L.T("adb sürümü    : ", "adb version  : ") + AdbGuard.ClientVersion);
            Log(L.T("paket içi adb : ", "bundled adb  : ") + (Tool.AdbBundled ? L.T("evet", "yes") : L.T("HAYIR", "NO")));
            Log(L.T("scrcpy yolu   : ", "scrcpy path  : ") + Tool.ScrcpyPath);
            Log(L.T("PC anahtarı   : ", "PC key       : ") + AdbGuard.Fingerprint +
                "  (" + (AdbGuard.KeyDate == DateTime.MinValue ? "-" : AdbGuard.KeyDate.ToString("dd.MM.yyyy HH:mm")) + ")");
            if (AdbGuard.OtherAdb.Count == 0)
                Log(L.T("başka adb     : yok", "other adb    : none"));
            else
                Log(L.T("başka adb     : ", "other adb    : ") + string.Join(" ; ", AdbGuard.OtherAdb.ToArray()));
            Log(L.T("sürüm çakışması: ", "version clash: ") + (AdbGuard.VersionClashFixed ? L.T("bulundu ve düzeltildi", "found and fixed") : L.T("yok", "none")));

            List<DeviceInfo> ds = Tool.Devices();
            for (int i = 0; i < ds.Count; i++)
                Log(L.T("cihaz         : ", "device       : ") + ds[i].Serial + "  " + ds[i].State + "  " + ds[i].Model);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            tmr.Stop();
            base.OnFormClosing(e);
        }

        private static string OtherInstance()
        {
            try
            {
                Process me = Process.GetCurrentProcess();
                foreach (Process p in Process.GetProcessesByName(me.ProcessName))
                {
                    if (p.Id == me.Id) continue;
                    string path = "";
                    try { path = p.MainModule.FileName; } catch { }
                    return path.Length > 0 ? path : (L.T("süreç ", "process ") + p.Id);
                }
            }
            catch { }
            return null;
        }

        [STAThread]
        private static void Main(string[] args)
        {
            // Iki kopya ayni anda calisirsa ikisi de acilista adb sunucusunu kapatir;
            // USB baglantisi "offline"da takili kalir. Ikinci kopya hic baslamaz.
            string other = OtherInstance();
            if (other != null)
            {
                if (args.Length == 0)
                    MessageBox.Show(L.T("Telefon Ekranı zaten açık:\r\n", "Telefon Ekrani is already running:\r\n") + other + "\r\n\r\n" +
                        L.T("İki kopya aynı anda çalışırsa adb bağlantısı bozulur (telefon \"offline\" görünür).\r\n", "Two copies at once break the adb connection (the phone shows \"offline\").\r\n") +
                        L.T("Açık olanı kullan ya da önce onu kapat.", "Use the open one or close it first."),
                        "Telefon Ekranı", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (args.Length > 0 && args[0] == "--selftest")
            {
                SelfTest();
                return;
            }
            // Yalniz recovery ekrani penceresi
            if (args.Length > 0 && args[0] == "--recovery-gor")
            {
                Tool.Locate();
                DeviceInfo rd = Tool.Pick(Tool.AllDevices());
                Application.EnableVisualStyles();
                Application.Run(new RecoveryViewer(rd != null ? rd.Serial : ""));
                return;
            }
            // Test: "--rapor" raporu, "--recovery-ekran" recovery ekranini dosyaya yazar.
            if (args.Length > 0 && (args[0] == "--rapor" || args[0] == "--recovery-ekran"))
            {
                Tool.Locate();
                AdbGuard.EnsureSingle(Tool.AdbPath);
                DeviceInfo d = null;
                for (int i = 0; i < 6 && d == null; i++)
                {
                    d = Tool.Pick(Tool.AllDevices());
                    if (d == null) Thread.Sleep(1000);
                }
                string outDir = AppDomain.CurrentDomain.BaseDirectory;
                if (args[0] == "--rapor")
                {
                    File.WriteAllText(Path.Combine(outDir, "rapor.txt"), Report.Build(d), Encoding.UTF8);
                }
                else
                {
                    string err = "cihaz recovery'de degil";
                    Bitmap bmp = (d != null && d.State == "recovery") ? RecoveryScreen.Capture(d.Serial, out err) : null;
                    if (bmp != null) bmp.Save(Path.Combine(outDir, "recovery.png"), System.Drawing.Imaging.ImageFormat.Png);
                    else File.WriteAllText(Path.Combine(outDir, "recovery-hata.txt"), err ?? "", Encoding.UTF8);
                }
                return;
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        private static void SelfTest()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt");
            StringBuilder sb = new StringBuilder();
            try
            {
                try { File.WriteAllText(path, "START " + DateTime.Now.ToString("HH:mm:ss") + "\r\n"); }
                catch { }
                Step(path, "locate");
                Tool.Locate();

                sb.AppendLine("adb=" + Tool.AdbPath);
                sb.AppendLine("adbBundled=" + Tool.AdbBundled);
                sb.AppendLine("scrcpy=" + Tool.ScrcpyPath);

                Step(path, "guard");
                AdbGuard.EnsureSingle(Tool.AdbPath);

                sb.AppendLine("adbVersion=" + AdbGuard.ClientVersion);
                sb.AppendLine("keyExists=" + AdbGuard.KeyExists);
                sb.AppendLine("keyDate=" + AdbGuard.KeyDate.ToString("o"));
                sb.AppendLine("keyFingerprint=" + AdbGuard.Fingerprint);
                sb.AppendLine("otherAdb=" + string.Join(" ; ", AdbGuard.OtherAdb.ToArray()));
                sb.AppendLine("clashFixed=" + AdbGuard.VersionClashFixed);
                sb.AppendLine("--- notes ---");
                for (int i = 0; i < AdbGuard.Notes.Count; i++) sb.AppendLine(AdbGuard.Notes[i]);

                string ip = Tool.LoadIp();
                sb.AppendLine("savedIp=" + (ip.Length > 0 ? ip : "(yok)"));
                if (ip.Length > 0)
                {
                    Step(path, "connect");
                    string co;
                    bool cok = Tool.Connect(ip, out co);
                    sb.AppendLine("connect=" + cok + " | " + co.Replace("\r", " ").Replace("\n", " "));
                }

                Step(path, "devices");
                sb.AppendLine("--- raw ---");
                sb.AppendLine(Tool.Run(Tool.AdbPath, "devices -l", 6000).Replace("\r", " ").Replace("\n", " | "));
                sb.AppendLine("--- devices ---");
                List<DeviceInfo> ds = Tool.Devices();
                for (int i = 0; i < ds.Count; i++)
                    sb.AppendLine(ds[i].Serial + " | " + ds[i].State + " | " + ds[i].Model);
                DeviceInfo p = Tool.Pick(ds);
                sb.AppendLine("--- pick ---");
                sb.AppendLine(p == null ? "(yok)" : (p.Serial + " | " + p.State + " | " + p.Model));
            }
            catch (Exception ex)
            {
                sb.AppendLine("EXCEPTION: " + ex.ToString());
            }
            try { File.WriteAllText(path, sb.ToString(), Encoding.UTF8); } catch { }
        }

        private static void Step(string path, string name)
        {
            try { File.AppendAllText(path, "STEP " + name + " " + DateTime.Now.ToString("HH:mm:ss") + "\r\n"); }
            catch { }
        }
    }

    // ---------------------------------------------------------------- recovery ekrani penceresi
    public class RecoveryViewer : Form
    {
        private readonly string serial;
        private PictureBox pic;
        private Label lbl;
        private System.Windows.Forms.Timer tmr;
        private volatile bool working;

        public RecoveryViewer(string serial)
        {
            this.serial = serial;
            RecoveryScreen.Reset();
            this.Text = L.T("Recovery ekranı", "Recovery screen");
            this.ClientSize = new Size(380, 860);
            this.BackColor = Color.FromArgb(23, 24, 28);
            this.ForeColor = Color.FromArgb(240, 242, 245);
            this.Font = new Font("Segoe UI", 9f);
            this.StartPosition = FormStartPosition.CenterParent;

            lbl = new Label();
            lbl.Dock = DockStyle.Top;
            lbl.Height = 40;
            lbl.Padding = new Padding(8, 4, 8, 4);
            lbl.ForeColor = Color.FromArgb(150, 157, 168);
            lbl.Text = L.T("Görüntü alınıyor... (yalnız izleme; dokunma çalışmaz)", "Capturing... (view only; touch does not work)");
            this.Controls.Add(lbl);

            pic = new PictureBox();
            pic.Dock = DockStyle.Fill;
            pic.SizeMode = PictureBoxSizeMode.Zoom;
            pic.BackColor = Color.Black;
            this.Controls.Add(pic);
            pic.BringToFront();

            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 3000;
            tmr.Tick += new EventHandler(delegate { Grab(); });
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Grab();
            tmr.Start();
        }

        private void Grab()
        {
            if (working) return;
            working = true;
            Thread t = new Thread(new ThreadStart(delegate
            {
                string err;
                Bitmap b = null;
                string st = Tool.Run(Tool.AdbPath, "-s " + serial + " get-state", 5000).Trim();
                if (st != "recovery")
                {
                    working = false;
                    try
                    {
                        this.BeginInvoke((MethodInvoker)delegate
                        {
                            tmr.Stop();
                            lbl.Text = L.T("Telefon artık recovery'de değil", "Phone has left recovery") + (st == "device" ? L.T(" (Android açıldı).", " (Android started).") : ".") + L.T(" Bu pencereyi kapatabilirsin.", " You can close this window.");
                        });
                    }
                    catch { }
                    return;
                }
                try { b = RecoveryScreen.Capture(serial, out err); } catch (Exception ex) { err = ex.Message; }
                working = false;
                try
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        if (b != null)
                        {
                            Image old = pic.Image;
                            pic.Image = b;
                            if (old != null) old.Dispose();
                            lbl.Text = L.T("Son görüntü: ", "Last image: ") + DateTime.Now.ToString("HH:mm:ss") + L.T("  (3 sn'de bir yenilenir; yalnız izleme)", "  (refreshes every 3 s; view only)");
                        }
                        else lbl.Text = L.T("Görüntü alınamadı: ", "Capture failed: ") + err;
                    });
                }
                catch { if (b != null) b.Dispose(); }
            }));
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            tmr.Stop();
            base.OnFormClosing(e);
        }
    }
}
