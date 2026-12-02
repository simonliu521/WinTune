using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

[ComImport, Guid("6D67E846-5B9C-4DB8-9CBC-DDE12F4254F1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITrayDeskband
{
    int ShowDeskBand([In] ref Guid bamid);
    int HideDeskBand([In] ref Guid bamid);
    int IsDeskBandShown([In] ref Guid bamid);
    int DeskBandRegistrationChanged();
}

static class BandGuard
{
    const string BandClsid = "B9A8C3F0-2B7A-4C6D-9E31-6A3C2D7F4E80";
    const string TrayClsid = "E6442437-6C68-4F52-94DD-2CFED267EFB9";
    const int BM_CLICK = 0x00F5;
    const int SW_HIDE = 0;

    delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);

    static volatile bool clicked;

    static void Main()
    {
        try
        {
            Log("guard start");
            if (!WaitShell(60000)) { Log("shell timeout"); return; }

            Guid band = new Guid(BandClsid);
            Guid trayClsid = new Guid(TrayClsid);
            object com = Activator.CreateInstance(Type.GetTypeFromCLSID(trayClsid));
            ITrayDeskband tray = (ITrayDeskband)com;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                int shown = tray.IsDeskBandShown(ref band);
                Log("attempt " + attempt + " shown=" + shown);

                clicked = false;
                Thread watcher = new Thread(delegate()
                {
                    DateTime until = DateTime.Now.AddSeconds(3);
                    while (DateTime.Now < until)
                    {
                        ClickPrompt();
                        if (clicked) return;
                        Thread.Sleep(10);
                    }
                });
                watcher.IsBackground = true;
                watcher.Start();

                int show = tray.ShowDeskBand(ref band);
                Log("show=" + show);
                watcher.Join(3500);

                Thread.Sleep(700);
                if (FindMiniMonitorPrompt() == IntPtr.Zero)
                {
                    Log("band ready clicked=" + clicked);
                    StartHost();
                    return;
                }
            }

            Log("give up");
            StartHost();
        }
        catch (Exception ex)
        {
            Log("error " + ex);
            StartHost();
        }
    }

    static bool WaitShell(int timeoutMs)
    {
        DateTime until = DateTime.Now.AddMilliseconds(timeoutMs);
        while (DateTime.Now < until)
        {
            if (FindWindow("Shell_TrayWnd", null) != IntPtr.Zero) return true;
            Thread.Sleep(200);
        }
        return false;
    }

    static void ClickPrompt()
    {
        IntPtr dlg = FindMiniMonitorPrompt();
        if (dlg == IntPtr.Zero) return;

        IntPtr yes = IntPtr.Zero;
        EnumChildWindows(dlg, delegate(IntPtr h, IntPtr l)
        {
            StringBuilder cls = new StringBuilder(64);
            StringBuilder text = new StringBuilder(128);
            GetClassName(h, cls, cls.Capacity);
            GetWindowText(h, text, text.Capacity);
            if (cls.ToString() == "Button" &&
                (text.ToString().Contains("是") || text.ToString().Contains("&Y") || text.ToString().Contains("Yes")))
            {
                yes = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (yes != IntPtr.Zero)
        {
            ShowWindow(dlg, SW_HIDE);
            SendMessage(yes, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            clicked = true;
            Log("clicked yes hwnd=" + dlg);
        }
    }

    static IntPtr FindMiniMonitorPrompt()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l)
        {
            if (!IsWindowVisible(h)) return true;
            StringBuilder cls = new StringBuilder(64);
            StringBuilder text = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            GetWindowText(h, text, text.Capacity);
            if (cls.ToString() == "#32770" && text.ToString().Contains("MiniMonitor"))
            {
                found = h;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static void StartHost()
    {
        try
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string host = Path.Combine(dir, "MiniMonitorDeskBandHost.exe");
            if (!File.Exists(host)) { Log("host missing"); return; }
            if (Process.GetProcessesByName("MiniMonitorDeskBandHost").Length > 0) return;

            ProcessStartInfo psi = new ProcessStartInfo(host);
            psi.UseShellExecute = true;
            psi.WorkingDirectory = dir;
            Process.Start(psi);
            Log("host started");
        }
        catch (Exception ex) { Log("host start error " + ex.Message); }
    }

    static void Log(string text)
    {
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMonitorBandGuard.log");
            File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + text + "\r\n", Encoding.UTF8);
        }
        catch { }
    }
}
