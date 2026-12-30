using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("智境桌面")]
[assembly: AssemblyDescription("智境桌面 (AgentDesk) — 独立后台分身桌面与托盘控制器")]
[assembly: AssemblyProduct("智境桌面")]
[assembly: AssemblyVersion("2.1.0.0")]

namespace DshVirtualDesktopApp
{
    internal sealed class AppSettings
    {
        public int Width = 1280;
        public int Height = 800;
        public int DpiScale = 100;
        public bool AutoResizeWithWindow = false;
        public bool CloseToTray = true;
        public bool MinimizeToTray = false;
        public bool DisableClipboardSync = false;
        public bool AlwaysOnTop = false;
        public bool StartInTray = false;
        public bool EnableHotkey = true;
        public bool ToolbarCollapsed = false;
        public int WindowX = int.MinValue;
        public int WindowY = int.MinValue;
        public int WindowW = 0;
        public int WindowH = 0;
        public string BrowserPath = "";
        public string MainDesktopBrowserPath = "";
        public string BrowserProfileDir = "";
        public bool AutoOpenBrowser = false;
    }

    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 0x5644; // "VD"
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_V = 0x56;

        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly Action onTriggered;
        private bool registered = false;

        public bool IsRegistered { get { return registered; } }

        public HotkeyWindow(Action callback)
        {
            onTriggered = callback;
            CreateParams cp = new CreateParams();
            cp.Caption = "DSHVirtualDesktopHotkeySink";
            CreateHandle(cp);
        }

