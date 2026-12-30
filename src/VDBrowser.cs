using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("智境智能浏览器")]
[assembly: AssemblyDescription("智境桌面 (AgentDesk) — 主/智境桌面会话感知智能浏览器路由")]
[assembly: AssemblyProduct("智境桌面")]
[assembly: AssemblyVersion("2.1.0.0")]

namespace DshVdBrowser
{
    internal static class Program
    {
        private const string CLIENT_KEY_NAME = "DSHSmartBrowser";
        private const string PROG_ID = "DSHSmartBrowserHTML";
        private const string DISPLAY_NAME = "智境智能浏览器 (主/智境桌面自动分流)";

        [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private static string Quote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "\"\"";
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        private static string ResolveDataDir(string appDir)
        {
            string localData = Path.Combine(appDir, "data");
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(la)) la = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            string appData = string.IsNullOrEmpty(la) ? localData : Path.Combine(la, "DSH Virtual Desktop");

            if (File.Exists(Path.Combine(localData, "settings.json"))) return localData;
            if (File.Exists(Path.Combine(appData, "settings.json"))) return appData;

            try
            {
                Directory.CreateDirectory(localData);
                string probe = Path.Combine(localData, ".bprobe");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return localData;
            }
            catch { }

            try { Directory.CreateDirectory(appData); return appData; } catch { }
            return appDir;
        }

