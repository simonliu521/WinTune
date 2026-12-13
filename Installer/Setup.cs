using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WinTuneSetup
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool dryRun = false;
            if (args != null)
                foreach (string a in args)
                    if (a == "--dryrun") dryRun = true;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (dryRun)
            {
                try
                {
                    SetupForm form = new SetupForm();
                    form.DryRun();
                }
                catch (Exception ex)
                {
                    Log("DRYRUN ERROR: " + ex);
                }
                return;
            }

            Application.Run(new SetupForm());
        }

        internal static void Log(string text)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "WinTuneSetup.log");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + text + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    class SetupForm : Form
    {
        const string ResourceName = "payload.zip";
        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string InstallKeyPath = @"Software\WinTune";

        Label title;
        Label status;
        Label pathLabel;
        ProgressBar bar;
        Button closeButton;
        bool finished;
        bool failed;
        string target;
        string workDir;

        public SetupForm()
        {
            Text = "WinTune " + BuildInfo.AppVersion + " 安装";
            ClientSize = new Size(560, 236);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9F);

            title = new Label();
            title.Text = "正在安装 WinTune " + BuildInfo.AppVersion;
            title.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(32, 32, 32);
            title.AutoSize = true;
            title.Location = new Point(28, 24);
            Controls.Add(title);

            status = new Label();
            status.Text = "准备安装...";
            status.ForeColor = Color.FromArgb(80, 80, 80);
            status.AutoEllipsis = true;
            status.Location = new Point(30, 72);
            status.Size = new Size(500, 22);
            Controls.Add(status);

            pathLabel = new Label();
            pathLabel.Text = "";
            pathLabel.ForeColor = Color.FromArgb(110, 110, 110);
            pathLabel.AutoEllipsis = true;
            pathLabel.Location = new Point(30, 98);
            pathLabel.Size = new Size(500, 22);
            Controls.Add(pathLabel);

            bar = new ProgressBar();
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 24;
            bar.Location = new Point(30, 132);
            bar.Size = new Size(500, 18);
            Controls.Add(bar);

            closeButton = new Button();
            closeButton.Text = "正在安装";
            closeButton.Enabled = false;
            closeButton.Location = new Point(430, 176);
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
            Task.Run(new Action(Install));
        }

        void SetStatus(string text)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    status.Text = text;
                    Program.Log(text);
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
                    failed = !ok;
                    bar.Style = ProgressBarStyle.Continuous;
                    bar.Value = ok ? 100 : 0;
                    status.Text = text;
                    status.ForeColor = ok ? Color.FromArgb(30, 120, 60) : Color.FromArgb(180, 40, 40);
                    closeButton.Text = "关闭";
                    closeButton.Enabled = true;
                    if (!ok)
                        title.Text = "安装未完成";
                    Program.Log(text);
                }));
            }
            catch { }
        }

        static string ResolveTarget()
        {
            string saved = null;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(InstallKeyPath))
                    if (k != null) saved = k.GetValue("InstallPath") as string;
            }
            catch { }
            if (!string.IsNullOrWhiteSpace(saved) && File.Exists(Path.Combine(saved, "WinTune.exe")))
                return Path.GetFullPath(saved);

            string e = @"E:\Program Files\WinTune";
            if (File.Exists(Path.Combine(e, "WinTune.exe"))) return e;

            string c = @"C:\Program Files\WinTune";
            if (File.Exists(Path.Combine(c, "WinTune.exe"))) return c;

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinTune");
        }

        void ExtractPayload(string dest)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream(ResourceName))
            {
                if (stream == null) throw new Exception("安装包资源缺失：" + ResourceName);
                using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        string full = Path.Combine(dest, name);
                        if (entry.FullName.EndsWith("/"))
                        {
                            Directory.CreateDirectory(full);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(full));
                        entry.ExtractToFile(full, true);
                    }
                }
            }
        }

        public void DryRun()
        {
            target = ResolveTarget();
            workDir = Path.Combine(Path.GetTempPath(), "WinTuneSetup_dry_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workDir);
            ExtractPayload(workDir);
            int files = 0;
            foreach (string f in Directory.GetFiles(workDir, "*", SearchOption.AllDirectories)) files++;
            Program.Log("DRYRUN target=" + target + " files=" + files + " payload=" + workDir);
            TryDelete(workDir);
        }

        void Install()
        {
            bool explorerStopped = false;
            try
            {
                target = ResolveTarget();
                ShowTarget(target);

                if (!IsAdmin())
                    throw new Exception("安装器没有获得管理员权限。请右键选择“以管理员身份运行”。");

                workDir = Path.Combine(Path.GetTempPath(), "WinTuneSetup_" + Guid.NewGuid().ToString("N"));
                SetStatus("解压安装文件...");
                Directory.CreateDirectory(workDir);
                ExtractPayload(workDir);
                if (!File.Exists(Path.Combine(workDir, "WinTune.exe")))
                    throw new Exception("安装包不完整，缺少 WinTune.exe。");

                string bandDir = Path.Combine(target, "MiniMonitorDeskBand");
                string bandDll = Path.Combine(bandDir, "MiniMonitorDeskBand.dll");
                string srcDll = Path.Combine(workDir, "MiniMonitorDeskBand", "MiniMonitorDeskBand.dll");
                Directory.CreateDirectory(target);
                Directory.CreateDirectory(bandDir);

                SetStatus("关闭正在运行的程序...");
                Kill("WinTune");
                Kill("MiniMonitor");
                Kill("MiniMonitorDeskBandHost");
                Kill("MiniMonitorBandGuard");
                Thread.Sleep(400);

                /* DLL 已在用且内容没变就不动 Explorer；内容不同才停 Explorer 替换；
                   首次安装没有旧 DLL，也不需要停 Explorer。 */
                bool replaceDll = File.Exists(bandDll) && !SameFile(srcDll, bandDll);
                bool skipDll = File.Exists(bandDll) && !replaceDll;
                if (replaceDll)
                {
                    SetStatus("停止资源管理器，准备替换 DeskBand DLL...");
                    Kill("explorer");
                    explorerStopped = true;
                    Thread.Sleep(900);

                    string backupDir = Path.Combine(target, "_backup", "DeskBand-DLL-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                    string backup = Path.Combine(backupDir, "MiniMonitorDeskBand.dll");
                    try
                    {
                        Directory.CreateDirectory(backupDir);
                        File.Move(bandDll, backup);
                    }
                    catch
                    {
                        try { File.Move(bandDll, bandDll + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); }
                        catch { }
                    }
                }

                SetStatus("复制程序文件...");
                CopyDirectory(workDir, target, skipDll ? @"MiniMonitorDeskBand\MiniMonitorDeskBand.dll" : null);
                UnblockTree(target);
                SetStatus("校验安装完整性...");
                RepairRequiredFiles(workDir, target);

                SetStatus("注册任务栏 DeskBand...");
                string regasm = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\regasm.exe";
                if (!File.Exists(regasm)) throw new Exception("找不到 64 位 regasm.exe，请确认已安装 .NET Framework 4.x。");
                string regOut = "";
                int regCode = Run(regasm, "/codebase \"" + bandDll + "\"", 90000, out regOut);
                Program.Log("regasm exit=" + regCode + " out=" + regOut);
                if (regCode != 0) throw new Exception("DeskBand 注册失败，regasm 退出码 " + regCode + "。");

                SetStatus("检查 WebView2 Runtime...");
                if (!WebView2Installed())
                {
                    string boot = Path.Combine(workDir, "WebView2", "MicrosoftEdgeWebview2Setup.exe");
                    if (File.Exists(boot))
                    {
                        SetStatus("静默安装 WebView2 Runtime...");
                        Run(boot, "/silent /install", 180000, out regOut);
                    }
                }

                SetStatus("检查 PawnIO 驱动...");
                bool pawnWasMissing = !PawnIOInstalled();
                if (pawnWasMissing)
                {
                    string pawn = Path.Combine(workDir, "MiniMonitor", "PawnIO_setup.exe");
                    if (File.Exists(pawn))
                    {
                        SetStatus("静默安装 PawnIO 驱动...");
                        Run(pawn, "/quiet", 180000, out regOut);
                        if (PawnIOInstalled())
                        {
                            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(InstallKeyPath))
                                if (k != null) k.SetValue("PawnIOManaged", 1, RegistryValueKind.DWord);
                        }
                    }
                }

                SetStatus("写入开机启动项...");
                bool autoStartDisabled = false;
                try
                {
                    using (RegistryKey settings = Registry.CurrentUser.OpenSubKey(InstallKeyPath))
                    {
                        object v = settings == null ? null : settings.GetValue("DeskBandAutoStartDisabled");
                        autoStartDisabled = v is int && (int)v == 1;
                    }
                }
                catch { }
                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (run != null)
                    {
                        run.DeleteValue("MiniMonitor", false);
                        run.DeleteValue("MiniMonitorDeskBandHost", false);
                        string guardPath = Path.Combine(bandDir, "MiniMonitorBandGuard.exe");
                        if (!autoStartDisabled && File.Exists(guardPath))
                            run.SetValue("MiniMonitorBandGuard", "\"" + guardPath + "\"", RegistryValueKind.String);
                        else
                            run.DeleteValue("MiniMonitorBandGuard", false);
                    }
                }

                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(InstallKeyPath))
                {
                    if (k != null)
                    {
                        k.SetValue("InstallPath", target, RegistryValueKind.String);
                        k.SetValue("Version", BuildInfo.AppVersion, RegistryValueKind.String);
                    }
                }

                /* 让“设置 → 应用”和第三方卸载器都能找到卸载入口。 */
                using (RegistryKey un = Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WinTune"))
                {
                    if (un != null)
                    {
                        string uninstaller = Path.Combine(target, "Uninstall.exe");
                        un.SetValue("DisplayName", "WinTune " + BuildInfo.AppVersion, RegistryValueKind.String);
                        un.SetValue("DisplayVersion", BuildInfo.AppVersion, RegistryValueKind.String);
                        un.SetValue("Publisher", "WinTune", RegistryValueKind.String);
                        un.SetValue("InstallLocation", target, RegistryValueKind.String);
                        un.SetValue("DisplayIcon", Path.Combine(target, "WinTune.exe"), RegistryValueKind.String);
                        un.SetValue("UninstallString", "\"" + uninstaller + "\"", RegistryValueKind.String);
                        un.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        un.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        un.SetValue("EstimatedSize", (int)DirSizeKB(target), RegistryValueKind.DWord);
                        un.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"), RegistryValueKind.String);
                    }
                }

                string appDataMm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniMonitor");
                Directory.CreateDirectory(appDataMm);
                File.WriteAllText(Path.Combine(appDataMm, "deskband.mode"), "1", Encoding.ASCII);

                SetStatus("创建温度代理计划任务...");
                CreateTask(target);

                SetStatus("创建快捷方式...");
                CreateShortcuts(target);

                SetStatus("恢复资源管理器...");
                if (explorerStopped)
                {
                    try { Process.Start("explorer.exe"); } catch { }
                    Thread.Sleep(900);
                }

                SetStatus("启动任务栏挂件...");
                string guard = Path.Combine(bandDir, "MiniMonitorBandGuard.exe");
                string host = Path.Combine(bandDir, "MiniMonitorDeskBandHost.exe");
                string starter = File.Exists(guard) ? guard : host;
                if (File.Exists(starter))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(starter);
                        psi.UseShellExecute = true;
                        psi.WorkingDirectory = bandDir;
                        Process.Start(psi);
                    }
                    catch { }
                }

                // 任务已建好；立即触发一次代理，让挂件马上有温度数据。
                Run("schtasks.exe", "/Run /TN \"MiniMonitorWidget\"", 15000, out regOut);

                SetStatus("清理临时文件...");
                TryDelete(workDir);
                SetDone("安装完成。桌面快捷方式已创建，任务栏挂件会自动恢复。", true);
            }
            catch (Exception ex)
            {
                Program.Log("INSTALL ERROR: " + ex);
                try
                {
                    if (explorerStopped)
                    {
                        if (Process.GetProcessesByName("explorer").Length == 0)
                            Process.Start("explorer.exe");
                    }
                }
                catch { }
                SetDone("安装失败：" + ex.Message + "\r\n日志：" + Path.Combine(Path.GetTempPath(), "WinTuneSetup.log"), false);
                TryDelete(workDir);
            }
        }

        void ShowTarget(string t)
        {
            try
            {
                BeginInvoke(new Action(delegate
                {
                    pathLabel.Text = "安装位置：" + t;
                }));
            }
            catch { }
        }

        static bool IsAdmin()
        {
            try
            {
                return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static void Kill(string name)
        {
            foreach (Process p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }

        static void CopyDirectory(string src, string dst, string skipRelative = null)
        {
            foreach (string dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(dir.Replace(src, dst));
            foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(src.Length).TrimStart('\\');
                if (skipRelative != null && string.Equals(relative, skipRelative, StringComparison.OrdinalIgnoreCase))
                    continue;
                string to = Path.Combine(dst, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(file, to, true);
            }
        }

        /* 安装流程自己兜底：复制完立即核对关键文件，缺了或被截断就重拷。
           这样用户不需要另外跑修复工具；真正坏了会在安装阶段直接报错，而不是装完打不开。 */
        static void RepairRequiredFiles(string src, string dst)
        {
            string[] required =
            {
                "WinTune.exe",
                "WinTune.config",
                "Uninstall.exe",
                @"app\index.html",
                @"MiniMonitor\MiniMonitor.exe",
                @"MiniMonitorDeskBand\MiniMonitorDeskBand.dll",
                @"MiniMonitorDeskBand\MiniMonitorDeskBandHost.exe",
                @"MiniMonitorDeskBand\MiniMonitorBandGuard.exe"
            };
            foreach (string rel in required)
            {
                string from = Path.Combine(src, rel);
                string to = Path.Combine(dst, rel);
                if (!File.Exists(from)) throw new Exception("安装包不完整，缺少 " + rel + "。");
                bool ok = File.Exists(to) && new FileInfo(to).Length >= new FileInfo(from).Length;
                if (ok) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(from, to, true);
                Program.Log("repair copied: " + rel);
                if (!File.Exists(to) || new FileInfo(to).Length < new FileInfo(from).Length)
                    throw new Exception("安装校验失败：" + rel + " 未能写入。");
            }
        }

        static bool SameFile(string a, string b)
        {
            try
            {
                if (!File.Exists(a) || !File.Exists(b)) return false;
                if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
                using (SHA256 sha = SHA256.Create())
                using (FileStream fa = File.OpenRead(a))
                using (FileStream fb = File.OpenRead(b))
                {
                    byte[] ha = sha.ComputeHash(fa);
                    byte[] hb = sha.ComputeHash(fb);
                    if (ha.Length != hb.Length) return false;
                    for (int i = 0; i < ha.Length; i++)
                        if (ha[i] != hb[i]) return false;
                }
                return true;
            }
            catch { return false; }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFile(string name);

        static void UnblockTree(string root)
        {
            foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                try { DeleteFile(f + ":Zone.Identifier"); } catch { }
            }
        }

        static int Run(string file, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd();
                    output += p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        output += "\r\n[timeout]";
                        return -999;
                    }
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }

        static bool WebView2Installed()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            foreach (string root in new string[] { pf, pf86 })
            {
                if (string.IsNullOrEmpty(root)) continue;
                string dir = Path.Combine(root, "Microsoft", "EdgeWebView", "Application");
                if (Directory.Exists(dir) && Directory.GetFiles(dir, "msedgewebview2.exe", SearchOption.AllDirectories).Length > 0)
                    return true;
            }
            string[] keys = new string[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
            };
            foreach (string sub in keys)
            {
                foreach (RegistryView view in new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                        using (RegistryKey k = b.OpenSubKey(sub))
                            if (k != null && k.GetValue("pv") != null) return true;
                    }
                    catch { }
                }
            }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"))
                    if (k != null && k.GetValue("pv") != null) return true;
            }
            catch { }
            return false;
        }

        static bool PawnIOInstalled()
        {
            foreach (RegistryView view in new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey un = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (un == null) continue;
                        foreach (string s in un.GetSubKeyNames())
                        {
                            using (RegistryKey k = un.OpenSubKey(s))
                            {
                                if (k == null) continue;
                                object name = k.GetValue("DisplayName");
                                if (name is string && ((string)name).IndexOf("PawnIO", StringComparison.OrdinalIgnoreCase) >= 0)
                                    return true;
                            }
                        }
                    }
                }
                catch { }
            }
            return File.Exists(@"C:\Program Files\PawnIO\PawnIO.exe");
        }

        static string XmlEscape(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static void CreateTask(string target)
        {
            string exe = Path.Combine(target, "MiniMonitor", "MiniMonitor.exe");
            string dir = Path.Combine(target, "MiniMonitor");
            string sid = WindowsIdentity.GetCurrent().User.Value;
            string xmlPath = Path.Combine(Path.GetTempPath(), "WinTuneTask_" + Guid.NewGuid().ToString("N") + ".xml");
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                " <RegistrationInfo><Description>MiniMonitor 温度代理（登录后静默启动）</Description></RegistrationInfo>\r\n" +
                " <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + sid + "</UserId><Delay>PT8S</Delay></LogonTrigger></Triggers>\r\n" +
                " <Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
                " <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority><Enabled>true</Enabled></Settings>\r\n" +
                " <Actions Context=\"Author\"><Exec><Command>" + XmlEscape(exe) + "</Command><Arguments>--agent</Arguments><WorkingDirectory>" + XmlEscape(dir) + "</WorkingDirectory></Exec></Actions>\r\n" +
                "</Task>";
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);
            string output = "";
            int code = Run("schtasks.exe", "/Create /TN \"MiniMonitorWidget\" /XML \"" + xmlPath + "\" /F", 30000, out output);
            Program.Log("task create exit=" + code + " out=" + output);
            try { File.Delete(xmlPath); } catch { }
            if (code != 0) throw new Exception("创建计划任务失败，退出码 " + code + "。");
        }

        static long DirSizeKB(string dir)
        {
            long bytes = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { bytes += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return Math.Max(1, bytes / 1024);
        }

        static void CreateShortcuts(string target)
        {
            string exe = Path.Combine(target, "WinTune.exe");
            string icon = Path.Combine(target, "assets", "icon.ico");
            string desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WinTune.lnk");
            string programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "WinTune.lnk");
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            foreach (string lnkPath in new string[] { desktop, programs })
            {
                try
                {
                    object lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                    Type t = lnk.GetType();
                    t.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exe });
                    t.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { target });
                    if (File.Exists(icon)) t.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { icon });
                    t.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "WinTune 系统优化与清理" });
                    t.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                }
                catch (Exception ex) { Program.Log("shortcut fail: " + ex.Message); }
            }
        }

        static void TryDelete(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }
}