        public bool SetEnabled(bool enable)
        {
            if (Handle == IntPtr.Zero) return false;
            if (enable)
            {
                if (registered) return true;
                registered = RegisterHotKey(Handle, HOTKEY_ID, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_V);
                return registered;
            }
            else
            {
                if (registered)
                {
                    try { UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
                    registered = false;
                }
                return true;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                if (onTriggered != null) onTriggered();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            SetEnabled(false);
            if (Handle != IntPtr.Zero) { try { DestroyHandle(); } catch { } }
        }
    }

    internal sealed class BrowserChoice
    {
        public string Name;
        public string Path;
        public BrowserChoice(string n, string p) { Name = n; Path = p; }
    }

    internal sealed class HostSnapshot
    {
        public bool Reachable = false;
        public string State = "starting";
        public int Connected = 0;
        public int SessionId = -1;
        public int Width = 1280;
        public int Height = 800;
        public int DpiScale = 100;
        public int ZoomPercent = 100;
        public bool WindowVisible = false;
        public bool Minimized = false;
        public int HiddenCount = 0;
        public string LastHideReason = "";
        public bool AutoResizeWithWindow = false;
        public bool CloseToTray = true;
        public bool MinimizeToTray = false;
        public bool DisableClipboardSync = false;
        public bool AlwaysOnTop = false;
        public bool Fullscreen = false;
        public bool ToolbarCollapsed = false;
        public int WindowX = int.MinValue;
        public int WindowY = int.MinValue;
        public int WindowW = 0;
        public int WindowH = 0;
        public string Message = "";
    }

    internal sealed class SplashForm : Form
    {
        private readonly Label lblStatus;
        public volatile bool Cancelled = false;

        public SplashForm(Icon appIcon)
        {
            Text = "智境桌面";
            Icon = appIcon;
            ClientSize = new Size(410, 128);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            TopMost = true;
            BackColor = Color.FromArgb(248, 250, 253);
            Font = new Font("Microsoft YaHei UI", 9.5F);
            AutoScaleMode = AutoScaleMode.Dpi;

            PictureBox pic = new PictureBox();
            pic.Size = new Size(40, 40);
            pic.Location = new Point(22, 24);
            pic.SizeMode = PictureBoxSizeMode.StretchImage;
            try { pic.Image = appIcon.ToBitmap(); } catch { }
            Controls.Add(pic);

            Label title = new Label();
            title.Text = "正在启动 智境桌面";
            title.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(24, 52, 108);
            title.Location = new Point(74, 20);
            title.AutoSize = true;
            Controls.Add(title);

            lblStatus = new Label();
            lblStatus.Text = "正在初始化后台服务与子会话连接…";
            lblStatus.ForeColor = Color.FromArgb(88, 102, 124);
            lblStatus.Font = new Font("Microsoft YaHei UI", 8.8F);
            lblStatus.Location = new Point(74, 48);
            lblStatus.Size = new Size(318, 22);
            Controls.Add(lblStatus);

            ProgressBar bar = new ProgressBar();
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 28;
            bar.Location = new Point(22, 84);
            bar.Size = new Size(288, 14);
            Controls.Add(bar);

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(320, 77);
            btnCancel.Size = new Size(70, 28);
            btnCancel.FlatStyle = FlatStyle.System;
            btnCancel.Click += delegate
            {
                Cancelled = true;
                Close();
            };
            Controls.Add(btnCancel);
        }

        public void SetStatus(string text)
        {
            if (IsDisposed) return;
            try
            {
                if (InvokeRequired) BeginInvoke(new Action<string>(SetStatus), text);
                else lblStatus.Text = text;
            }
            catch { }
        }
    }

    internal static class Program
    {
        private const string MUTEX_NAME = "Local\\DSHVirtualDesktopApp.SingleInstance";
        private const string PIPE_NAME = "DSHVirtualDesktopApp.IPC";
        private const string AUTOSTART_REG_PATH = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string AUTOSTART_VALUE_NAME = "DSHVirtualDesktop";

        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", SetLastError = true)] static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();

        private static string appDir;
        private static string hostExe;
        private static string dataDir;
        private static string logFile;
        private static string hostLog;
        private static string settingsJsonFile;
        private static string legacySettingsFile;
        private static string lastPortFile;

        private static int hostPort;
        private static AppSettings settings = new AppSettings();
        private static HostSnapshot snapshot = new HostSnapshot();
        private static readonly object StateLock = new object();
        private static readonly object LogLock = new object();

        private static NotifyIcon tray;
        private static ContextMenuStrip trayMenu;
        private static Font trayFontRegular;
        private static Font trayFontBold;
        private static HotkeyWindow hotkeyWindow;
        private static SynchronizationContext uiCtx;
        private static Mutex instanceMutex;
        private static List<BrowserChoice> cachedBrowsers;
        private static DateTime cachedBrowsersAt = DateTime.MinValue;

        private static Icon baseIcon;
        private static Icon iconConnected;
        private static Icon iconConnecting;
        private static Icon iconDisconnected;
        private static readonly List<IntPtr> createdHicons = new List<IntPtr>();

        private static bool autoOpenDsh;
        private static bool startInTrayArg;
        private static volatile bool exiting = false;
        private static volatile bool reconnecting = false;
        private static bool hideHintShown = false;
        private static int lastObservedHiddenCount = 0;
        private static int unreachableStreak = 0;
        private static string lastTrayBadgeState = "";

        private static readonly int[][] ResolutionPresets = new int[][]
        {
            new int[] { 1280, 720 },
            new int[] { 1280, 800 },
            new int[] { 1366, 768 },
            new int[] { 1440, 900 },
            new int[] { 1600, 900 },
            new int[] { 1920, 1080 },
            new int[] { 1920, 1200 },
            new int[] { 2560, 1440 },
            new int[] { 3840, 2160 }
        };

        private static readonly int[] DpiOptions = new int[] { 100, 125, 150, 175, 200 };
        private static readonly int[] ScaleOptions = new int[] { 50, 75, 100, 125, 150, 200 };

        private static void EnableDpiAwareness()
        {
            try { SetProcessDpiAwarenessContext((IntPtr)(-4)); return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        private static void Log(string s)
        {
            try
            {
                lock (LogLock)
                {
                    if (File.Exists(logFile) && new FileInfo(logFile).Length > 512 * 1024)
                    {
                        string oldLog = logFile + ".old";
                        try { if (File.Exists(oldLog)) File.Delete(oldLog); File.Move(logFile, oldLog); } catch { }
                    }
                    bool isNew = !File.Exists(logFile);
                    using (StreamWriter sw = new StreamWriter(new FileStream(logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(isNew)))
                    {
                        sw.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + s);
                    }
                }
            }
            catch { }
        }

        private static void InitPaths()
        {
            appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            hostExe = Path.Combine(appDir, "ChildDesktopHost.exe");

            // Prefer portable <appDir>\data so the whole folder is self-contained and movable
            string portableData = Path.Combine(appDir, "data");
            bool portableOk = false;
            try
            {
                Directory.CreateDirectory(portableData);
                string probe = Path.Combine(portableData, ".probe");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                portableOk = true;
            }
            catch { }

            if (portableOk)
            {
                dataDir = portableData;
            }
            else
            {
                string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(la)) la = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (string.IsNullOrEmpty(la)) la = appDir;
                dataDir = Path.Combine(la, "DSH Virtual Desktop");
                try { Directory.CreateDirectory(dataDir); } catch { }
            }

            logFile = Path.Combine(dataDir, "app.log");
            hostLog = Path.Combine(dataDir, "ChildDesktopHost.log");
            settingsJsonFile = Path.Combine(dataDir, "settings.json");
            legacySettingsFile = Path.Combine(dataDir, "settings.txt");
            lastPortFile = Path.Combine(dataDir, "last-port.txt");
        }

        private static void LoadSettings()
        {
            settings = new AppSettings();
            try
            {
                if (File.Exists(settingsJsonFile))
                {
                    string raw = File.ReadAllText(settingsJsonFile, Encoding.UTF8);
                    Dictionary<string, object> d = Json(raw);
                    if (d != null)
                    {
                        settings.Width = ClampEven(GetInt(d, "width", 1280), 640, 3840);
                        settings.Height = ClampEven(GetInt(d, "height", 800), 480, 2160);
                        settings.DpiScale = NormalizeDpi(GetInt(d, "dpiScale", 100));
                        settings.AutoResizeWithWindow = GetBool(d, "autoResizeWithWindow", false);
                        settings.CloseToTray = GetBool(d, "closeToTray", true);
                        settings.MinimizeToTray = GetBool(d, "minimizeToTray", false);
                        settings.DisableClipboardSync = GetBool(d, "disableClipboardSync", false);
                        settings.AlwaysOnTop = GetBool(d, "alwaysOnTop", false);
                        settings.StartInTray = GetBool(d, "startInTray", false);
                        settings.EnableHotkey = GetBool(d, "enableHotkey", true);
                        settings.ToolbarCollapsed = GetBool(d, "toolbarCollapsed", false);
                        settings.WindowX = GetInt(d, "windowX", int.MinValue);
                        settings.WindowY = GetInt(d, "windowY", int.MinValue);
                        settings.WindowW = GetInt(d, "windowW", 0);
                        settings.WindowH = GetInt(d, "windowH", 0);
                        settings.BrowserPath = GetStr(d, "browserPath");
                        settings.MainDesktopBrowserPath = GetStr(d, "mainDesktopBrowserPath");
                        settings.BrowserProfileDir = GetStr(d, "browserProfileDir");
                        settings.AutoOpenBrowser = GetBool(d, "autoOpenBrowser", false);
                        return;
                    }
                }
                if (File.Exists(legacySettingsFile))
                {
                    foreach (string line in File.ReadAllLines(legacySettingsFile))
                    {
                        string[] kv = line.Split('=');
                        if (kv.Length == 2)
                        {
                            int v;
                            if (kv[0].Trim() == "width" && int.TryParse(kv[1].Trim(), out v)) settings.Width = ClampEven(v, 640, 3840);
                            if (kv[0].Trim() == "height" && int.TryParse(kv[1].Trim(), out v)) settings.Height = ClampEven(v, 480, 2160);
                        }
                    }
                }
            }
            catch (Exception ex) { Log("LoadSettings EX: " + ex.Message); }
        }

        private static void SaveSettings()
        {
            try
            {
                var d = new Dictionary<string, object>();
                d["width"] = settings.Width;
                d["height"] = settings.Height;
                d["dpiScale"] = settings.DpiScale;
                d["autoResizeWithWindow"] = settings.AutoResizeWithWindow;
                d["closeToTray"] = settings.CloseToTray;
                d["minimizeToTray"] = settings.MinimizeToTray;
                d["disableClipboardSync"] = settings.DisableClipboardSync;
                d["alwaysOnTop"] = settings.AlwaysOnTop;
                d["startInTray"] = settings.StartInTray;
                d["enableHotkey"] = settings.EnableHotkey;
                d["toolbarCollapsed"] = settings.ToolbarCollapsed;
                d["windowX"] = settings.WindowX;
                d["windowY"] = settings.WindowY;
                d["windowW"] = settings.WindowW;
                d["windowH"] = settings.WindowH;
                d["browserPath"] = settings.BrowserPath ?? "";
                d["mainDesktopBrowserPath"] = settings.MainDesktopBrowserPath ?? "";
                d["browserProfileDir"] = settings.BrowserProfileDir ?? "";
                d["autoOpenBrowser"] = settings.AutoOpenBrowser;
                var ser = new JavaScriptSerializer();
                File.WriteAllText(settingsJsonFile, ser.Serialize(d), Encoding.UTF8);
                // Keep legacy settings.txt in sync for any external readers
                try { File.WriteAllText(legacySettingsFile, "width=" + settings.Width + "\r\nheight=" + settings.Height + "\r\n"); } catch { }
            }
            catch (Exception ex) { Log("SaveSettings EX: " + ex.Message); }
        }

        private static int ClampEven(int v, int min, int max)
        {
            if (v < min) v = min;
            if (v > max) v = max;
            v = (v / 2) * 2;
            if (v < min) v = min;
            return v;
        }

        private static int NormalizeDpi(int d)
        {
            foreach (int opt in DpiOptions) if (opt == d) return d;
            return 100;
        }

        private static bool TryWakeExistingInstance(bool openDsh)
        {
            // 1) Try Named Pipe IPC first
            try
            {
                using (NamedPipeClientStream pipe = new NamedPipeClientStream(".", PIPE_NAME, PipeDirection.Out))
                {
                    pipe.Connect(1500);
                    string cmd = openDsh ? "SHOW_DSH" : "SHOW";
                    byte[] data = Encoding.UTF8.GetBytes(cmd);
                    pipe.Write(data, 0, data.Length);
                    pipe.Flush();
                    return true;
                }
            }
            catch { }

            // 2) Fallback: read last-port.txt and call /window/show directly
            try
            {
                if (File.Exists(lastPortFile))
                {
                    int p;
                    if (int.TryParse(File.ReadAllText(lastPortFile).Trim(), out p) && p > 0)
                    {
                        HttpPort(p, "/window/show", "POST", "{}", 2000);
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private static void StartIpcServer()
        {
            Thread t = new Thread(delegate ()
            {
                while (!exiting)
                {
                    try
                    {
                        using (NamedPipeServerStream server = new NamedPipeServerStream(PIPE_NAME, PipeDirection.In, 4))
                        {
                            server.WaitForConnection();
                            using (StreamReader sr = new StreamReader(server, Encoding.UTF8))
                            {
                                string cmd = (sr.ReadToEnd() ?? "").Trim();
                                Log("IPC received: " + cmd);
                                if (cmd == "SHOW" || cmd == "SHOW_DSH")
                                {
                                    ShowVirtualDesktopAsync();
                                    if (cmd == "SHOW_DSH")
                                    {
                                        ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(500); OpenDshInVirtualDesktop(); });
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!exiting)
                        {
                            Log("IPC server EX: " + ex.Message);
                            Thread.Sleep(500);
                        }
                    }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static Icon LoadBaseIcon()
        {
            try
            {
                Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) return ic;
            }
            catch { }
            return SystemIcons.Application;
        }

        private static Icon BuildStatusIcon(Icon src, Color dotColor)
        {
            try
            {
                using (Bitmap bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.Clear(Color.Transparent);
                    g.DrawIcon(src, new Rectangle(0, 0, 32, 32));

                    // Status dot in bottom-right corner with crisp white ring
                    Rectangle outer = new Rectangle(19, 19, 12, 12);
                    using (SolidBrush ring = new SolidBrush(Color.White))
                        g.FillEllipse(ring, outer);
                    Rectangle inner = new Rectangle(21, 21, 8, 8);
                    using (SolidBrush fill = new SolidBrush(dotColor))
                        g.FillEllipse(fill, inner);

                    IntPtr hIcon = bmp.GetHicon();
                    createdHicons.Add(hIcon);
                    return Icon.FromHandle(hIcon);
                }
            }
            catch
            {
                return src;
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            EnableDpiAwareness();
            InitPaths();

            autoOpenDsh = false;
            startInTrayArg = false;
            foreach (string a in args)
            {
                if (a == "--open-dsh") autoOpenDsh = true;
                else if (a == "--tray" || a == "--minimized" || a == "--silent") startInTrayArg = true;
            }

            // Prevent nested startup inside a virtual desktop child session (especially from HKCU\Run autostart)
            int mySessionId = Process.GetCurrentProcess().SessionId;
            int consoleSessionId = (int)WTSGetActiveConsoleSessionId();
            if (consoleSessionId >= 0 && mySessionId != consoleSessionId)
            {
                Log("blocked nested startup in child session=" + mySessionId + " (console=" + consoleSessionId + ") args=" + string.Join(" ", args));
                if (!startInTrayArg)
                {
                    Application.EnableVisualStyles();
                    MessageBox.Show("您当前已经在虚拟桌面子会话中，无需在虚拟桌面内再次启动「智境桌面」。", "智境桌面",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }

            bool createdNew;
            instanceMutex = new Mutex(true, MUTEX_NAME, out createdNew);
            if (!createdNew)
            {
                Log("second instance detected; waking existing instance");
                if (TryWakeExistingInstance(autoOpenDsh)) return;
                MessageBox.Show("「智境桌面」已经在后台运行。\n请点击任务栏右下角托盘图标打开它。", "智境桌面",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            LoadSettings();
            Log("app start args=" + string.Join(" ", args) + " cfg=" + settings.Width + "x" + settings.Height + "@" + settings.DpiScale + "%");

            if (!File.Exists(hostExe))
            {
                MessageBox.Show("找不到 " + hostExe + "。请重新构建或安装「智境桌面」。", "智境桌面",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            baseIcon = LoadBaseIcon();
            iconConnected = BuildStatusIcon(baseIcon, Color.FromArgb(34, 197, 94));
            iconConnecting = BuildStatusIcon(baseIcon, Color.FromArgb(245, 158, 11));
            iconDisconnected = BuildStatusIcon(baseIcon, Color.FromArgb(239, 68, 68));

            bool silentTrayStart = startInTrayArg || settings.StartInTray;
            string startError = null;
            bool userCancelled = false;

            if (!silentTrayStart)
            {
                SplashForm splash = new SplashForm(baseIcon);
                Thread starter = new Thread(delegate ()
                {
                    try { StartHostAndConnect(splash, false); }
                    catch (Exception ex) { startError = ex.Message; Log("start error: " + ex.ToString()); }
                    try { splash.BeginInvoke(new Action(delegate { splash.Close(); })); } catch { }
                });
                starter.IsBackground = true;
                starter.Start();
                Application.Run(splash);
                userCancelled = splash.Cancelled;
                starter.Join(1500);

                if (userCancelled)
                {
                    try { if (hostPort > 0) Http("/stop", "POST", "{}"); } catch { }
                    CleanupAndExit(false);
                    return;
                }

                if (startError != null)
                {
                    MessageBox.Show("智境桌面启动失败：\n" + startError + "\n\n日志：" + logFile, "智境桌面",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    CleanupAndExit(false);
                    return;
                }
            }

            // Create hidden message-loop SynchronizationContext
            WindowsFormsSynchronizationContext ctx = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ctx);
            uiCtx = ctx;

            CreateTray();
            StartIpcServer();

            hotkeyWindow = new HotkeyWindow(delegate { ToggleVirtualDesktopAsync(); });
            if (settings.EnableHotkey)
            {
                bool hkOk = hotkeyWindow.SetEnabled(true);
                Log("global hotkey Ctrl+Alt+V registered=" + hkOk);
            }

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.SessionEnding += OnSessionEnding;

            if (silentTrayStart)
            {
                UpdateTrayVisuals("connecting");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        StartHostAndConnect(null, true);
                        UpdateTrayVisuals("connected");
                        ShowBalloon("智境桌面已在后台托盘就绪（" + settings.Width + "×" + settings.Height + "），单击托盘图标或按 Ctrl+Alt+V 随时呼出。");
                    }
                    catch (Exception ex)
                    {
                        Log("silent start error: " + ex.ToString());
                        UpdateTrayVisuals("disconnected");
                        ShowBalloon("虚拟桌面后台启动失败：" + ex.Message + "（右键托盘可重试）", ToolTipIcon.Warning);
                    }
                });
            }
            else
            {
                UpdateTrayVisuals("connected");
                ShowBalloon("虚拟桌面已就绪（" + settings.Width + "×" + settings.Height + "）。单击托盘图标或按 Ctrl+Alt+V 可一键显示/隐藏。");
            }

            StartHealthMonitor();

            if (autoOpenDsh)
            {
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2200); OpenDshInVirtualDesktop(); });
            }
            if (settings.AutoOpenBrowser)
            {
                ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(2800); OpenIsolatedBrowserAsync(); });
            }

            Application.Run();
        }

        private static string QuoteArg(string s)
        {
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        private static int GetFreePort()
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        private static string Http(string path, string method, string body)
        {
            return HttpPort(hostPort, path, method, body, 6000);
        }

        private static string HttpPort(int port, string path, string method, string body, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + path);
            req.Proxy = null;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Method = method;
            if (body != null)
            {
                req.ContentType = "application/json; charset=utf-8";
                byte[] b = Encoding.UTF8.GetBytes(body);
                using (Stream s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static Dictionary<string, object> Json(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            JavaScriptSerializer ser = new JavaScriptSerializer();
            return ser.Deserialize<Dictionary<string, object>>(text);
        }

        private static string ToJson(Dictionary<string, object> d)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            return ser.Serialize(d);
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToString(d[k]); } catch { }
            return "";
        }

        private static int GetInt(Dictionary<string, object> d, string k, int defVal)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToInt32(d[k]); } catch { }
            return defVal;
        }

        private static bool GetBool(Dictionary<string, object> d, string k, bool defVal)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToBoolean(d[k]); } catch { }
            return defVal;
        }

        private static bool TryAttachExistingHost(SplashForm splash, bool keepHidden)
        {
            try
            {
                if (!File.Exists(lastPortFile)) return false;
                int existingPort;
                if (!int.TryParse(File.ReadAllText(lastPortFile).Trim(), out existingPort) || existingPort <= 0) return false;

                Dictionary<string, object> d = Json(HttpPort(existingPort, "/status", "GET", null, 1200));
                if (d == null) return false;

                string st = GetStr(d, "state");
                bool guiReady = GetBool(d, "guiReady", false) || (st == "connected" && GetInt(d, "sessionId", -1) >= 0);
                if (guiReady)
                {
                    hostPort = existingPort;
                    ApplySnapshotFromDict(d);
                    Log("attached to existing healthy host on port " + existingPort + " session=" + GetInt(d, "sessionId", -1));
                    if (!keepHidden)
                    {
                        if (splash != null) splash.SetStatus("检测到后台运行中的虚拟桌面，正在立即恢复…");
                        Http("/window/show", "POST", "{}");
                        lock (StateLock) { snapshot.WindowVisible = true; }
                    }
                    return true;
                }

                // Stale/broken host occupying the port or child session: stop it cleanly before starting a fresh one
                Log("stopping stale host on port " + existingPort + " state=" + st);
                try { HttpPort(existingPort, "/stop", "POST", "{}", 1500); } catch { }
                Thread.Sleep(800);
            }
            catch { }
            return false;
        }

        private static void StartHostAndConnect(SplashForm splash, bool keepHidden)
        {
            if (TryAttachExistingHost(splash, keepHidden)) return;

            hostPort = GetFreePort();
            string args =
                "--port " + hostPort +
                " --width " + settings.Width +
                " --height " + settings.Height +
                " --dpi " + settings.DpiScale +
                " --auto-resize " + (settings.AutoResizeWithWindow ? "1" : "0") +
                " --close-to-tray " + (settings.CloseToTray ? "1" : "0") +
                " --minimize-to-tray " + (settings.MinimizeToTray ? "1" : "0") +
                " --disable-clipboard " + (settings.DisableClipboardSync ? "1" : "0") +
                " --topmost " + (settings.AlwaysOnTop ? "1" : "0") +
                " --toolbar-collapsed " + (settings.ToolbarCollapsed ? "1" : "0") +
                (settings.WindowW >= 480 && settings.WindowH >= 320 && settings.WindowX > -30000 && settings.WindowY > -30000
                    ? (" --win-x " + settings.WindowX + " --win-y " + settings.WindowY + " --win-w " + settings.WindowW + " --win-h " + settings.WindowH)
                    : "") +
                " --log " + QuoteArg(hostLog);

            Log("starting host on port " + hostPort + " args=" + args);
            if (splash != null) splash.SetStatus("正在启动宿主进程（首次运行可能需要 UAC 确认）…");

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = hostExe;
            psi.Arguments = args;
            psi.WorkingDirectory = appDir;
            psi.UseShellExecute = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(psi);

            DateTime deadline = DateTime.UtcNow.AddSeconds(50);
            bool ready = false;
            string lastState = "waiting_host";
            while (DateTime.UtcNow < deadline)
            {
                if (splash != null && splash.Cancelled) return;
                Thread.Sleep(220);
                try
                {
                    Dictionary<string, object> d = Json(HttpPort(hostPort, "/status", "GET", null, 1500));
                    if (d == null) continue;
                    lastState = GetStr(d, "state");
                    if (lastState == "error") throw new Exception(GetStr(d, "message"));
                    if (lastState == "connecting" && splash != null)
                        splash.SetStatus("正在建立 Windows 子会话连接…");
                    bool guiReady = GetBool(d, "guiReady", false) || (lastState == "connected" && GetInt(d, "sessionId", -1) >= 0);
                    if (guiReady)
                    {
                        ApplySnapshotFromDict(d);
                        ready = true;
                        break;
                    }
                }
                catch (Exception ex)
                {
                    if (lastState == "error") throw;
                    if (ex is InvalidOperationException) throw;
                }
            }
            if (!ready) throw new Exception("等待虚拟桌面就绪超时（状态：" + lastState + "）");

            try { File.WriteAllText(lastPortFile, hostPort.ToString()); }
            catch (Exception ex) { Log("write last-port.txt EX: " + ex.Message); }

            if (!keepHidden)
            {
                if (splash != null) splash.SetStatus("连接成功，正在打开虚拟桌面窗口…");
                Http("/window/show", "POST", "{}");
                lock (StateLock) { snapshot.WindowVisible = true; }
                Log("window shown");
            }
            else
            {
                Log("host connected in background tray mode");
            }
        }

        private static void ApplySnapshotFromDict(Dictionary<string, object> d)
        {
            bool settingsChanged = false;
            int newHiddenCount = 0;
            lock (StateLock)
            {
                snapshot.Reachable = true;
                snapshot.State = GetStr(d, "state");
                snapshot.Connected = GetInt(d, "connected", 0);
                snapshot.SessionId = GetInt(d, "sessionId", -1);
                snapshot.Width = GetInt(d, "width", settings.Width);
                snapshot.Height = GetInt(d, "height", settings.Height);
                snapshot.DpiScale = GetInt(d, "dpiScale", settings.DpiScale);
                snapshot.ZoomPercent = GetInt(d, "zoomPercent", 100);
                snapshot.WindowVisible = GetBool(d, "windowVisible", false);
                snapshot.Minimized = GetBool(d, "minimized", false);
                snapshot.HiddenCount = GetInt(d, "hiddenCount", 0);
                snapshot.LastHideReason = GetStr(d, "lastHideReason");
                snapshot.AutoResizeWithWindow = GetBool(d, "autoResizeWithWindow", settings.AutoResizeWithWindow);
                snapshot.CloseToTray = GetBool(d, "closeToTray", settings.CloseToTray);
                snapshot.MinimizeToTray = GetBool(d, "minimizeToTray", settings.MinimizeToTray);
                snapshot.DisableClipboardSync = GetBool(d, "disableClipboardSync", settings.DisableClipboardSync);
                snapshot.AlwaysOnTop = GetBool(d, "alwaysOnTop", settings.AlwaysOnTop);
                snapshot.Fullscreen = GetBool(d, "fullscreen", false);
                snapshot.ToolbarCollapsed = GetBool(d, "toolbarCollapsed", settings.ToolbarCollapsed);
                snapshot.WindowX = GetInt(d, "windowX", int.MinValue);
                snapshot.WindowY = GetInt(d, "windowY", int.MinValue);
                snapshot.WindowW = GetInt(d, "windowW", 0);
                snapshot.WindowH = GetInt(d, "windowH", 0);
                snapshot.Message = GetStr(d, "message");
                newHiddenCount = snapshot.HiddenCount;

                // Sync changes made inside ChildDesktopHost toolbar/dialog back to persisted settings
                bool boundsValid = snapshot.WindowW >= 480 && snapshot.WindowH >= 320 && snapshot.WindowX > -30000 && snapshot.WindowY > -30000;
                bool boundsChanged = boundsValid &&
                    (settings.WindowX != snapshot.WindowX || settings.WindowY != snapshot.WindowY ||
                     settings.WindowW != snapshot.WindowW || settings.WindowH != snapshot.WindowH);

                if (snapshot.Width >= 640 && snapshot.Height >= 480 &&
                    (settings.Width != snapshot.Width || settings.Height != snapshot.Height ||
                     settings.DpiScale != snapshot.DpiScale ||
                     settings.AutoResizeWithWindow != snapshot.AutoResizeWithWindow ||
                     settings.DisableClipboardSync != snapshot.DisableClipboardSync ||
                     settings.AlwaysOnTop != snapshot.AlwaysOnTop ||
                     settings.ToolbarCollapsed != snapshot.ToolbarCollapsed ||
                     boundsChanged))
                {
                    settings.Width = snapshot.Width;
                    settings.Height = snapshot.Height;
                    settings.DpiScale = NormalizeDpi(snapshot.DpiScale);
                    settings.AutoResizeWithWindow = snapshot.AutoResizeWithWindow;
                    settings.DisableClipboardSync = snapshot.DisableClipboardSync;
                    settings.AlwaysOnTop = snapshot.AlwaysOnTop;
                    settings.ToolbarCollapsed = snapshot.ToolbarCollapsed;
                    if (boundsValid)
                    {
                        settings.WindowX = snapshot.WindowX;
                        settings.WindowY = snapshot.WindowY;
                        settings.WindowW = snapshot.WindowW;
                        settings.WindowH = snapshot.WindowH;
                    }
                    settingsChanged = true;
                }
            }

            if (settingsChanged) SaveSettings();

            if (newHiddenCount > lastObservedHiddenCount)
            {
                lastObservedHiddenCount = newHiddenCount;
                if (!hideHintShown)
                {
                    hideHintShown = true;
                    ShowBalloon("虚拟桌面已最小化到后台托盘运行。单击托盘图标或双击桌面快捷方式可随时恢复窗口。");
                }
            }
        }

        private static void StartHealthMonitor()
        {
            Thread t = new Thread(delegate ()
            {
                while (!exiting)
                {
                    Thread.Sleep(2000);
                    if (exiting || reconnecting || hostPort <= 0) continue;
                    try
                    {
                        Dictionary<string, object> d = Json(HttpPort(hostPort, "/status", "GET", null, 1800));
                        if (d != null)
                        {
                            unreachableStreak = 0;
                            ApplySnapshotFromDict(d);
                            string st;
                            lock (StateLock) { st = snapshot.State; }
                            UpdateTrayVisuals(st);
                        }
                    }
                    catch
                    {
                        unreachableStreak++;
                        if (unreachableStreak >= 2)
                        {
                            bool closeMeansExit = !settings.CloseToTray;
                            lock (StateLock)
                            {
                                snapshot.Reachable = false;
                                snapshot.State = "disconnected";
                                snapshot.WindowVisible = false;
                            }
                            UpdateTrayVisuals("disconnected");
                            if (closeMeansExit && !exiting)
                            {
                                Log("host exited while closeToTray=false; exiting tray app");
                                InvokeOnUi(delegate { CleanupAndExit(false); });
                                return;
                            }
                        }
                    }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static void InvokeOnUi(Action action)
        {
            if (uiCtx != null)
            {
                try { uiCtx.Post(delegate { try { action(); } catch { } }, null); } catch { }
            }
        }

        private static void UpdateTrayVisuals(string stateName)
        {
            InvokeOnUi(delegate
            {
                if (tray == null) return;
                HostSnapshot s;
                lock (StateLock)
                {
                    s = new HostSnapshot
                    {
                        Reachable = snapshot.Reachable,
                        State = snapshot.State,
                        SessionId = snapshot.SessionId,
                        Width = snapshot.Width,
                        Height = snapshot.Height,
                        WindowVisible = snapshot.WindowVisible
                    };
                }

                Icon targetIcon = iconConnected;
                string statusText = "运行中";
                if (stateName == "connecting" || stateName == "starting")
                {
                    targetIcon = iconConnecting;
                    statusText = "连接中";
                }
                else if (stateName != "connected")
                {
                    targetIcon = iconDisconnected;
                    statusText = "已断开";
                }
                else if (!s.WindowVisible)
                {
                    statusText = "后台运行";
                }

                if (lastTrayBadgeState != stateName)
                {
                    lastTrayBadgeState = stateName;
                    try { tray.Icon = targetIcon; } catch { }
                }

                string tip = "智境桌面 (" + statusText + " · " + s.Width + "×" + s.Height + ")";
                if (tip.Length > 63) tip = tip.Substring(0, 63);
                try { tray.Text = tip; } catch { }
            });
        }

        private static void DisposeMenuItems(ToolStripItemCollection items)
        {
            if (items == null) return;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                ToolStripItem item = items[i];
                ToolStripDropDownItem dd = item as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems)
                {
                    DisposeMenuItems(dd.DropDownItems);
                }
                items.RemoveAt(i);
                try { item.Dispose(); } catch { }
            }
        }

        private static void CreateTray()
        {
            tray = new NotifyIcon();
            tray.Icon = iconConnected ?? baseIcon;
            tray.Text = "智境桌面（运行中）";

            trayFontRegular = new Font("Microsoft YaHei UI", 9F);
            trayFontBold = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

            trayMenu = new ContextMenuStrip();
            trayMenu.Font = trayFontRegular;
            trayMenu.Opening += delegate { RebuildTrayMenu(); };
            RebuildTrayMenu();

            tray.ContextMenuStrip = trayMenu;
            tray.MouseClick += delegate (object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    ToggleVirtualDesktopAsync();
                }
            };
            tray.Visible = true;
        }

        private static void RebuildTrayMenu()
        {
            HostSnapshot s;
            lock (StateLock)
            {
                s = new HostSnapshot
                {
                    Reachable = snapshot.Reachable,
                    State = snapshot.State,
                    SessionId = snapshot.SessionId,
                    Width = snapshot.Width,
                    Height = snapshot.Height,
                    DpiScale = snapshot.DpiScale,
                    ZoomPercent = snapshot.ZoomPercent,
                    WindowVisible = snapshot.WindowVisible,
                    Minimized = snapshot.Minimized,
                    AutoResizeWithWindow = snapshot.AutoResizeWithWindow,
                    DisableClipboardSync = snapshot.DisableClipboardSync,
                    AlwaysOnTop = snapshot.AlwaysOnTop,
                    Fullscreen = snapshot.Fullscreen
                };
            }

            DisposeMenuItems(trayMenu.Items);

            // 1) Status header
            string statusLine;
            if (s.Reachable && s.State == "connected")
            {
                string vis = s.WindowVisible ? (s.Minimized ? "已最小化" : "显示中") : "后台托盘";
                statusLine = "● 已连接 · 子会话 #" + (s.SessionId >= 0 ? s.SessionId.ToString() : "?") + " · " + s.Width + "×" + s.Height + " (" + vis + ")";
            }
            else if (s.State == "connecting" || s.State == "starting")
            {
                statusLine = "● 正在连接子会话…";
            }
            else
            {
                statusLine = "● 未连接（点击下方重新连接）";
            }
            ToolStripMenuItem header = new ToolStripMenuItem(statusLine);
            header.Enabled = false;
            trayMenu.Items.Add(header);
            trayMenu.Items.Add(new ToolStripSeparator());

            // 2) Primary show / hide toggle
            bool showing = s.Reachable && s.WindowVisible && !s.Minimized;
            if (showing)
            {
                ToolStripMenuItem bringFront = new ToolStripMenuItem("置前显示虚拟桌面");
                bringFront.Font = trayFontBold;
                bringFront.Click += delegate { ShowVirtualDesktopAsync(); };
                trayMenu.Items.Add(bringFront);

                ToolStripMenuItem hideItem = new ToolStripMenuItem("隐藏到后台托盘" + (settings.EnableHotkey ? "  (Ctrl+Alt+V)" : ""));
                hideItem.Click += delegate { HideVirtualDesktopAsync(); };
                trayMenu.Items.Add(hideItem);
            }
            else
            {
                ToolStripMenuItem showItem = new ToolStripMenuItem("显示虚拟桌面窗口" + (settings.EnableHotkey ? "  (Ctrl+Alt+V)" : ""));
                showItem.Font = trayFontBold;
                showItem.Click += delegate { ShowVirtualDesktopAsync(); };
                trayMenu.Items.Add(showItem);
            }

            ToolStripMenuItem topItem = new ToolStripMenuItem("窗口始终置顶");
            topItem.Checked = s.AlwaysOnTop;
            topItem.Enabled = s.Reachable && s.State == "connected";
            topItem.Click += delegate { ToggleTopMostAsync(!s.AlwaysOnTop); };
            trayMenu.Items.Add(topItem);

            ToolStripMenuItem fsItem = new ToolStripMenuItem("全屏模式");
            fsItem.Checked = s.Fullscreen;
            fsItem.Enabled = s.Reachable && s.State == "connected";
            fsItem.Click += delegate { ToggleFullscreenAsync(!s.Fullscreen); };
            trayMenu.Items.Add(fsItem);

            trayMenu.Items.Add(new ToolStripSeparator());

            // 3) Resolution submenu
            ToolStripMenuItem resMenu = new ToolStripMenuItem("修改分辨率（当前 " + s.Width + "×" + s.Height + "）");
            resMenu.Enabled = s.Reachable && s.State == "connected";
            foreach (int[] opt in ResolutionPresets)
            {
                int w = opt[0], h = opt[1];
                string label = w + " × " + h;
                if (w == 1280 && h == 720) label += "  (HD 16:9)";
                else if (w == 1280 && h == 800) label += "  (16:10)";
                else if (w == 1600 && h == 900) label += "  (HD+)";
                else if (w == 1920 && h == 1080) label += "  (Full HD)";
                else if (w == 2560 && h == 1440) label += "  (2K QHD)";
                else if (w == 3840 && h == 2160) label += "  (4K UHD)";

                ToolStripMenuItem it = new ToolStripMenuItem(label);
                it.Checked = (s.Width == w && s.Height == h);
                it.Click += delegate { ApplyResolutionAsync(w, h, settings.DpiScale, true); };
                resMenu.DropDownItems.Add(it);
            }
            resMenu.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem matchWin = new ToolStripMenuItem("匹配当前窗口大小");
            matchWin.Click += delegate { MatchWindowResolutionAsync(); };
            resMenu.DropDownItems.Add(matchWin);

            ToolStripMenuItem autoRes = new ToolStripMenuItem("拖拽窗口时自动调整分辨率");
            autoRes.Checked = settings.AutoResizeWithWindow;
            autoRes.Click += delegate
            {
                settings.AutoResizeWithWindow = !settings.AutoResizeWithWindow;
                SaveSettings();
                PushHostSettingsAsync();
            };
            resMenu.DropDownItems.Add(autoRes);

            ToolStripMenuItem customRes = new ToolStripMenuItem("自定义分辨率与 DPI…");
            customRes.Click += delegate { OpenResolutionDialogAsync(); };
            resMenu.DropDownItems.Add(customRes);
            trayMenu.Items.Add(resMenu);

            // 4) DPI submenu
            ToolStripMenuItem dpiMenu = new ToolStripMenuItem("虚拟桌面 DPI 缩放（" + s.DpiScale + "%）");
            dpiMenu.Enabled = s.Reachable && s.State == "connected";
            foreach (int d in DpiOptions)
            {
                int dv = d;
                ToolStripMenuItem di = new ToolStripMenuItem(dv + "%");
                di.Checked = (s.DpiScale == dv);
                di.Click += delegate { ApplyResolutionAsync(s.Width, s.Height, dv, false); };
                dpiMenu.DropDownItems.Add(di);
            }
            trayMenu.Items.Add(dpiMenu);

            // 5) Window display scale submenu
            ToolStripMenuItem scaleMenu = new ToolStripMenuItem("窗口显示缩放（不改分辨率）");
            scaleMenu.Enabled = s.Reachable && s.State == "connected";
            ToolStripMenuItem fitItem = new ToolStripMenuItem("适应屏幕大小（等比居中）");
            fitItem.Click += delegate
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { Http("/window/fit", "POST", "{}"); }
                    catch (Exception ex) { ShowError(ex); }
                });
            };
            scaleMenu.DropDownItems.Add(fitItem);
            scaleMenu.DropDownItems.Add(new ToolStripSeparator());
            foreach (int p in ScaleOptions)
            {
                int pv = p;
                ToolStripMenuItem it = new ToolStripMenuItem(pv + "%" + (pv == 100 ? "（1:1 原始像素）" : ""));
                it.Checked = (Math.Abs(s.ZoomPercent - pv) <= 2);
                it.Click += delegate { ApplyScaleAsync(pv); };
                scaleMenu.DropDownItems.Add(it);
            }
            trayMenu.Items.Add(scaleMenu);

            trayMenu.Items.Add(new ToolStripSeparator());

            // 6) Clipboard isolation & AI isolated browser & DSH launcher
            ToolStripMenuItem clipItem = new ToolStripMenuItem("禁用剪贴板共享（隔离主/虚拟桌面剪贴板）");
            clipItem.Checked = settings.DisableClipboardSync;
            clipItem.Click += delegate
            {
                settings.DisableClipboardSync = !settings.DisableClipboardSync;
                SaveSettings();
                PushHostSettingsAsync();
                ShowBalloon(settings.DisableClipboardSync
                    ? "已禁用剪贴板共享（主/虚拟桌面剪贴板已隔离），正在无缝重连生效…"
                    : "已恢复剪贴板共享，正在无缝重连生效…");
            };
            trayMenu.Items.Add(clipItem);

            string curBrowserPath = GetEffectiveBrowserPath();
            string curBrowserLabel = string.IsNullOrEmpty(curBrowserPath) ? "未检测到" : Path.GetFileNameWithoutExtension(curBrowserPath);
            ToolStripMenuItem browserMenu = new ToolStripMenuItem("独立浏览器（当前: " + curBrowserLabel + " · 独立目录）");

            List<BrowserChoice> detected = DetectInstalledBrowsers();
            if (detected.Count > 0)
            {
                foreach (BrowserChoice bc in detected)
                {
                    string bp = bc.Path;
                    string bn = bc.Name;
                    ToolStripMenuItem launchOne = new ToolStripMenuItem("在虚拟桌面中打开独立 " + bn);
                    if (!string.IsNullOrEmpty(curBrowserPath) && curBrowserPath.Equals(bp, StringComparison.OrdinalIgnoreCase))
                        launchOne.Font = trayFontBold;
                    launchOne.Enabled = s.Reachable && s.State == "connected";
                    launchOne.Click += delegate { OpenIsolatedBrowserAsync(bp, bn); };
                    browserMenu.DropDownItems.Add(launchOne);
                }
            }
            else
            {
                ToolStripMenuItem openBrowserItem = new ToolStripMenuItem("在虚拟桌面中打开独立浏览器");
                openBrowserItem.Font = trayFontBold;
                openBrowserItem.Enabled = s.Reachable && s.State == "connected";
                openBrowserItem.Click += delegate { OpenIsolatedBrowserAsync("", ""); };
                browserMenu.DropDownItems.Add(openBrowserItem);
            }

            browserMenu.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem chooseBrowserMenu = new ToolStripMenuItem("设为默认独立浏览器");
            foreach (BrowserChoice bc in detected)
            {
                string bp = bc.Path;
                string bn = bc.Name;
                ToolStripMenuItem bi = new ToolStripMenuItem(bn);
                bi.Checked = (!string.IsNullOrEmpty(curBrowserPath) && curBrowserPath.Equals(bp, StringComparison.OrdinalIgnoreCase));
                bi.Click += delegate
                {
                    settings.BrowserPath = bp;
                    SaveSettings();
                    ShowBalloon("默认独立浏览器已切换为：" + bn);
                };
                chooseBrowserMenu.DropDownItems.Add(bi);
            }
            chooseBrowserMenu.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem browseCustom = new ToolStripMenuItem("浏览选择其他浏览器 (.exe)…");
            browseCustom.Click += delegate { PickCustomBrowserExe(); };
            chooseBrowserMenu.DropDownItems.Add(browseCustom);
            browserMenu.DropDownItems.Add(chooseBrowserMenu);

            ToolStripMenuItem autoBrowserItem = new ToolStripMenuItem("启动虚拟桌面时自动打开默认独立浏览器");
            autoBrowserItem.Checked = settings.AutoOpenBrowser;
            autoBrowserItem.Click += delegate
            {
                settings.AutoOpenBrowser = !settings.AutoOpenBrowser;
                SaveSettings();
            };
            browserMenu.DropDownItems.Add(autoBrowserItem);

            ToolStripMenuItem shortcutItem = new ToolStripMenuItem("创建桌面「智境独立浏览器」快捷方式（当前: " + curBrowserLabel + "）");
            shortcutItem.Click += delegate { CreateDesktopBrowserShortcut(); };
            browserMenu.DropDownItems.Add(shortcutItem);

            // Smart session-aware default browser routing submenu
            bool smartActive = IsSmartBrowserDefault();
            ToolStripMenuItem routeMenu = new ToolStripMenuItem("链接自动分流（" + (smartActive ? "已生效" : "点击配置") + "）");

            ToolStripMenuItem routeStatus = new ToolStripMenuItem(smartActive
                ? "● 当前状态：已设为默认浏览器（主/虚拟桌面自动分流）"
                : "● 当前状态：未设为系统默认浏览器（虚拟桌面点链接会串主桌面）");
            routeStatus.Enabled = false;
            routeMenu.DropDownItems.Add(routeStatus);
            routeMenu.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem enableRoute = new ToolStripMenuItem("注册并在 Windows 默认应用中启用…");
            enableRoute.Font = trayFontBold;
            enableRoute.Click += delegate { RegisterAndOpenDefaultApps(); };
            routeMenu.DropDownItems.Add(enableRoute);

            string curMainPath = GetEffectiveMainDesktopBrowserPath();
            string curMainLabel = string.IsNullOrEmpty(curMainPath) ? "自动" : Path.GetFileNameWithoutExtension(curMainPath);
            ToolStripMenuItem mainBrowserMenu = new ToolStripMenuItem("主桌面点链接时使用（当前: " + curMainLabel + "）");
            foreach (BrowserChoice bc in detected)
            {
                string bp = bc.Path;
                string bn = bc.Name;
                ToolStripMenuItem mi = new ToolStripMenuItem(bn);
                mi.Checked = (!string.IsNullOrEmpty(curMainPath) && curMainPath.Equals(bp, StringComparison.OrdinalIgnoreCase));
                mi.Click += delegate
                {
                    settings.MainDesktopBrowserPath = bp;
                    SaveSettings();
                    ShowBalloon("主桌面分流浏览器已设为：" + bn);
                };
                mainBrowserMenu.DropDownItems.Add(mi);
            }
            routeMenu.DropDownItems.Add(mainBrowserMenu);

            routeMenu.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem unregRoute = new ToolStripMenuItem("取消注册「智境智能浏览器」");
            unregRoute.Click += delegate { UnregisterSmartBrowser(); };
            routeMenu.DropDownItems.Add(unregRoute);

            browserMenu.DropDownItems.Add(routeMenu);

            browserMenu.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem openProfileDir = new ToolStripMenuItem("打开独立浏览器数据目录");
            openProfileDir.Click += delegate
            {
                string dir = GetEffectiveBrowserProfileDir();
                try { Directory.CreateDirectory(dir); Process.Start("explorer.exe", dir); } catch { }
            };
            browserMenu.DropDownItems.Add(openProfileDir);

            ToolStripMenuItem resetProfile = new ToolStripMenuItem("清空当前独立浏览器数据（重置登录与缓存）");
            resetProfile.Click += delegate { ResetBrowserProfile(); };
            browserMenu.DropDownItems.Add(resetProfile);

            trayMenu.Items.Add(browserMenu);

            ToolStripMenuItem dshItem = new ToolStripMenuItem("在虚拟桌面中打开 DSH");
            dshItem.Enabled = s.Reachable && s.State == "connected";
            dshItem.Click += delegate { ThreadPool.QueueUserWorkItem(delegate { OpenDshInVirtualDesktop(); }); };
            trayMenu.Items.Add(dshItem);

            ToolStripMenuItem clashItem = new ToolStripMenuItem("在虚拟桌面中打开 Clash 面板 (同步主桌面)");
            clashItem.Enabled = s.Reachable && s.State == "connected";
            clashItem.Click += delegate { OpenClashPanelAsync(); };
            trayMenu.Items.Add(clashItem);

            // 7) Background tray settings submenu
            ToolStripMenuItem trayCfg = new ToolStripMenuItem("后台托盘设置");

            ToolStripMenuItem closeToTrayItem = new ToolStripMenuItem("关闭窗口时隐藏到后台托盘");
            closeToTrayItem.Checked = settings.CloseToTray;
            closeToTrayItem.Click += delegate
            {
                settings.CloseToTray = !settings.CloseToTray;
                SaveSettings();
                PushHostSettingsAsync();
            };
            trayCfg.DropDownItems.Add(closeToTrayItem);

            ToolStripMenuItem minToTrayItem = new ToolStripMenuItem("最小化窗口时隐藏到后台托盘");
            minToTrayItem.Checked = settings.MinimizeToTray;
            minToTrayItem.Click += delegate
            {
                settings.MinimizeToTray = !settings.MinimizeToTray;
                SaveSettings();
                PushHostSettingsAsync();
            };
            trayCfg.DropDownItems.Add(minToTrayItem);

            ToolStripMenuItem startTrayItem = new ToolStripMenuItem("启动时静默驻留后台托盘");
            startTrayItem.Checked = settings.StartInTray;
            startTrayItem.Click += delegate
            {
                settings.StartInTray = !settings.StartInTray;
                SaveSettings();
            };
            trayCfg.DropDownItems.Add(startTrayItem);

            ToolStripMenuItem hotkeyItem = new ToolStripMenuItem("全局快捷键 Ctrl+Alt+V 一键显示/隐藏");
            hotkeyItem.Checked = settings.EnableHotkey;
            hotkeyItem.Click += delegate
            {
                settings.EnableHotkey = !settings.EnableHotkey;
                SaveSettings();
                if (hotkeyWindow != null)
                {
                    bool ok = hotkeyWindow.SetEnabled(settings.EnableHotkey);
                    if (settings.EnableHotkey)
                        ShowBalloon(ok ? "已启用全局快捷键 Ctrl+Alt+V（一键呼出/隐藏虚拟桌面）。" : "全局快捷键 Ctrl+Alt+V 注册失败，可能被其他软件占用。", ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
                    else
                        ShowBalloon("已关闭全局快捷键 Ctrl+Alt+V。");
                }
            };
            trayCfg.DropDownItems.Add(hotkeyItem);

            trayCfg.DropDownItems.Add(new ToolStripSeparator());

            ToolStripMenuItem autoStartItem = new ToolStripMenuItem("开机自动启动（后台托盘）");
            autoStartItem.Checked = IsAutoStartEnabled();
            autoStartItem.Click += delegate { SetAutoStart(!IsAutoStartEnabled()); };
            trayCfg.DropDownItems.Add(autoStartItem);

            trayMenu.Items.Add(trayCfg);

            // 8) Reconnect & logs
            ToolStripMenuItem reconnectItem = new ToolStripMenuItem("重新连接虚拟桌面");
            reconnectItem.Click += delegate { ReconnectAsync(); };
            trayMenu.Items.Add(reconnectItem);

            ToolStripMenuItem openLogsItem = new ToolStripMenuItem("打开日志与配置目录");
            openLogsItem.Click += delegate
            {
                try { Process.Start("explorer.exe", dataDir); } catch { }
            };
            trayMenu.Items.Add(openLogsItem);

            trayMenu.Items.Add(new ToolStripSeparator());

            // 9) Exit
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出并关闭虚拟桌面");
            exitItem.Click += delegate { ExitApp(); };
            trayMenu.Items.Add(exitItem);
        }

        private static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AUTOSTART_REG_PATH, false))
                {
                    if (key == null) return false;
                    string val = Convert.ToString(key.GetValue(AUTOSTART_VALUE_NAME));
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch { return false; }
        }

        private static void SetAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AUTOSTART_REG_PATH, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue(AUTOSTART_VALUE_NAME, QuoteArg(Application.ExecutablePath) + " --tray");
                        ShowBalloon("已开启开机自启（后台静默驻留托盘）。");
                    }
                    else
                    {
                        key.DeleteValue(AUTOSTART_VALUE_NAME, false);
                        ShowBalloon("已关闭开机自启。");
                    }
                }
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static void ToggleVirtualDesktopAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool needReconnect = false;
                    lock (StateLock) { needReconnect = !snapshot.Reachable || snapshot.State == "disconnected"; }
                    if (needReconnect)
                    {
                        ReconnectAsync(true);
                        return;
                    }
                    string raw = Http("/window/toggle", "POST", "{}");
                    Dictionary<string, object> resp = Json(raw);
                    bool nowVis = resp != null && GetBool(resp, "windowVisible", true);
                    lock (StateLock) { snapshot.WindowVisible = nowVis; snapshot.Minimized = false; }
                    UpdateTrayVisuals("connected");
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void ShowVirtualDesktopAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool needReconnect = false;
                    lock (StateLock) { needReconnect = !snapshot.Reachable || snapshot.State == "disconnected"; }
                    if (needReconnect)
                    {
                        ReconnectAsync(true);
                        return;
                    }
                    Http("/window/show", "POST", "{}");
                    lock (StateLock) { snapshot.WindowVisible = true; snapshot.Minimized = false; }
                    UpdateTrayVisuals("connected");
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void HideVirtualDesktopAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Http("/window/hide", "POST", "{}");
                    lock (StateLock) { snapshot.WindowVisible = false; }
                    UpdateTrayVisuals("connected");
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void ToggleTopMostAsync(bool enabled)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    settings.AlwaysOnTop = enabled;
                    SaveSettings();
                    Http("/window/topmost", "POST", "{\"enabled\":" + (enabled ? "true" : "false") + "}");
                    lock (StateLock) { snapshot.AlwaysOnTop = enabled; }
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void ToggleFullscreenAsync(bool enabled)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Http("/window/fullscreen", "POST", "{\"enabled\":" + (enabled ? "true" : "false") + "}");
                    lock (StateLock) { snapshot.Fullscreen = enabled; }
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void OpenResolutionDialogAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Http("/dialog/resolution", "POST", "{}"); }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void PushHostSettingsAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var d = new Dictionary<string, object>();
                    d["autoResizeWithWindow"] = settings.AutoResizeWithWindow;
                    d["closeToTray"] = settings.CloseToTray;
                    d["minimizeToTray"] = settings.MinimizeToTray;
                    d["disableClipboardSync"] = settings.DisableClipboardSync;
                    d["alwaysOnTop"] = settings.AlwaysOnTop;
                    Http("/settings", "POST", ToJson(d));
                }
                catch (Exception ex) { Log("PushHostSettings EX: " + ex.Message); }
            });
        }

        private static void ApplyResolutionAsync(int w, int h, int dpi, bool adjustWindow)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var d = new Dictionary<string, object>();
                    d["width"] = w;
                    d["height"] = h;
                    d["dpiScale"] = dpi;
                    d["adjustWindow"] = adjustWindow;
                    string raw = Http("/resize", "POST", ToJson(d));
                    Dictionary<string, object> resp = Json(raw);
                    if (resp == null || !GetBool(resp, "ok", false))
                    {
                        throw new Exception(resp != null ? GetStr(resp, "reply") : raw);
                    }
                    int aw = GetInt(resp, "width", w);
                    int ah = GetInt(resp, "height", h);
                    int adpi = GetInt(resp, "dpiScale", dpi);
                    settings.Width = aw;
                    settings.Height = ah;
                    settings.DpiScale = adpi;
                    SaveSettings();
                    lock (StateLock)
                    {
                        snapshot.Width = aw;
                        snapshot.Height = ah;
                        snapshot.DpiScale = adpi;
                    }
                    UpdateTrayVisuals("connected");
                    ShowBalloon("分辨率已修改为 " + aw + "×" + ah + (adpi != 100 ? ("（DPI " + adpi + "%）") : ""));
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void MatchWindowResolutionAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string raw = Http("/resize", "POST", "{\"matchWindow\":true}");
                    Dictionary<string, object> resp = Json(raw);
                    if (resp == null || !GetBool(resp, "ok", false))
                    {
                        throw new Exception(resp != null ? GetStr(resp, "reply") : raw);
                    }
                    int aw = GetInt(resp, "width", settings.Width);
                    int ah = GetInt(resp, "height", settings.Height);
                    settings.Width = aw;
                    settings.Height = ah;
                    SaveSettings();
                    lock (StateLock) { snapshot.Width = aw; snapshot.Height = ah; }
                    UpdateTrayVisuals("connected");
                    ShowBalloon("虚拟桌面分辨率已匹配当前窗口：" + aw + "×" + ah);
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void ApplyScaleAsync(int percent)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string raw = Http("/window/scale", "POST", "{\"percent\":" + percent + "}");
                    Dictionary<string, object> resp = Json(raw);
                    if (resp == null || !GetBool(resp, "ok", false))
                    {
                        throw new Exception(resp != null ? GetStr(resp, "reply") : raw);
                    }
                    ShowBalloon("窗口显示缩放已调整为 " + percent + "%");
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void ReconnectAsync() { ReconnectAsync(true); }

        private static void ReconnectAsync(bool showAfterConnect)
        {
            if (reconnecting) return;
            reconnecting = true;
            UpdateTrayVisuals("connecting");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool hostAlive = false;
                    try
                    {
                        Dictionary<string, object> st = Json(HttpPort(hostPort, "/status", "GET", null, 1200));
                        hostAlive = (st != null);
                    }
                    catch { hostAlive = false; }

                    if (hostAlive)
                    {
                        Http("/reconnect", "POST", "{}");
                        DateTime dl = DateTime.UtcNow.AddSeconds(25);
                        while (DateTime.UtcNow < dl)
                        {
                            Thread.Sleep(300);
                            try
                            {
                                Dictionary<string, object> d = Json(HttpPort(hostPort, "/status", "GET", null, 1500));
                                if (d != null && GetBool(d, "guiReady", false))
                                {
                                    ApplySnapshotFromDict(d);
                                    if (showAfterConnect) Http("/window/show", "POST", "{}");
                                    UpdateTrayVisuals("connected");
                                    ShowBalloon("已重新连接到虚拟桌面。");
                                    return;
                                }
                            }
                            catch { }
                        }
                        // Fallback: stop stuck host and start a fresh one
                        Log("in-place reconnect timed out; restarting host cleanly");
                        try { HttpPort(hostPort, "/stop", "POST", "{}", 1500); } catch { }
                        Thread.Sleep(800);
                    }

                    StartHostAndConnect(null, !showAfterConnect);
                    UpdateTrayVisuals("connected");
                    ShowBalloon("已重新启动并连接到虚拟桌面。");
                }
                catch (Exception ex)
                {
                    UpdateTrayVisuals("disconnected");
                    ShowError(ex);
                }
                finally { reconnecting = false; }
            });
        }

        private static void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume || exiting) return;
            Log("system resumed from sleep; checking virtual desktop health");
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(2500);
                if (exiting || reconnecting || hostPort <= 0) return;
                bool healthy = false;
                try
                {
                    Dictionary<string, object> d = Json(HttpPort(hostPort, "/status", "GET", null, 2000));
                    healthy = (d != null && GetStr(d, "state") == "connected" && GetInt(d, "sessionId", -1) >= 0);
                }
                catch { healthy = false; }
                if (!healthy)
                {
                    Log("host disconnected after resume; auto-reconnecting in background");
                    ReconnectAsync(false);
                }
            });
        }

        private static void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Log("Windows session ending (" + e.Reason + "); cleaning up tray & host");
            CleanupAndExit(true);
        }

        private static void ShowBalloon(string text) { ShowBalloon(text, ToolTipIcon.Info); }

        private static void ShowBalloon(string text, ToolTipIcon icon)
        {
            InvokeOnUi(delegate
            {
                try { if (tray != null && tray.Visible) tray.ShowBalloonTip(3000, "智境桌面", text, icon); } catch { }
            });
        }

        private static void ShowError(Exception ex)
        {
            Log("action error: " + ex.ToString());
            ShowBalloon("操作失败：" + ex.Message, ToolTipIcon.Error);
        }

        private static string FindDshExe()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("DeepSeek Harness"))
                {
                    try
                    {
                        string f = p.MainModule.FileName;
                        if (File.Exists(f)) return f;
                    }
                    catch { }
                }
            }
            catch { }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] candidates = new string[]
            {
                Path.Combine(local, "Programs\\DeepSeek Harness\\DeepSeek Harness.exe"),
                Path.Combine(pf, "DeepSeek Harness\\DeepSeek Harness.exe")
            };
            foreach (string c in candidates) if (File.Exists(c)) return c;
            return null;
        }

        private static string GetEffectiveBrowserProfileDir()
        {
            if (!string.IsNullOrEmpty(settings.BrowserProfileDir)) return settings.BrowserProfileDir;
            string bp = GetEffectiveBrowserPath();
            string key = !string.IsNullOrEmpty(bp) ? Path.GetFileNameWithoutExtension(bp).ToLowerInvariant() : "browser";
            if (string.IsNullOrEmpty(key)) key = "browser";
            return Path.Combine(Path.Combine(dataDir, "browser-profiles"), key);
        }

        private static List<BrowserChoice> DetectInstalledBrowsers()
        {
            if (cachedBrowsers != null && (DateTime.UtcNow - cachedBrowsersAt).TotalSeconds < 60)
                return cachedBrowsers;

            var list = new List<BrowserChoice>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            string[][] pairs = new string[][]
            {
                new string[] { "Google Chrome", Path.Combine(pf ?? "", "Google\\Chrome\\Application\\chrome.exe") },
                new string[] { "Google Chrome (x86)", Path.Combine(pf86 ?? "", "Google\\Chrome\\Application\\chrome.exe") },
                new string[] { "Google Chrome (用户目录)", Path.Combine(la ?? "", "Google\\Chrome\\Application\\chrome.exe") },
                new string[] { "ego 浏览器 (lite)", Path.Combine(pf ?? "", "Citro Labs\\ego lite\\Application\\ego.exe") },
                new string[] { "ego 浏览器 (用户目录)", Path.Combine(la ?? "", "Citro Labs\\ego lite\\Application\\ego.exe") },
                new string[] { "Microsoft Edge", Path.Combine(pf86 ?? "", "Microsoft\\Edge\\Application\\msedge.exe") },
                new string[] { "Microsoft Edge", Path.Combine(pf ?? "", "Microsoft\\Edge\\Application\\msedge.exe") },
                new string[] { "Brave 浏览器", Path.Combine(pf ?? "", "BraveSoftware\\Brave-Browser\\Application\\brave.exe") },
                new string[] { "Mozilla Firefox", Path.Combine(pf ?? "", "Mozilla Firefox\\firefox.exe") }
            };

            foreach (string[] p in pairs)
            {
                if (!string.IsNullOrEmpty(p[1]) && File.Exists(p[1]) && seen.Add(p[1]))
                {
                    list.Add(new BrowserChoice(p[0], p[1]));
                }
            }

            if (!string.IsNullOrEmpty(settings.BrowserPath) && File.Exists(settings.BrowserPath) && seen.Add(settings.BrowserPath))
            {
                list.Add(new BrowserChoice("自定义 (" + Path.GetFileName(settings.BrowserPath) + ")", settings.BrowserPath));
            }
            cachedBrowsers = list;
            cachedBrowsersAt = DateTime.UtcNow;
            return list;
        }

        private static string GetEffectiveBrowserPath()
        {
            if (!string.IsNullOrEmpty(settings.BrowserPath) && File.Exists(settings.BrowserPath)) return settings.BrowserPath;
            List<BrowserChoice> all = DetectInstalledBrowsers();
            return all.Count > 0 ? all[0].Path : "";
        }

        private static string GetEffectiveMainDesktopBrowserPath()
        {
            if (!string.IsNullOrEmpty(settings.MainDesktopBrowserPath) && File.Exists(settings.MainDesktopBrowserPath))
                return settings.MainDesktopBrowserPath;
            List<BrowserChoice> all = DetectInstalledBrowsers();
            foreach (BrowserChoice bc in all)
            {
                if (Path.GetFileName(bc.Path).ToLowerInvariant().Contains("ego")) return bc.Path;
            }
            return all.Count > 0 ? all[0].Path : "";
        }

        private static bool IsSmartBrowserDefault()
        {
            try
            {
                string[] keys = new string[]
                {
                    "Software\\Microsoft\\Windows\\Shell\\Associations\\UrlAssociations\\https\\UserChoiceLatest\\ProgId",
                    "Software\\Microsoft\\Windows\\Shell\\Associations\\UrlAssociations\\https\\UserChoice"
                };
                foreach (string kp in keys)
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(kp, false))
                    {
                        if (k == null) continue;
                        string v = Convert.ToString(k.GetValue("ProgId"));
                        if (!string.IsNullOrEmpty(v)) return v.Equals("DSHSmartBrowserHTML", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch { }
            return false;
        }

        private static void RegisterAndOpenDefaultApps()
        {
            try
            {
                SaveSettings();
                string vdBrowser = Path.Combine(appDir, "VDBrowser.exe");
                if (!File.Exists(vdBrowser)) throw new Exception("找不到 " + vdBrowser);
                Process p = Process.Start(new ProcessStartInfo(vdBrowser, "--register") { UseShellExecute = false, CreateNoWindow = true });
                if (p != null) p.WaitForExit(4000);
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                ShowBalloon("已注册「智境智能浏览器」。请在打开的 Windows「默认应用」中搜索并点击「智境智能浏览器」→「设为默认值」即可生效。");
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static void UnregisterSmartBrowser()
        {
            try
            {
                string vdBrowser = Path.Combine(appDir, "VDBrowser.exe");
                if (File.Exists(vdBrowser))
                {
                    Process p = Process.Start(new ProcessStartInfo(vdBrowser, "--unregister") { UseShellExecute = false, CreateNoWindow = true });
                    if (p != null) p.WaitForExit(4000);
                }
                ShowBalloon("已取消注册「智境智能浏览器」。如需恢复默认浏览器，请在 Windows 默认应用中重新选择原浏览器。");
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static void PickCustomBrowserExe()
        {
            try
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "选择虚拟桌面专用浏览器可执行文件";
                    ofd.Filter = "可执行程序 (*.exe)|*.exe|所有文件 (*.*)|*.*";
                    ofd.CheckFileExists = true;
                    if (ofd.ShowDialog() == DialogResult.OK && File.Exists(ofd.FileName))
                    {
                        settings.BrowserPath = ofd.FileName;
                        cachedBrowsers = null;
                        SaveSettings();
                        ShowBalloon("已设置独立浏览器：" + Path.GetFileName(ofd.FileName));
                    }
                }
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static void CreateDesktopBrowserShortcut()
        {
            try
            {
                SaveSettings();
                string browserExe = GetEffectiveBrowserPath();
                if (string.IsNullOrEmpty(browserExe) || !File.Exists(browserExe))
                    throw new Exception("未检测到可用的浏览器，请先在「选择浏览器程序」中指定。");
                string profileDir = GetEffectiveBrowserProfileDir();
                try { Directory.CreateDirectory(profileDir); } catch { }

                string exeName = Path.GetFileName(browserExe).ToLowerInvariant();
                string args;
                if (exeName.Contains("firefox"))
                    args = "-no-remote -profile \"" + profileDir + "\"";
                else if (exeName.Contains("ego"))
                    args = "--user-data-dir=\"" + profileDir + "\" --ego-server-name=dsh-vd --no-first-run --no-default-browser-check --new-window";
                else
                    args = "--user-data-dir=\"" + profileDir + "\" --no-first-run --no-default-browser-check --new-window";

                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnkPath = Path.Combine(desktop, "智境独立浏览器.lnk");

                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { browserExe });
                st.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { args });
                st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(browserExe) });
                st.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { browserExe + ",0" });
                st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "打开独立用户目录浏览器（不与主桌面浏览器冲突）" });
                st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);

                ShowBalloon("已在桌面创建「智境独立浏览器」快捷方式（直接指向已签名浏览器 + 独立配置目录，零弹窗）。");
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static void ResetBrowserProfile()
        {
            string dir = GetEffectiveBrowserProfileDir();
            DialogResult dr = MessageBox.Show(
                "确定要清空虚拟桌面独立浏览器的所有缓存、Cookie 和登录状态吗？\n\n目录：" + dir + "\n（不影响主桌面正常浏览器的数据）",
                "清空独立浏览器数据", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                ShowBalloon("已清空独立浏览器数据目录。");
            }
            catch (Exception ex)
            {
                ShowBalloon("部分文件正在使用中，请先关闭虚拟桌面内的独立浏览器后重试：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        private static void OpenIsolatedBrowserAsync() { OpenIsolatedBrowserAsync("", ""); }

        private static void OpenIsolatedBrowserAsync(string overrideBrowserPath, string displayName)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    SaveSettings();
                    var req = new Dictionary<string, object>();
                    if (!string.IsNullOrEmpty(overrideBrowserPath)) req["browserPath"] = overrideBrowserPath;
                    string raw = Http("/launch/browser", "POST", ToJson(req));
                    Dictionary<string, object> resp = Json(raw);
                    if (resp == null || !GetBool(resp, "ok", false))
                    {
                        throw new Exception(resp != null ? GetStr(resp, "reply") : raw);
                    }
                    string label = string.IsNullOrEmpty(displayName) ? "独立浏览器" : ("独立 " + displayName);
                    ShowBalloon("正在虚拟桌面中启动" + label + "（隔离配置目录）…");
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void OpenClashPanelAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string raw = Http("/launch/clash-panel", "POST", "{}");
                    Dictionary<string, object> resp = Json(raw);
                    if (resp == null || !GetBool(resp, "ok", false))
                    {
                        throw new Exception(resp != null ? GetStr(resp, "reply") : raw);
                    }
                    ShowBalloon("正在虚拟桌面独立浏览器中打开 Clash 代理控制面板（与主桌面实时同步）…");
                }
                catch (Exception ex) { ShowError(ex); }
            });
        }

        private static void OpenDshInVirtualDesktop()
        {
            try
            {
                string exe = FindDshExe();
                if (exe == null) throw new Exception("没有找到 DeepSeek Harness.exe");
                string vdUserData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dsh-desktop-vd");
                string browserExe = GetEffectiveBrowserPath();
                string browserProfile = GetEffectiveBrowserProfileDir();
                try { Directory.CreateDirectory(browserProfile); } catch { }

                // Write a clean launcher batch in %TEMP% (pure ASCII path) so DSH inherits isolated browser env vars and needs zero clipboard
                string batPath = Path.Combine(Path.GetTempPath(), "dsh-vd-dsh.cmd");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("set \"DSH_VIRTUAL_DESKTOP=1\"");
                if (!string.IsNullOrEmpty(browserExe)) sb.AppendLine("set \"DSH_VD_BROWSER_EXE=" + browserExe + "\"");
                sb.AppendLine("set \"DSH_VD_BROWSER_PROFILE=" + browserProfile + "\"");
                sb.AppendLine("set \"CHROME_USER_DATA_DIR=" + browserProfile + "\"");
                sb.AppendLine("start \"\" \"" + exe + "\" --user-data-dir=\"" + vdUserData + "\"");
                File.WriteAllText(batPath, sb.ToString(), new UTF8Encoding(false));

                var req = new Dictionary<string, object>();
                req["command"] = batPath;
                string raw = Http("/launch/cmd", "POST", ToJson(req));
                Dictionary<string, object> resp = Json(raw);
                if (resp == null || !GetBool(resp, "ok", false))
                {
                    throw new Exception(resp != null ? GetStr(resp, "reply") : raw);
                }
                Log("requested DSH via zero-clipboard launcher bat=" + batPath);
                ShowBalloon("正在虚拟桌面中启动 DSH（已绑定独立浏览器配置）…");
            }
            catch (Exception ex) { ShowError(ex); }
        }

        private static void ExitApp()
        {
            CleanupAndExit(true);
        }

        private static void CleanupAndExit(bool stopHost)
        {
            if (exiting) return;
            exiting = true;
            try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
            try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
            try { if (hotkeyWindow != null) { hotkeyWindow.Dispose(); hotkeyWindow = null; } } catch { }
            if (stopHost && hostPort > 0)
            {
                try { HttpPort(hostPort, "/stop", "POST", "{}", 2000); } catch { }
            }
            try { if (trayMenu != null) { DisposeMenuItems(trayMenu.Items); trayMenu.Dispose(); trayMenu = null; } } catch { }
            try { if (trayFontRegular != null) { trayFontRegular.Dispose(); trayFontRegular = null; } } catch { }
            try { if (trayFontBold != null) { trayFontBold.Dispose(); trayFontBold = null; } } catch { }
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; } } catch { }
            foreach (IntPtr h in createdHicons) { try { DestroyIcon(h); } catch { } }
            createdHicons.Clear();
            try { if (instanceMutex != null) { instanceMutex.ReleaseMutex(); instanceMutex.Dispose(); instanceMutex = null; } } catch { }
            try { Application.Exit(); } catch { }
        }
    }
}