        private static Dictionary<string, object> LoadSettings(string dataDir)
        {
            try
            {
                string f = Path.Combine(dataDir, "settings.json");
                if (File.Exists(f))
                {
                    var ser = new JavaScriptSerializer();
                    return ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(f, Encoding.UTF8));
                }
            }
            catch { }
            return new Dictionary<string, object>();
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToString(d[k]).Trim(); } catch { }
            return "";
        }

        private static string FindRegAppPath(string exeName)
        {
            RegistryKey[] roots = new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser };
            foreach (RegistryKey root in roots)
            {
                try
                {
                    using (RegistryKey k = root.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\" + exeName, false))
                    {
                        if (k == null) continue;
                        string v = Convert.ToString(k.GetValue(null));
                        if (!string.IsNullOrEmpty(v))
                        {
                            v = v.Trim().Trim('"');
                            if (File.Exists(v)) return v;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private static string DetectBrowser(bool preferEgo, bool skipEgo)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            List<string> candidates = new List<string>();
            if (preferEgo && !skipEgo)
            {
                if (!string.IsNullOrEmpty(pf)) candidates.Add(Path.Combine(pf, "Citro Labs\\ego lite\\Application\\ego.exe"));
                if (!string.IsNullOrEmpty(la)) candidates.Add(Path.Combine(la, "Citro Labs\\ego lite\\Application\\ego.exe"));
            }
            if (!string.IsNullOrEmpty(pf))
            {
                candidates.Add(Path.Combine(pf, "Google\\Chrome\\Application\\chrome.exe"));
                candidates.Add(Path.Combine(pf, "Microsoft\\Edge\\Application\\msedge.exe"));
                if (!preferEgo && !skipEgo) candidates.Add(Path.Combine(pf, "Citro Labs\\ego lite\\Application\\ego.exe"));
                candidates.Add(Path.Combine(pf, "BraveSoftware\\Brave-Browser\\Application\\brave.exe"));
                candidates.Add(Path.Combine(pf, "Mozilla Firefox\\firefox.exe"));
            }
            if (!string.IsNullOrEmpty(pf86))
            {
                candidates.Add(Path.Combine(pf86, "Google\\Chrome\\Application\\chrome.exe"));
                candidates.Add(Path.Combine(pf86, "Microsoft\\Edge\\Application\\msedge.exe"));
                candidates.Add(Path.Combine(pf86, "Mozilla Firefox\\firefox.exe"));
            }
            if (!string.IsNullOrEmpty(la))
            {
                candidates.Add(Path.Combine(la, "Google\\Chrome\\Application\\chrome.exe"));
                candidates.Add(Path.Combine(la, "Microsoft\\Edge\\Application\\msedge.exe"));
                if (!preferEgo && !skipEgo) candidates.Add(Path.Combine(la, "Citro Labs\\ego lite\\Application\\ego.exe"));
                candidates.Add(Path.Combine(la, "BraveSoftware\\Brave-Browser\\Application\\brave.exe"));
            }

            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c;
            }

            string[] regNames = new string[] { "chrome.exe", "msedge.exe", "brave.exe", "firefox.exe" };
            foreach (string r in regNames)
            {
                string found = FindRegAppPath(r);
                if (!string.IsNullOrEmpty(found)) return found;
            }
            return null;
        }

        private static bool IsChildSession()
        {
            try
            {
                int mySid = Process.GetCurrentProcess().SessionId;
                int consoleSid = (int)WTSGetActiveConsoleSessionId();
                return (consoleSid >= 0 && mySid != consoleSid);
            }
            catch { return false; }
        }

        private static void RegisterSmartBrowser()
        {
            string exe = Application.ExecutablePath;
            string routeCmd = Quote(exe) + " --route \"%1\"";
            string openCmd = Quote(exe) + " --route";
            string iconLoc = exe + ",0";

            // 1) ProgID under HKCU\Software\Classes\DSHSmartBrowserHTML
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey("Software\\Classes\\" + PROG_ID))
            {
                k.SetValue("", DISPLAY_NAME);
                k.SetValue("FriendlyTypeName", DISPLAY_NAME);
                using (RegistryKey di = k.CreateSubKey("DefaultIcon")) di.SetValue("", iconLoc);
                using (RegistryKey app = k.CreateSubKey("Application"))
                {
                    app.SetValue("ApplicationName", DISPLAY_NAME);
                    app.SetValue("ApplicationDescription", "主桌面使用原主用浏览器（如 ego），虚拟桌面自动使用独立目录浏览器，互不串窗口");
                    app.SetValue("ApplicationIcon", iconLoc);
                }
                using (RegistryKey cmd = k.CreateSubKey("shell\\open\\command"))
                {
                    cmd.SetValue("", routeCmd);
                }
            }

            // 2) Client registration under HKCU\Software\Clients\StartMenuInternet\DSHSmartBrowser
            string clientPath = "Software\\Clients\\StartMenuInternet\\" + CLIENT_KEY_NAME;
            using (RegistryKey c = Registry.CurrentUser.CreateSubKey(clientPath))
            {
                c.SetValue("", DISPLAY_NAME);
                using (RegistryKey di = c.CreateSubKey("DefaultIcon")) di.SetValue("", iconLoc);
                using (RegistryKey cmd = c.CreateSubKey("shell\\open\\command")) cmd.SetValue("", openCmd);
                using (RegistryKey cap = c.CreateSubKey("Capabilities"))
                {
                    cap.SetValue("ApplicationName", DISPLAY_NAME);
                    cap.SetValue("ApplicationDescription", "在主桌面用您的主用浏览器打开链接，在虚拟桌面中自动改用独立隔离浏览器，防止链接串回主桌面。");
                    cap.SetValue("ApplicationIcon", iconLoc);
                    using (RegistryKey urls = cap.CreateSubKey("URLAssociations"))
                    {
                        urls.SetValue("http", PROG_ID);
                        urls.SetValue("https", PROG_ID);
                    }
                    using (RegistryKey exts = cap.CreateSubKey("FileAssociations"))
                    {
                        exts.SetValue(".htm", PROG_ID);
                        exts.SetValue(".html", PROG_ID);
                    }
                    using (RegistryKey sm = cap.CreateSubKey("Startmenu"))
                    {
                        sm.SetValue("StartMenuInternet", CLIENT_KEY_NAME);
                    }
                }
            }

            // 3) RegisteredApplications pointer
            using (RegistryKey reg = Registry.CurrentUser.CreateSubKey("Software\\RegisteredApplications"))
            {
                reg.SetValue(CLIENT_KEY_NAME, clientPath + "\\Capabilities");
            }

            try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        private static void UnregisterSmartBrowser()
        {
            try
            {
                using (RegistryKey reg = Registry.CurrentUser.OpenSubKey("Software\\RegisteredApplications", true))
                {
                    if (reg != null) reg.DeleteValue(CLIENT_KEY_NAME, false);
                }
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree("Software\\Clients\\StartMenuInternet\\" + CLIENT_KEY_NAME, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree("Software\\Classes\\" + PROG_ID, false); } catch { }
            try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        private static void LaunchMainDesktopBrowser(Dictionary<string, object> cfg, List<string> passArgs)
        {
            string mainExe = GetStr(cfg, "mainDesktopBrowserPath");
            if (string.IsNullOrEmpty(mainExe) || !File.Exists(mainExe))
            {
                mainExe = DetectBrowser(true, false);
            }
            if (string.IsNullOrEmpty(mainExe) || !File.Exists(mainExe))
            {
                MessageBox.Show("未检测到主桌面浏览器，请在「智境桌面」托盘菜单中指定。",
                    DISPLAY_NAME, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string exeName = Path.GetFileName(mainExe).ToLowerInvariant();
            StringBuilder sb = new StringBuilder();
            if (passArgs.Count == 1 && !exeName.Contains("firefox"))
            {
                // Chromium's --single-argument takes the remainder of the command line verbatim
                // without stripping quotes (matches Chrome/ego registry: `--single-argument %1`).
                string singleArg = passArgs[0].Replace("\r", "").Replace("\n", "").Trim();
                if (singleArg.Length >= 2 && singleArg.StartsWith("\"") && singleArg.EndsWith("\""))
                {
                    singleArg = singleArg.Substring(1, singleArg.Length - 2);
                }
                sb.Append("--single-argument ").Append(singleArg);
            }
            else
            {
                foreach (string a in passArgs)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(Quote(a));
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = mainExe;
            psi.Arguments = sb.ToString();
            psi.WorkingDirectory = Path.GetDirectoryName(mainExe);
            psi.UseShellExecute = false;
            Process.Start(psi);
        }

        private static bool StartBrowserProcess(string browserExe, string dataDir, Dictionary<string, object> cfg, List<string> passArgs, bool checkImmediateCrash)
        {
            string exeKey = Path.GetFileNameWithoutExtension(browserExe).ToLowerInvariant();
            if (string.IsNullOrEmpty(exeKey)) exeKey = "browser";

            string profileDir = GetStr(cfg, "browserProfileDir");
            if (string.IsNullOrEmpty(profileDir))
            {
                profileDir = Path.Combine(Path.Combine(dataDir, "browser-profiles"), exeKey);
            }
            try { Directory.CreateDirectory(profileDir); } catch { }

            string exeName = Path.GetFileName(browserExe).ToLowerInvariant();
            StringBuilder sb = new StringBuilder();
            if (exeName.Contains("firefox"))
            {
                sb.Append("-no-remote -profile ").Append(Quote(profileDir));
            }
            else if (exeName.Contains("ego"))
            {
                sb.Append("--user-data-dir=").Append(Quote(profileDir));
                sb.Append(" --ego-server-name=dsh-vd --no-first-run --no-default-browser-check");
            }
            else
            {
                sb.Append("--user-data-dir=").Append(Quote(profileDir));
                sb.Append(" --no-first-run --no-default-browser-check");
            }

            if (passArgs.Count == 0)
            {
                sb.Append(" --new-window");
            }
            else
            {
                foreach (string a in passArgs)
                {
                    if (!string.IsNullOrEmpty(a)) sb.Append(' ').Append(Quote(a));
                }
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = browserExe;
            psi.Arguments = sb.ToString();
            psi.WorkingDirectory = Path.GetDirectoryName(browserExe);
            psi.UseShellExecute = false;
            Process proc = Process.Start(psi);
            if (checkImmediateCrash && proc != null)
            {
                // If an existing browser instance already owns this profile, exit code is 0 (IPC handoff = success!).
                // Only treat non-zero quick exit (e.g. -1) as a launch failure so we can fall back cleanly.
                if (proc.WaitForExit(1500) && proc.ExitCode != 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static void LaunchIsolatedVdBrowser(string dataDir, Dictionary<string, object> cfg, List<string> passArgs, bool inChild)
        {
            string browserExe = GetStr(cfg, "browserPath");
            if (string.IsNullOrEmpty(browserExe) || !File.Exists(browserExe))
            {
                // Default to ego first if installed (user's primary browser), else Chrome/Edge
                browserExe = DetectBrowser(true, false);
            }
            if (string.IsNullOrEmpty(browserExe) || !File.Exists(browserExe))
            {
                MessageBox.Show("未检测到可用的虚拟桌面独立浏览器（ego / Chrome / Edge / Brave / Firefox）。\n请在「智境桌面」托盘菜单 → 独立浏览器 中手动指定浏览器路径。",
                    "智境独立浏览器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            bool isEgo = Path.GetFileName(browserExe).ToLowerInvariant().Contains("ego");
            bool started = StartBrowserProcess(browserExe, dataDir, cfg, passArgs, inChild && isEgo);
            if (!started && inChild && isEgo)
            {
                // On freshly booted child sessions, ego may exit once during early logon; retry ego cleanly instead of switching to Chrome
                System.Threading.Thread.Sleep(1500);
                started = StartBrowserProcess(browserExe, dataDir, cfg, passArgs, true);
                if (!started)
                {
                    MessageBox.Show("虚拟桌面内启动 ego 浏览器失败（请确认主桌面未占用或稍后重试）。",
                        "智境独立浏览器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                bool routeMode = false;
                bool doRegister = false;
                bool doUnregister = false;
                bool dryRunRoute = false;
                List<string> passArgs = new List<string>();

                foreach (string a in args)
                {
                    if (a == "--route") routeMode = true;
                    else if (a == "--register") doRegister = true;
                    else if (a == "--unregister") doUnregister = true;
                    else if (a == "--dry-run") dryRunRoute = true;
                    else if (!string.IsNullOrEmpty(a)) passArgs.Add(a);
                }

                if (doRegister)
                {
                    RegisterSmartBrowser();
                    return;
                }
                if (doUnregister)
                {
                    UnregisterSmartBrowser();
                    return;
                }

                string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                string dataDir = ResolveDataDir(appDir);
                Dictionary<string, object> cfg = LoadSettings(dataDir);

                bool inChild = IsChildSession();

                if (dryRunRoute)
                {
                    string target = inChild ? "VIRTUAL_ISOLATED" : "MAIN_DESKTOP";
                    File.WriteAllText(Path.Combine(dataDir, "last-route-test.txt"),
                        "session=" + Process.GetCurrentProcess().SessionId + " console=" + WTSGetActiveConsoleSessionId() + " target=" + target + " args=" + string.Join(" ", passArgs));
                    return;
                }

                if (routeMode && !inChild)
                {
                    // Main desktop: forward seamlessly to the user's primary browser (e.g. ego lite)
                    LaunchMainDesktopBrowser(cfg, passArgs);
                }
                else
                {
                    // Virtual desktop (or explicit direct invocation): open isolated virtual-desktop browser
                    LaunchIsolatedVdBrowser(dataDir, cfg, passArgs, inChild);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动浏览器失败：\n" + ex.Message, "智境智能浏览器",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
