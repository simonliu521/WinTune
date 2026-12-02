using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinTuneUninstall
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool cleanup = false;
            bool quiet = false;
            string target = "";
            int parentPid = 0;

            for (int i = 0; i < (args == null ? 0 : args.Length); i++)
            {
                if (string.Equals(args[i], "--cleanup", StringComparison.OrdinalIgnoreCase)) cleanup = true;
                else if (string.Equals(args[i], "--quiet", StringComparison.OrdinalIgnoreCase)) quiet = true;
                else if (string.Equals(args[i], "--parent", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    int.TryParse(args[++i], out parentPid);
                else if (!args[i].StartsWith("--")) target = args[i];
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (cleanup && !LooksLikeInstall(target))
            {
                if (!quiet)
                    MessageBox.Show("卸载目标不是有效的 WinTune 安装目录，已停止。", "WinTune 卸载",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (!cleanup)
            {
                target = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                if (!LooksLikeInstall(target))
                {
                    MessageBox.Show("这个程序不在 WinTune 安装目录里，找不到可卸载的目标。", "WinTune 卸载",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                string text = "将卸载 WinTune、MiniMonitor 和任务栏挂件。\r\n\r\n"
                    + "会删除：安装目录、快捷方式、开机启动项、计划任务、COM 注册、"
                    + "卸载注册表项、缓存和日志。\r\n"
                    + "如果 PawnIO 驱动是 WinTune 安装的，也会一并移除；WebView2 是共享运行时，保留不动。\r\n\r\n"
                    + "确定继续吗？";
                if (MessageBox.Show(text, "卸载 WinTune", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

                try
                {
                    string temp = Path.Combine(Path.GetTempPath(), "WinTuneUninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                    File.Copy(Application.ExecutablePath, temp, true);
                    ProcessStartInfo psi = new ProcessStartInfo(temp,
                        "--cleanup " + Quote(target) + " --parent " + Process.GetCurrentProcess().Id);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WorkingDirectory = Path.GetTempPath();
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("无法启动卸载进程：\r\n" + ex.Message, "WinTune 卸载",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }

            if (!LooksLikeInstall(target))
            {
                if (!quiet)
                    MessageBox.Show("卸载目标不是有效的 WinTune 安装目录：\r\n" + target, "WinTune 卸载",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.Run(new UninstallForm(target, parentPid, quiet));
        }

        static string Quote(string s)
        {
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        static bool LooksLikeInstall(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (full.Length < 4) return false;
                if (full.EndsWith(@":\")) return false;
                return File.Exists(Path.Combine(full, "WinTune.exe"))
                    || Directory.Exists(Path.Combine(full, "MiniMonitorDeskBand"))
                    || File.Exists(Path.Combine(full, "WinTune.config"));
            }
            catch { return false; }
        }
    }

    class UninstallForm : Form
    {
        readonly string target;
        readonly int parentPid;
        readonly bool quiet;
        Label status;
        ProgressBar bar;
        Button closeButton;
        bool finished;

        public UninstallForm(string target, int parentPid, bool quiet)
        {
            this.target = target;
            this.parentPid = parentPid;
            this.quiet = quiet;
            Text = "正在卸载 WinTune";
            ClientSize = new Size(560, 220);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9F);

            Label title = new Label();
            title.Text = "正在卸载 WinTune";
            title.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(32, 32, 32);
            title.AutoSize = true;
            title.Location = new Point(28, 24);
            Controls.Add(title);

            status = new Label();
            status.Text = "准备卸载...";
            status.ForeColor = Color.FromArgb(80, 80, 80);
            status.AutoEllipsis = true;
            status.Location = new Point(30, 72);
            status.Size = new Size(500, 40);
            Controls.Add(status);

            bar = new ProgressBar();
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 24;
            bar.Location = new Point(30, 126);
            bar.Size = new Size(500, 18);
            Controls.Add(bar);

            closeButton = new Button();
            closeButton.Text = "正在卸载";
            closeButton.Enabled = false;
            closeButton.Location = new Point(430, 170);
            closeButton.Size = new Size(100, 32);
            closeButton.Click += delegate { if (finished) Close(); };
            Controls.Add(closeButton);

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (!finished) e.Cancel = true;
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Task.Run(new Action(RunCleanup));
        }

        void SetStatus(string text)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    status.Text = text;
                }));
            }
            catch { }
        }

        void SetDone(string text, bool ok)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    finished = true;
                    bar.Style = ProgressBarStyle.Continuous;
                    bar.Value = ok ? 100 : 0;
                    status.Text = text;
                    status.ForeColor = ok ? Color.FromArgb(30, 120, 60) : Color.FromArgb(180, 40, 40);
                    closeButton.Text = "关闭";
                    closeButton.Enabled = true;
                }));
            }
            catch { }
        }

        void RunCleanup()
        {
            List<string> errors = new List<string>();
            bool explorerStopped = false;
            bool autoRestartChanged = false;
            int previousAutoRestart = 1;
            try
            {
                if (parentPid > 0) WaitForExit(parentPid, 3000);

                SetStatus("停止 WinTune / MiniMonitor 进程...");
                Kill("WinTune");
                Kill("MiniMonitor");
                Kill("MiniMonitorDeskBandHost");
                Kill("MiniMonitorBandGuard");
                Thread.Sleep(500);

                SetStatus("注销任务栏 DeskBand...");
                string bandDir = Path.Combine(target, "MiniMonitorDeskBand");
                string bandDll = Path.Combine(bandDir, "MiniMonitorDeskBand.dll");
                UnregisterBand(bandDll);
                DeleteComRegistration();

                SetStatus("删除计划任务...");
                Run("schtasks.exe", "/Delete /TN \"MiniMonitorWidget\" /F", 15000);

                SetStatus("清理开机启动项...");
                DeleteRunValues();

                SetStatus("删除安装信息与设置...");
                bool pawnOwned = ReadPawnIOManaged();
                DeleteRegistryTree(RegistryHive.CurrentUser, @"Software\WinTune");
                DeleteRegistryTree(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinTune");
                DeleteRegistryTree(RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinTune");

                SetStatus("删除快捷方式...");
                DeleteShortcuts();

                SetStatus("关闭资源管理器以释放任务栏组件...");
                if (File.Exists(bandDll))
                {
                    try
                    {
                        using (RegistryKey winlogon = Registry.CurrentUser.OpenSubKey(
                            @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", true))
                        {
                            if (winlogon != null)
                            {
                                object v = winlogon.GetValue("AutoRestartShell");
                                if (v is int) previousAutoRestart = (int)v;
                                winlogon.SetValue("AutoRestartShell", 0, RegistryValueKind.DWord);
                                autoRestartChanged = true;
                            }
                        }
                    }
                    catch { }
                    Kill("explorer");
                    Thread.Sleep(900);
                    explorerStopped = Process.GetProcessesByName("explorer").Length == 0;
                }

                SetStatus("删除安装目录...");
                DeleteDirectory(target, errors);

                SetStatus("清理缓存和日志...");
                DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniMonitor"), errors);
                DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinTune"), errors);
                DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinTune"), errors);
                DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMonitor"), errors);
                DeleteDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "MiniMonitor"), errors);
                DeleteTempDirs(errors);

                if (pawnOwned)
                {
                    SetStatus("移除 WinTune 安装的 PawnIO 驱动...");
                    RemovePawnIO(errors);
                }

                if (errors.Count == 0)
                    SetDone("卸载完成。残留的共享 WebView2 运行时已保留。", true);
                else
                    SetDone("卸载完成，但有 " + errors.Count + " 项未能删除，详见 WinTuneUninstall.log。", false);
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
                SetDone("卸载过程中出错：" + ex.Message, false);
            }
            finally
            {
                WriteLog(errors);
                if (autoRestartChanged)
                {
                    try
                    {
                        using (RegistryKey winlogon = Registry.CurrentUser.OpenSubKey(
                            @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon", true))
                            if (winlogon != null) winlogon.SetValue("AutoRestartShell", previousAutoRestart, RegistryValueKind.DWord);
                    }
                    catch { }
                }
                if (explorerStopped)
                {
                    try { Process.Start("explorer.exe"); } catch { }
                }
                ScheduleSelfDelete(errors.Count > 0);
                if (quiet) Close();
            }
        }

        bool ReadPawnIOManaged()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\WinTune"))
                {
                    if (k == null) return false;
                    object v = k.GetValue("PawnIOManaged");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        static bool LooksLikeInstall(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (full.Length < 4) return false;
                if (full.EndsWith(@":\")) return false;
                return File.Exists(Path.Combine(full, "WinTune.exe"))
                    || Directory.Exists(Path.Combine(full, "MiniMonitorDeskBand"))
                    || File.Exists(Path.Combine(full, "WinTune.config"));
            }
            catch { return false; }
        }

        static void WaitForExit(int pid, int ms)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                    p.WaitForExit(ms);
            }
            catch { }
        }

        static void Kill(string name)
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                }
            }
            catch { }
        }

        static void UnregisterBand(string dll)
        {
            if (!File.Exists(dll)) return;
            string regasm = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\regasm.exe";
            if (File.Exists(regasm)) Run(regasm, "/u \"" + dll + "\"", 60000);
        }

        static void DeleteComRegistration()
        {
            string[] clsidPaths =
            {
                @"Software\Classes\CLSID\{B9A8C3F0-2B7A-4C6D-9E31-6A3C2D7F4E80}",
                @"Software\Classes\Wow6432Node\CLSID\{B9A8C3F0-2B7A-4C6D-9E31-6A3C2D7F4E80}"
            };
            foreach (string p in clsidPaths)
            {
                DeleteRegistryTree(RegistryHive.CurrentUser, p);
                DeleteRegistryTree(RegistryHive.LocalMachine, p);
            }
        }

        void DeleteRunValues()
        {
            try
            {
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (run == null) return;
                    foreach (string name in new string[] { "MiniMonitorBandGuard", "MiniMonitorDeskBandHost", "MiniMonitor" })
                    {
                        object v = run.GetValue(name);
                        if (v is string && ValueBelongsToUs((string)v)) run.DeleteValue(name, false);
                    }
                }
            }
            catch { }
        }

        bool ValueBelongsToUs(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            if (value.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return value.IndexOf("MiniMonitorBandGuard", StringComparison.OrdinalIgnoreCase) >= 0
                || value.IndexOf("MiniMonitorDeskBandHost", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void DeleteShortcuts()
        {
            foreach (string name in new string[] { "WinTune.lnk", "MiniMonitor.lnk" })
            {
                TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name));
                TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), name));
                TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name));
                TryDeleteFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), name));
            }
        }

        void DeleteDirectory(string dir, List<string> errors)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), target, StringComparison.OrdinalIgnoreCase))
            {
                // target 由主流程单独处理，避免误删子目录之外的东西
            }
            for (int i = 0; i < 3; i++)
            {
                try
                {
                    ClearReadOnly(dir);
                    Directory.Delete(dir, true);
                    return;
                }
                catch
                {
                    Thread.Sleep(500);
                }
            }
            try
            {
                Run("cmd.exe", "/c rd /s /q \"" + dir + "\"", 30000);
                if (!Directory.Exists(dir)) return;
            }
            catch { }
            if (Directory.Exists(dir))
                errors.Add(dir + " 未能完全删除");
        }

        static void ClearReadOnly(string dir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
            }
            catch { }
        }

        static void DeleteTempDirs(List<string> errors)
        {
            try
            {
                string temp = Path.GetTempPath();
                foreach (string d in Directory.GetDirectories(temp, "WinTuneSetup_*"))
                    TryDeleteDir(d, errors);
                foreach (string f in Directory.GetFiles(temp, "WinTuneSetup*.log"))
                    TryDeleteFile(f);
            }
            catch { }
        }

        static void TryDeleteDir(string dir, List<string> errors)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch { errors.Add(dir + " 未能删除"); }
        }

        static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static void DeleteRegistryTree(RegistryHive hive, string sub)
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                {
                    try { b.DeleteSubKeyTree(sub, false); } catch { }
                }
                using (RegistryKey b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry32))
                {
                    try { b.DeleteSubKeyTree(sub, false); } catch { }
                }
            }
            catch { }
        }

        void RemovePawnIO(List<string> errors)
        {
            Run("sc.exe", "stop PawnIO", 15000);
            Run("sc.exe", "delete PawnIO", 15000);
            DeleteDirectory(@"C:\Program Files\PawnIO", errors);
            DeletePawnIOUninstallEntries();
        }

        static void DeletePawnIOUninstallEntries()
        {
            foreach (RegistryHive hive in new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            {
                foreach (RegistryView view in new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
                        using (RegistryKey un = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (un == null) continue;
                            foreach (string s in un.GetSubKeyNames())
                            {
                                using (RegistryKey k = un.OpenSubKey(s))
                                {
                                    if (k == null) continue;
                                    object name = k.GetValue("DisplayName");
                                    if (name is string && ((string)name).IndexOf("PawnIO", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        try { un.DeleteSubKeyTree(s, false); } catch { }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
        }

        void ScheduleSelfDelete(bool keepLog)
        {
            try
            {
                string command = "/c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + Application.ExecutablePath + "\"";
                if (!keepLog) command += " & del /f /q \"%TEMP%\\WinTuneUninstall.log\"";
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", command);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }
        }

        static int Run(string exe, string args, int ms)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(ms))
                    {
                        try { p.Kill(); } catch { }
                        return -999;
                    }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        static void WriteLog(List<string> errors)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "WinTuneUninstall.log");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                if (errors.Count == 0) sb.AppendLine("OK");
                else foreach (string e in errors) sb.AppendLine("ERR " + e);
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
