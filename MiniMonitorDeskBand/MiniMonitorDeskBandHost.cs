using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading;
using System.Runtime.InteropServices;

namespace MiniMonitorDeskBand
{
    internal static class BandHost
    {
        static string LogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMonitorDeskBandHost.log");
        static string ExitFlag = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMonitorDeskBandHost.exit");

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")]
        static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")]
        static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);
        delegate bool EnumProc(IntPtr hwnd, IntPtr data);
        struct RECT { public int Left, Top, Right, Bottom; }

        const uint RDW_INVALIDATE = 0x0001;
        const uint RDW_UPDATENOW = 0x0100;
        const uint RDW_ALLCHILDREN = 0x0400;

        static System.Windows.Forms.Timer timer;
        static IntPtr lastTray = IntPtr.Zero;
        static int stage;
        static DateTime stageAt = DateTime.MinValue;

        static void Log(string s)
        {
            try { File.AppendAllText(LogPath, DateTime.Now.ToString("HH:mm:ss.fff ") + s + "\r\n"); } catch { }
        }

        static bool AgentRunning()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("MiniMonitor"))
                    if (!p.HasExited) return true;
            }
            catch { }
            return false;
        }

        static void StartAgentTask()
        {
            try
            {
                if (AgentRunning()) { Log("agent already running"); return; }
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", "/run /tn MiniMonitorWidget");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                Log("agent task requested");
            }
            catch (Exception ex) { Log("agent task request failed=" + ex.Message); }
        }

        static bool agentKicked;
        static void KickAgent()
        {
            if (agentKicked) return;
            agentKicked = true;
            StartAgentTask();
        }

        static IntPtr FindBand(IntPtr rebar)
        {
            IntPtr result = IntPtr.Zero;
            EnumChildWindows(rebar, delegate(IntPtr hwnd, IntPtr data)
            {
                StringBuilder cls = new StringBuilder(256);
                GetClassName(hwnd, cls, 256);
                if (IsWindowVisible(hwnd) && cls.ToString().Contains("WindowsForms10"))
                {
                    RECT r;
                    if (GetWindowRect(hwnd, out r) && (r.Right - r.Left) >= 140) { result = hwnd; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        static IntPtr FindBandAny(IntPtr rebar)
        {
            IntPtr result = IntPtr.Zero;
            EnumChildWindows(rebar, delegate(IntPtr hwnd, IntPtr data)
            {
                StringBuilder cls = new StringBuilder(256);
                GetClassName(hwnd, cls, 256);
                if (cls.ToString().Contains("WindowsForms10"))
                {
                    RECT r;
                    if (GetWindowRect(hwnd, out r) && (r.Right - r.Left) >= 140) { result = hwnd; }
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        static void Redraw(IntPtr band)
        {
            if (band == IntPtr.Zero) return;
            bool ok = RedrawWindow(band, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_UPDATENOW | RDW_ALLCHILDREN);
            Log("redraw band=" + band + " ok=" + ok);
        }

        static void Tick(object sender, EventArgs e)
        {
            try
            {
                if (File.Exists(ExitFlag))
                {
                    try { File.Delete(ExitFlag); } catch { }
                    IntPtr exitTray = FindWindow("Shell_TrayWnd", null);
                    IntPtr exitRebar = FindWindowEx(exitTray, IntPtr.Zero, "ReBarWindow32", null);
                    IntPtr exitBand = FindBand(exitRebar);
                    if (exitBand != IntPtr.Zero) ShowWindow(exitBand, 0);
                    Log("exit requested: hide band=" + exitBand);
                    Thread.Sleep(300);
                    Environment.Exit(0);
                    return;
                }
                IntPtr tray = FindWindow("Shell_TrayWnd", null);
                if (tray == IntPtr.Zero) return;
                if (tray != lastTray)
                {
                    if (lastTray != IntPtr.Zero)
                    {
                        Log("shell changed, restarting fresh host");
                        ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, "--delay");
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        Process.Start(psi);
                        Environment.Exit(0);
                        return;
                    }
                    lastTray = tray;
                    stage = 0;
                    stageAt = DateTime.Now;
                    Log("new tray=" + tray);
                }

                int elapsed = (int)(DateTime.Now - stageAt).TotalMilliseconds;
                timer.Interval = stage >= 5 ? 1000 : 250;
                if (stage == 0 && elapsed > 250)
                {
                    stage = 1; stageAt = DateTime.Now;
                }
                else if (stage == 1 && elapsed > 250)
                {
                    IntPtr rebar = FindWindowEx(tray, IntPtr.Zero, "ReBarWindow32", null);
                    if (rebar != IntPtr.Zero && FindWindowEx(rebar, IntPtr.Zero, "MSTaskSwWClass", null) != IntPtr.Zero)
                    {
                        stage = 2; stageAt = DateTime.Now;
                        Log("shell ready rebar=" + rebar);
                    }
                }
                else if (stage == 2 && elapsed > 250)
                {
                    IntPtr rebar = FindWindowEx(tray, IntPtr.Zero, "ReBarWindow32", null);
                    IntPtr band = FindBand(rebar);
                    Log("attach check rebar=" + rebar + " band=" + band);
                    if (band == IntPtr.Zero)
                    {
                        IntPtr hidden = FindBandAny(rebar);
                        if (hidden != IntPtr.Zero)
                        {
                            ShowWindow(hidden, 5);
                            Log("reveal hidden band=" + hidden);
                            KickAgent();
                            Redraw(hidden);
                            stage = 5; stageAt = DateTime.Now;
                        }
                        else
                        {
                            // 不在开机阶段调用 ITrayDeskBand.ShowDeskBand：
                            // 该调用会由 Explorer 弹出“是否要在任务栏上显示 MiniMonitor 工具栏？”确认框。
                            // Explorer 登录后会自动恢复已启用的 DeskBand，这里只等待它出现。
                            Log("band not restored yet; waiting without show prompt");
                            stage = 5; stageAt = DateTime.Now;
                        }
                    }
                    else
                    {
                        Redraw(band);
                        KickAgent();
                        stage = 5; stageAt = DateTime.Now;
                    }
                }
                else if (stage == 3 && elapsed > 250)
                {
                    IntPtr rebar = FindWindowEx(tray, IntPtr.Zero, "ReBarWindow32", null);
                    IntPtr band = FindBand(rebar);
                    if (band != IntPtr.Zero)
                    {
                        Log("band visible after " + elapsed + "ms band=" + band);
                        KickAgent();
                        Redraw(band);
                        stage = 5; stageAt = DateTime.Now;
                    }
                    else
                    {
                        IntPtr hidden = FindBandAny(rebar);
                        if (hidden != IntPtr.Zero)
                        {
                            ShowWindow(hidden, 5);
                            Log("band revealed after " + elapsed + "ms band=" + hidden);
                            KickAgent();
                            Redraw(hidden);
                            stage = 5; stageAt = DateTime.Now;
                        }
                        else if (elapsed > 8000)
                        {
                            Log("band still missing; keep waiting without show prompt");
                            stage = 5; stageAt = DateTime.Now;
                        }
                    }
                }
                else if (stage == 5 && elapsed > 2000)
                {
                    IntPtr rebar = FindWindowEx(tray, IntPtr.Zero, "ReBarWindow32", null);
                    IntPtr band = FindBand(rebar);
                    if (band == IntPtr.Zero)
                    {
                        stage = 2; stageAt = DateTime.Now;
                    }
                    else
                    {
                        Redraw(band);
                        stage = 5; stageAt = DateTime.Now;
                    }
                }
            }
            catch (Exception ex) { Log("tick exception=" + ex.Message); }
        }

        [STAThread]
        static void Main()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
                if (arg == "--delay") { Thread.Sleep(2500); break; }

            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\MiniMonitorDeskBandHost", out created))
            {
                if (!created) { Log("already running"); return; }
                Log("host start pid=" + System.Diagnostics.Process.GetCurrentProcess().Id);

                timer = new System.Windows.Forms.Timer();
                timer.Interval = 250;
                timer.Tick += Tick;
                timer.Start();
                Application.Run(new ApplicationContext());
            }
        }
    }
}

