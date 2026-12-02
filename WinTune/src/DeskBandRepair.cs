using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace WinTune
{
    /// <summary>
    /// 任务栏 DeskBand 的开机自愈。
    /// 只处理“缺文件、缺启动项、守卫没起来”这三类可逆问题；
    /// 不杀 Explorer、不覆盖正在使用的 DLL，避免为了修挂件把桌面弄崩。
    /// </summary>
    public static class DeskBandRepair
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string BandDirName = "MiniMonitorDeskBand";
        private const string DllName = "MiniMonitorDeskBand.dll";
        private const string HostName = "MiniMonitorDeskBandHost.exe";
        private const string GuardName = "MiniMonitorBandGuard.exe";
        private const string DllResource = "WinTune.Band.dll";
        private const string HostResource = "WinTune.BandHost.exe";
        private const string GuardResource = "WinTune.BandGuard.exe";

        public static void Ensure()
        {
            try
            {
                string root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                string bandDir = Path.Combine(root, BandDirName);
                if (!Directory.Exists(bandDir)) Directory.CreateDirectory(bandDir);

                bool restored = false;
                restored |= Restore(bandDir, DllName, DllResource, 80000);
                restored |= Restore(bandDir, HostName, HostResource, 6000);
                restored |= Restore(bandDir, GuardName, GuardResource, 4000);

                if (restored) Log("missing band files restored");
                EnsureRun(bandDir);
                StartGuard(bandDir);
            }
            catch (Exception ex)
            {
                Log("repair error: " + ex.Message);
            }
        }

        private static bool Restore(string dir, string name, string resource, long minBytes)
        {
            string path = Path.Combine(dir, name);
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length >= minBytes) return false;

                Stream src = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
                if (src == null)
                {
                    Log("resource missing: " + resource);
                    return false;
                }

                string tmp = path + ".new";
                using (src)
                using (FileStream dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    src.CopyTo(dst);
                }

                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                Log("restored: " + name);
                return true;
            }
            catch (Exception ex)
            {
                Log("restore failed: " + name + " / " + ex.Message);
                return false;
            }
        }

        private static void EnsureRun(string bandDir)
        {
            string guard = Path.Combine(bandDir, GuardName);
            if (!File.Exists(guard)) return;

            try
            {
                bool disabled = false;
                using (RegistryKey settings = Registry.CurrentUser.OpenSubKey(@"Software\WinTune"))
                {
                    object v = settings == null ? null : settings.GetValue("DeskBandAutoStartDisabled");
                    disabled = v is int && (int)v == 1;
                }

                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (run == null) return;

                    if (disabled)
                    {
                        /* 用户在设置里明确关过开机自启：启动自愈可以修文件，但不能把自启重新打开。 */
                        run.DeleteValue("MiniMonitorBandGuard", false);
                        DeleteIfOurs(run, "MiniMonitor");
                        DeleteIfOurs(run, "MiniMonitorDeskBandHost");
                        return;
                    }

                    string desired = "\"" + guard + "\"";
                    string current = run.GetValue("MiniMonitorBandGuard") as string;
                    if (!string.Equals(current, desired, StringComparison.OrdinalIgnoreCase))
                    {
                        run.SetValue("MiniMonitorBandGuard", desired, RegistryValueKind.String);
                        Log("run key repaired");
                    }

                    DeleteIfOurs(run, "MiniMonitor");
                    DeleteIfOurs(run, "MiniMonitorDeskBandHost");
                }
            }
            catch (Exception ex)
            {
                Log("run key failed: " + ex.Message);
            }
        }

        private static void DeleteIfOurs(RegistryKey run, string name)
        {
            try
            {
                string value = run.GetValue(name) as string;
                if (string.IsNullOrEmpty(value)) return;
                if (value.IndexOf("MiniMonitor", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    run.DeleteValue(name, false);
                    Log("legacy run key removed: " + name);
                }
            }
            catch { }
        }

        private static void StartGuard(string bandDir)
        {
            try
            {
                if (Process.GetProcessesByName("MiniMonitorBandGuard").Length > 0) return;
                string guard = Path.Combine(bandDir, GuardName);
                if (!File.Exists(guard)) return;

                /* 用 explorer 代启，保持和 MiniMonitor 界面同权限；
                   守卫自己会在后台恢复 DeskBand，再拉起宿主。 */
                ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + guard + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = bandDir;
                Process.Start(psi);
                Log("guard started");
            }
            catch (Exception ex)
            {
                Log("guard start failed: " + ex.Message);
            }
        }

        private static void Log(string text)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTune");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "deskband-repair.log");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                {
                    try { File.Delete(path + ".old"); } catch { }
                    try { File.Move(path, path + ".old"); } catch { }
                }
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + text + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }
}
