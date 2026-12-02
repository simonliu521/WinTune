using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MiniMonitorFixStart
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            try
            {
                string target = ResolveTarget();
                string dir = Path.Combine(target, "MiniMonitorDeskBand");
                Directory.CreateDirectory(dir);

                foreach (string name in new string[] { "MiniMonitorDeskBandHost", "MiniMonitorBandGuard" })
                    foreach (Process p in Process.GetProcessesByName(name))
                    {
                        try { p.Kill(); p.WaitForExit(2000); } catch { }
                    }

                string host = Path.Combine(dir, "MiniMonitorDeskBandHost.exe");
                string guard = Path.Combine(dir, "MiniMonitorBandGuard.exe");
                WriteResource("MiniMonitorDeskBandHost.exe", host);
                WriteResource("MiniMonitorBandGuard.exe", guard);

                using (RegistryKey run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (run != null)
                    {
                        run.DeleteValue("MiniMonitor", false);
                        run.DeleteValue("MiniMonitorDeskBandHost", false);
                        run.SetValue("MiniMonitorBandGuard", "\"" + guard + "\"", RegistryValueKind.String);
                    }
                }

                ProcessStartInfo psi = new ProcessStartInfo(guard);
                psi.UseShellExecute = true;
                psi.WorkingDirectory = dir;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("修复失败：" + ex.Message, "MiniMonitor 启动修复",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static void WriteResource(string name, string path)
        {
            if (File.Exists(path))
            {
                try { File.Copy(path, path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
            }
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) throw new Exception("缺少资源：" + name);
                using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                    s.CopyTo(fs);
            }
        }

        static string ResolveTarget()
        {
            string saved = null;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\WinTune"))
                    if (k != null) saved = k.GetValue("InstallPath") as string;
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(saved) && File.Exists(Path.Combine(saved, "WinTune.exe")))
                return Path.GetFullPath(saved);

            string e = @"E:\Program Files\WinTune";
            if (File.Exists(Path.Combine(e, "WinTune.exe"))) return e;

            string c = @"C:\Program Files\WinTune";
            if (File.Exists(Path.Combine(c, "WinTune.exe"))) return c;

            throw new Exception("没有找到 WinTune 安装目录。");
        }
    }
}
