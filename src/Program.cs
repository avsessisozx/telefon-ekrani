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
    // ---------------------------------------------------------------- cihaz
    internal class DeviceInfo
    {
        public string Serial = "";
        public string State = "";
        public string Model = "";
    }

    // ---------------------------------------------------------------- araclar
    internal static class Tool
    {
        public static string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static string AdbPath = "adb";
        public static string ScrcpyPath = "scrcpy";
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

        public static DeviceInfo Pick(List<DeviceInfo> list)
        {
            DeviceInfo first = null;
            for (int i = 0; i < list.Count; i++)
            {
                DeviceInfo d = list[i];
                if (d.Serial.StartsWith("emulator-")) continue;
                if (d.State == "device") return d;
                if (first == null) first = d;
            }
            return first;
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
                    if (!KeyExists) return "(anahtar yok)";
                    string text = File.ReadAllText(KeyPubPath).Trim();
                    string[] parts = text.Split(' ');
                    if (parts.Length < 1) return "(okunamadi)";
                    byte[] raw = Convert.FromBase64String(parts[0]);
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] h = sha.ComputeHash(raw);
                        StringBuilder sb = new StringBuilder();
                        for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("X2"));
                        return sb.ToString();
                    }
                }
                catch { return "(okunamadi)"; }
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
                Notes.Add(killed + " adet calisan adb sunucusu kapatildi.");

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
                Notes.Add("PATH'te " + pathCopies + " adet baska adb.exe var (kullanilmiyor).");

            // 3) Kendi sunucumuzu sifirla ve baslat
            Tool.Run(adbPath, "kill-server", 8000);
            Thread.Sleep(700);
            string startOut = Tool.Run(adbPath, "start-server", 15000);
            if (startOut.IndexOf("doesn't match", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                VersionClashFixed = true;
                Notes.Add("Surum cakismasi bulundu, sunucu bu surumle yeniden baslatildi.");
            }

            bool serverOk = false;
            for (int i = 0; i < 6; i++)
            {
                string chk = Tool.Run(adbPath, "devices", 6000);
                if (chk.IndexOf("List of devices attached") >= 0) { serverOk = true; break; }
                Thread.Sleep(600);
            }
            if (!serverOk)
                Notes.Add("UYARI: adb sunucusu baslatilamadi (port mesgul olabilir).");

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
                Notes.Add("PC anahtari yok, olusturuluyor...");
                try
                {
                    string dir = Path.GetDirectoryName(KeyPubPath);
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    Tool.Run(adbPath, "keygen \"" + Path.Combine(dir, "adbkey") + "\"", 8000);
                }
                catch { }
                if (!KeyExists) Tool.Run(adbPath, "devices", 8000);
                Notes.Add(KeyExists ? "Anahtar olusturuldu." : "DIKKAT: anahtar olusturulamadi!");
            }

            Notes.Add("adb: " + Path.GetFileName(adbPath) + "  surum " + ClientVersion);
            Notes.Add("PC anahtari: " + Fingerprint + "  (" +
                      (KeyDate == DateTime.MinValue ? "-" : KeyDate.ToString("dd.MM.yyyy")) + ")");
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

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        public MainForm()
        {
            BuildUi();
            Tool.Locate();
        }

        private void BuildUi()
        {
            this.Text = "Telefon Ekranı  v1.1.0";
            this.ClientSize = new Size(424, 420);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = BG;
            this.Font = new Font("Segoe UI", 9f);

            Panel card = new Panel();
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
            lblStatus.Text = "●  Hazırlanıyor...";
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
            btnOpen.Text = "▶   Ekranı Aç";
            btnOpen.Cursor = Cursors.Hand;
            btnOpen.Click += new EventHandler(OnMainButton);
            this.Controls.Add(btnOpen);

            Label lblQ = new Label();
            lblQ.Text = "Kalite";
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
            cmbQuality.Items.Add("Hızlı (800)");
            cmbQuality.Items.Add("Dengeli (1024)");
            cmbQuality.Items.Add("Yüksek (1600)");
            cmbQuality.SelectedIndex = 1;
            this.Controls.Add(cmbQuality);

            chkAuto = new CheckBox();
            chkAuto.Text = "Bağlanınca otomatik aç";
            chkAuto.Location = new Point(210, 199);
            chkAuto.Size = new Size(198, 24);
            chkAuto.ForeColor = TXT;
            chkAuto.BackColor = BG;
            chkAuto.Checked = true;
            this.Controls.Add(chkAuto);

            lnkRefresh = new LinkLabel();
            lnkRefresh.Text = "Yenile";
            lnkRefresh.Location = new Point(16, 232);
            lnkRefresh.Size = new Size(60, 20);
            lnkRefresh.LinkColor = ACCENT;
            lnkRefresh.ActiveLinkColor = Color.White;
            lnkRefresh.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkRefresh.LinkClicked += new LinkLabelLinkClickedEventHandler(delegate { RefreshState(); });
            this.Controls.Add(lnkRefresh);

            lnkWireless = new LinkLabel();
            lnkWireless.Text = "Kablosuz bağlan";
            lnkWireless.Location = new Point(76, 232);
            lnkWireless.Size = new Size(120, 20);
            lnkWireless.LinkColor = ACCENT;
            lnkWireless.ActiveLinkColor = Color.White;
            lnkWireless.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkWireless.LinkClicked += new LinkLabelLinkClickedEventHandler(OnWireless);
            this.Controls.Add(lnkWireless);

            lnkDiag = new LinkLabel();
            lnkDiag.Text = "Tanılama";
            lnkDiag.Location = new Point(200, 232);
            lnkDiag.Size = new Size(80, 20);
            lnkDiag.LinkColor = ACCENT;
            lnkDiag.ActiveLinkColor = Color.White;
            lnkDiag.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkDiag.LinkClicked += new LinkLabelLinkClickedEventHandler(OnDiagnostics);
            this.Controls.Add(lnkDiag);

            txtLog = new TextBox();
            txtLog.Location = new Point(16, 260);
            txtLog.Size = new Size(392, 144);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(16, 17, 20);
            txtLog.ForeColor = MUTED;
            txtLog.BorderStyle = BorderStyle.FixedSingle;
            txtLog.Font = new Font("Consolas", 8f);
            this.Controls.Add(txtLog);

            tmr = new System.Windows.Forms.Timer();
            tmr.Interval = 2500;
            tmr.Tick += new EventHandler(delegate { RefreshState(); });
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Log("Telefon Ekranı v1.1.0");
            Log("adb    : " + Tool.AdbPath);
            Log("scrcpy : " + Tool.ScrcpyPath);
            if (!Tool.AdbBundled)
                Log("UYARI: tools\\adb.exe yok, PATH'teki adb kullanılıyor (sürüm çakışması olabilir).");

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
                        Log(connOk ? "Kablosuz bağlandı: " + savedIp + ":5555"
                                   : "Kablosuz bağlanılamadı (" + savedIp + "): " + connOut);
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

        private void RefreshState()
        {
            if (busy) return;
            busy = true;
            try
            {
                List<DeviceInfo> list = Tool.Devices();
                DeviceInfo d = Tool.Pick(list);

                if ((d == null || d.State != "device") && savedIp.Length > 0)
                    TryReconnectInBackground();

                if (d == null)
                {
                    SetStatus("●  Telefon bağlı değil", MUTED,
                        savedIp.Length > 0
                            ? "Kablosuz aranıyor: " + savedIp + ":5555  (ya da USB kablosunu tak)"
                            : "USB kablosunu tak ya da \"Kablosuz bağlan\" ile IP gir.");
                    lastAuto = "";
                    unauthorizedLogged = false;
                    UpdateButton();
                    return;
                }

                if (d.State == "unauthorized")
                {
                    SetStatus("●  Anahtar uyuşmuyor", WARN,
                        "Telefondaki izin listesinde bu bilgisayarın anahtarı yok.\r\n" +
                        "İz: " + AdbGuard.Fingerprint + "   •   README > Anahtar onarımı");
                    if (!unauthorizedLogged)
                    {
                        unauthorizedLogged = true;
                        Log("ANAHTAR UYUSMUYOR: cihaz adb baglantisini reddediyor.");
                        Log("  Bu PC'nin anahtari: " + AdbGuard.Fingerprint +
                            " (" + (AdbGuard.KeyDate == DateTime.MinValue ? "-" : AdbGuard.KeyDate.ToString("dd.MM.yyyy")) + ")");
                        Log("  Telefondaki /data/misc/adb/adb_keys icinde bu anahtar yok.");
                        Log("  Cozum: README > 'Anahtar onarimi' (recovery'den tek seferlik).");
                    }
                    lastAuto = "";
                    UpdateButton();
                    return;
                }

                unauthorizedLogged = false;

                if (d.State == "device")
                {
                    string name = string.IsNullOrEmpty(d.Model) ? d.Serial : d.Model;
                    SetStatus("●  Bağlı — " + name, OK,
                        d.Serial + "   •   " + (Tool.IsWireless(d.Serial) ? "kablosuz" : "USB") + "   •   hazır");
                    if (chkAuto.Checked && d.Serial != lastAuto && !IsScrcpyRunning())
                    {
                        lastAuto = d.Serial;
                        StartMirror(false, true);
                    }
                }
                else if (d.State == "offline")
                {
                    SetStatus("●  Bağlantı kuruluyor...", WARN, d.Serial + "   •   " + d.State);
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
                            Log("Kablosuz bağlandı: " + ip + ":5555");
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
            btnOpen.Text = running ? "■   Durdur" : "▶   Ekranı Aç";
            btnOpen.BackColor = running ? ERR : ACCENT;
        }

        private void OnMainButton(object sender, EventArgs e)
        {
            if (IsScrcpyRunning())
            {
                try { scrcpyProc.Kill(); } catch { }
                Log("Durduruldu.");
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
                Log("Cihaz hazır değil, ekran açılamadı.");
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
                Log(auto ? "Otomatik açılıyor..." : "Ekran açılıyor...");
            }
            catch (Exception ex)
            {
                Log("scrcpy başlatılamadı: " + ex.Message);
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
                    Log("Ses kanalı açılamadı, sessiz modda tekrar deneniyor...");
                    StartMirror(true, false);
                }
                else
                {
                    Log("scrcpy kapandı (kod " + code + ").");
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
                Log("Kablosuz bağlanılıyor: " + ip + ":5555 ...");
                if (Tool.Connect(ip, out o))
                {
                    savedIp = ip;
                    Tool.SaveIp(ip);
                    Log("Bağlandı. Bu adres hatırlanacak.");
                    RefreshState();
                }
                else
                {
                    Log("Bağlanılamadı: " + o);
                    Log("Telefon 5555'te dinlemiyor olabilir. Bir kez USB ile bağlayıp tekrar dene.");
                }
                return;
            }

            // USB ile bagli: IP'yi bul; telefon zaten 5555'te dinlemiyorsa tcpip ac
            Log("Kablosuz mod hazırlanıyor...");
            string route = Tool.Run(Tool.AdbPath, "-s " + d.Serial + " shell ip route", 8000);
            Match m = Regex.Match(route, @"src (\d+\.\d+\.\d+\.\d+)");
            if (!m.Success)
            {
                Log("IP bulunamadı. Telefonun Wi-Fi'ye bağlı olduğundan emin ol.");
                return;
            }
            string usbIp = m.Groups[1].Value;
            string port = Tool.Run(Tool.AdbPath, "-s " + d.Serial + " shell getprop service.adb.tcp.port", 6000).Trim();
            if (port == "5555")
            {
                Log("Telefon zaten kablosuz dinliyor (5555).");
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
                Log("Kablosuz bağlandı: " + usbIp + ":5555. Artık kabloyu çıkarabilirsin.");
            }
            else
            {
                Log("Bağlanılamadı: " + o);
            }
        }

        // Basit IP sorma penceresi
        private string AskIp(string def)
        {
            using (Form f = new Form())
            {
                f.Text = "Kablosuz bağlan";
                f.ClientSize = new Size(320, 120);
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MaximizeBox = false; f.MinimizeBox = false;
                f.BackColor = BG; f.ForeColor = TXT; f.Font = this.Font;

                Label l = new Label();
                l.Text = "Telefonun IP adresi (port 5555):";
                l.Location = new Point(12, 12); l.Size = new Size(296, 20);
                f.Controls.Add(l);

                TextBox tb = new TextBox();
                tb.Text = def;
                tb.Location = new Point(12, 36); tb.Size = new Size(296, 24);
                tb.BackColor = CARD; tb.ForeColor = TXT;
                f.Controls.Add(tb);

                Button ok = new Button();
                ok.Text = "Bağlan";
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
                    MessageBox.Show(this, "Geçerli bir IP yaz (ör. 192.168.1.11).", "Kablosuz bağlan");
                }
            }
        }

        private void OnDiagnostics(object sender, LinkLabelLinkClickedEventArgs e)
        {
            Log("--- TANILAMA ---");
            Log("adb yolu      : " + Tool.AdbPath);
            Log("adb sürümü    : " + AdbGuard.ClientVersion);
            Log("paket içi adb : " + (Tool.AdbBundled ? "evet" : "HAYIR"));
            Log("scrcpy yolu   : " + Tool.ScrcpyPath);
            Log("PC anahtarı   : " + AdbGuard.Fingerprint +
                "  (" + (AdbGuard.KeyDate == DateTime.MinValue ? "-" : AdbGuard.KeyDate.ToString("dd.MM.yyyy HH:mm")) + ")");
            if (AdbGuard.OtherAdb.Count == 0)
                Log("başka adb     : yok");
            else
                Log("başka adb     : " + string.Join(" ; ", AdbGuard.OtherAdb.ToArray()));
            Log("sürüm çakışması: " + (AdbGuard.VersionClashFixed ? "bulundu ve düzeltildi" : "yok"));

            List<DeviceInfo> ds = Tool.Devices();
            for (int i = 0; i < ds.Count; i++)
                Log("cihaz         : " + ds[i].Serial + "  " + ds[i].State + "  " + ds[i].Model);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            tmr.Stop();
            base.OnFormClosing(e);
        }

        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--selftest")
            {
                SelfTest();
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
}
