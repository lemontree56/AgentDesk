using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("智境桌面 — 会话自启动分发")]
[assembly: AssemblyDescription("智境桌面 (AgentDesk) — 主桌面与智境桌面独立自启动调度器")]
[assembly: AssemblyProduct("智境桌面")]
[assembly: AssemblyVersion("2.1.0.0")]

namespace DshSessionStartup
{
    internal static class Program
    {
        [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();

        private static string appDir;
        private static string dataDir;
        private static string configPath;
        private static string logPath;

        private static void Log(string msg)
        {
            try
            {
                if (File.Exists(logPath) && new FileInfo(logPath).Length > 256 * 1024)
                {
                    string old = logPath + ".old";
                    try { if (File.Exists(old)) File.Delete(old); File.Move(logPath, old); } catch { }
                }
                bool isNew = !File.Exists(logPath);
                using (StreamWriter sw = new StreamWriter(new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(isNew)))
                {
                    sw.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [s=" + Process.GetCurrentProcess().SessionId + "] " + msg);
                }
            }
            catch { }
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

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            try { if (d != null && d.ContainsKey(k) && d[k] != null) return Convert.ToString(d[k]); } catch { }
            return "";
        }

        private static bool IsRunningInSession(string exePath, int sessionId)
        {
            try
            {
                string procName = Path.GetFileNameWithoutExtension(exePath);
                foreach (Process p in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        if (p.SessionId == sessionId) return true;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return false;
        }

        private static void LaunchEntry(Dictionary<string, object> entry, int mySessionId)
        {
            string name = GetStr(entry, "name");
            string exe = Environment.ExpandEnvironmentVariables(GetStr(entry, "exe").Trim());
            string args = Environment.ExpandEnvironmentVariables(GetStr(entry, "args").Trim());
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                Log("skip missing exe: " + name + " -> " + exe);
                return;
            }
            if (IsRunningInSession(exe, mySessionId))
            {
                Log("already running in session " + mySessionId + ": " + name);
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.UseShellExecute = false;

                if (entry.ContainsKey("env") && entry["env"] is Dictionary<string, object>)
                {
                    var envMap = (Dictionary<string, object>)entry["env"];
                    foreach (KeyValuePair<string, object> kv in envMap)
                    {
                        if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                        {
                            psi.EnvironmentVariables[kv.Key] = Environment.ExpandEnvironmentVariables(Convert.ToString(kv.Value));
                        }
                    }
                }

                Process.Start(psi);
                Log("launched " + name + " (" + exe + " " + args + ")");
            }
            catch (Exception ex)
            {
                Log("launch failed " + name + ": " + ex.Message);
            }
        }

        private static void SuppressInCurrentSession(List<string> procNames, int mySessionId)
        {
            if (procNames == null || procNames.Count == 0) return;
            // UWP StartupTasks (e.g. ControlCenter3 / SystrayComponent) can launch up to ~60-75s after logon;
            // poll lightly every 3s for 90s in THIS child session only (never touches Console Session 1).
            DateTime deadline = DateTime.UtcNow.AddSeconds(90);
            while (DateTime.UtcNow < deadline)
            {
                foreach (string rawName in procNames)
                {
                    if (string.IsNullOrEmpty(rawName)) continue;
                    string pn = rawName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        ? rawName.Substring(0, rawName.Length - 4)
                        : rawName;
                    try
                    {
                        foreach (Process p in Process.GetProcessesByName(pn))
                        {
                            try
                            {
                                if (p.SessionId == mySessionId)
                                {
                                    p.Kill();
                                    Log("suppressed in VD session " + mySessionId + ": " + pn + " (pid=" + p.Id + ")");
                                }
                            }
                            catch { }
                            finally { p.Dispose(); }
                        }
                    }
                    catch { }
                }
                Thread.Sleep(3000);
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            dataDir = Path.Combine(appDir, "data");
            try { Directory.CreateDirectory(dataDir); } catch { }
            configPath = Path.Combine(dataDir, "session-startup.json");
            logPath = Path.Combine(dataDir, "session-startup.log");

            int mySid = Process.GetCurrentProcess().SessionId;
            bool inChild = IsChildSession();

            // Direct wrapper modes: --main-only <exe> [args...] or --vd-only <exe> [args...]
            if (args.Length >= 2 && (args[0] == "--main-only" || args[0] == "--vd-only"))
            {
                bool mainOnly = (args[0] == "--main-only");
                string targetExe = Environment.ExpandEnvironmentVariables(args[1]);
                if (mainOnly && inChild)
                {
                    Log("skipped --main-only in VD: " + targetExe);
                    return;
                }
                if (!mainOnly && !inChild)
                {
                    Log("skipped --vd-only in main desktop: " + targetExe);
                    return;
                }
                if (!File.Exists(targetExe))
                {
                    Log("wrapper target missing: " + targetExe);
                    return;
                }
                StringBuilder sb = new StringBuilder();
                for (int i = 2; i < args.Length; i++)
                {
                    if (i > 2) sb.Append(' ');
                    string a = args[i];
                    sb.Append(a.Contains(" ") ? ("\"" + a.Replace("\"", "\\\"") + "\"") : a);
                }
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = targetExe;
                    psi.Arguments = sb.ToString();
                    psi.WorkingDirectory = Path.GetDirectoryName(targetExe);
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    Log("wrapper launched (" + args[0] + "): " + targetExe);
                }
                catch (Exception ex) { Log("wrapper launch EX: " + ex.Message); }
                return;
            }

            // Config-driven session startup mode
            if (!File.Exists(configPath))
            {
                Log("no config file: " + configPath);
                return;
            }

            Dictionary<string, object> cfg;
            try
            {
                var ser = new JavaScriptSerializer();
                cfg = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath, Encoding.UTF8));
            }
            catch (Exception ex)
            {
                Log("parse config EX: " + ex.Message);
                return;
            }
            if (cfg == null) return;

            string listKey = inChild ? "virtualDesktopOnly" : "mainDesktopOnly";
            Log("startup dispatch mode=" + listKey + " console=" + WTSGetActiveConsoleSessionId());

            if (inChild)
            {
                // Give child-session explorer/shell a moment to finish initializing taskbar & tray before launching GUI apps
                Thread.Sleep(3500);
            }

            if (cfg.ContainsKey(listKey) && cfg[listKey] is IEnumerable && !(cfg[listKey] is string))
            {
                foreach (object item in (IEnumerable)cfg[listKey])
                {
                    var d = item as Dictionary<string, object>;
                    if (d != null) LaunchEntry(d, mySid);
                }
            }

            if (inChild && cfg.ContainsKey("virtualDesktopSuppressProcesses") && cfg["virtualDesktopSuppressProcesses"] is IEnumerable && !(cfg["virtualDesktopSuppressProcesses"] is string))
            {
                var names = new List<string>();
                foreach (object item in (IEnumerable)cfg["virtualDesktopSuppressProcesses"])
                {
                    string s = Convert.ToString(item);
                    if (!string.IsNullOrEmpty(s)) names.Add(s.Trim());
                }
                SuppressInCurrentSession(names, mySid);
            }
        }
    }
}
