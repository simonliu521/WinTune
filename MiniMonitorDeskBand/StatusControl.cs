using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MiniMonitorDeskBand
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MMUtilization { public uint Gpu; public uint Memory; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MMMemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    /// <summary>
    /// WinTune 1.5.48 / MiniMonitor 1.6.14 外观：左侧内存圆环、右侧上下网速、竖排 CPU/GPU。
    /// 交互：双击圆环清理内存；右键弹 1.5.48 原版自绘深色菜单。
    /// 注意：本控件运行在 explorer.exe 进程内，绝不能 Environment.Exit，清理内存也要跳过外壳进程。
    /// </summary>
    public sealed class MiniMonitorStatusControl : Control
    {
        static readonly Color Bg = Color.FromArgb(16, 16, 16);
        static readonly Color FgMain = Color.FromArgb(243, 236, 224);
        static readonly Color FgSub = Color.FromArgb(176, 155, 128);
        static readonly Color UpColor = Color.FromArgb(255, 138, 91);
        static readonly Color DownColor = Color.FromArgb(91, 214, 160);
        static readonly Color RingTrack = Color.FromArgb(40, 40, 44);
        static readonly Color RingGreen = Color.FromArgb(72, 208, 122);
        static readonly Color RingYellow = Color.FromArgb(240, 196, 46);
        static readonly Color RingRed = Color.FromArgb(232, 80, 60);
        static readonly Color Separator = Color.FromArgb(46, 244, 183, 64);

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "MiniMonitorDeskBandHost";

        readonly Timer timer = new Timer();
        readonly Timer animTimer = new Timer();
        long lastIdle, lastKernel, lastUser;
        long lastRx, lastTx;
        double cpuPct, memPct, rxRate, txRate, gpuTemp = -1, gpuUtil = -1, cpuTemp = -1;
        ulong memTotal, memAvail;
        double shownPct;
        int ringPhase;                        // 0 空闲 / 1 归零 / 2 回弹
        double animFrom, animTo;
        long animT0;
        const double AnimMs = 800;            // 每段动画 0.8 秒
        DateTime lastClean = DateTime.MinValue;
        DateTime lastDown = DateTime.MinValue;
        Point lastDownPt;
        bool hovering;
        NetworkInterface[] nics;
        DateTime nicStamp = DateTime.MinValue;
        IntPtr nvmlDev = IntPtr.Zero; bool nvmlReady;

        Bitmap ringBmp;
        int ringBmpPct = -1;

        [DllImport("nvml.dll")] static extern int nvmlInit();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex(int index, out IntPtr dev);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint temp);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out MMUtilization u);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MMMemoryStatusEx m);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr h);
        [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int cls, ref int info, int len);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string src, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(IntPtr counter, uint fmt, out uint bufSize, out uint itemCount, IntPtr buffer);
        IntPtr pdhQuery, pdhCounter, pdhBuf; bool pdhReady;

        public MiniMonitorStatusControl()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            BackColor = Bg;
            Size = new Size(210, 40);
            TabStop = false;

            GetSystemTimes(out lastIdle, out lastKernel, out lastUser);
            long rx, tx; NetStats(out rx, out tx); lastRx = rx; lastTx = tx;
            try { nvmlReady = nvmlInit() == 0 && nvmlDeviceGetHandleByIndex(0, out nvmlDev) == 0; } catch { nvmlReady = false; }
            try
            {
                pdhReady = PdhOpenQuery(null, IntPtr.Zero, out pdhQuery) == 0 &&
                    PdhAddCounter(pdhQuery, @"\Thermal Zone Information(*)\High Precision Temperature", IntPtr.Zero, out pdhCounter) == 0;
                if (pdhReady) PdhCollectQueryData(pdhQuery);
            }
            catch { pdhReady = false; }

            timer.Interval = 1000;
            timer.Tick += delegate { Sample(); Invalidate(); };
            timer.Start();

            // 1.5.48 原版动画：归零 0.8 秒、回弹 0.8 秒；空闲时每 125ms 把圆环向真实值靠 1。
            animTimer.Interval = 125;
            animTimer.Tick += delegate { Animate(); };
            animTimer.Start();

            HandleDestroyed += delegate { Stop(); };
            Sample();
            shownPct = memPct;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                Shot.LoadSettings();
                Shot.Register(Handle);
                Shot.L("deskband hotkey " + Shot.HotkeyName + " registered=" + Shot.Registered);
            }
            catch { }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            try { Shot.Unregister(Handle); } catch { }
            base.OnHandleDestroyed(e);
        }

        void Stop()
        {
            try { timer.Stop(); timer.Dispose(); } catch { }
            try { animTimer.Stop(); animTimer.Dispose(); } catch { }
            try { if (ringBmp != null) { ringBmp.Dispose(); ringBmp = null; } } catch { }
        }

        void Sample()
        {
            try { TempBus.Heartbeat(); } catch { }

            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                long di = idle - lastIdle;
                long dk = (kernel - lastKernel) - di;
                long du = user - lastUser;
                long total = di + dk + du;
                if (total > 0) cpuPct = Math.Max(0, Math.Min(100, 100.0 * (total - di) / total));
                lastIdle = idle; lastKernel = kernel; lastUser = user;
            }

            long rx, tx; NetStats(out rx, out tx);
            rxRate = Math.Max(0, rx - lastRx);
            txRate = Math.Max(0, tx - lastTx);
            lastRx = rx; lastTx = tx;

            SampleGpu();
            SampleCpuTemp();

            MMMemoryStatusEx ms = new MMMemoryStatusEx();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(MMMemoryStatusEx));
            if (GlobalMemoryStatusEx(ref ms))
            {
                memPct = ms.dwMemoryLoad;
                memTotal = ms.ullTotalPhys;
                memAvail = ms.ullAvailPhys;
            }
        }

        void NetStats(out long rx, out long tx)
        {
            rx = 0; tx = 0;
            try
            {
                if (nics == null || (DateTime.Now - nicStamp).TotalSeconds > 120)
                {
                    List<NetworkInterface> keep = new List<NetworkInterface>();
                    foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (ni.OperationalStatus != OperationalStatus.Up) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                        keep.Add(ni);
                    }
                    nics = keep.ToArray(); nicStamp = DateTime.Now;
                }
                for (int i = 0; i < nics.Length; i++)
                {
                    IPv4InterfaceStatistics st = nics[i].GetIPv4Statistics();
                    rx += st.BytesReceived; tx += st.BytesSent;
                }
            }
            catch { nics = null; }
        }

        void SampleGpu()
        {
            if (!nvmlReady) return;
            try
            {
                uint t;
                if (nvmlDeviceGetTemperature(nvmlDev, 0, out t) == 0) gpuTemp = t;
                MMUtilization u;
                if (nvmlDeviceGetUtilizationRates(nvmlDev, out u) == 0) gpuUtil = u.Gpu;
            }
            catch { }
        }

        void SampleCpuTemp()
        {
            try { int lt = TempBus.Read(); if (lt > 0) { cpuTemp = lt; return; } } catch { }
            if (!pdhReady) return;
            try
            {
                if (PdhCollectQueryData(pdhQuery) != 0) return;
                uint size = 0, cnt = 0;
                int rc = PdhGetFormattedCounterArray(pdhCounter, 0x200, out size, out cnt, IntPtr.Zero);
                if (rc != unchecked((int)0x800007D2) && rc != 0) return;
                if (size <= 0 || cnt == 0) return;
                if (pdhBuf == IntPtr.Zero) pdhBuf = Marshal.AllocHGlobal((int)size);
                if (PdhGetFormattedCounterArray(pdhCounter, 0x200, out size, out cnt, pdhBuf) != 0) return;
                long p = (long)pdhBuf;
                uint status = (uint)Marshal.ReadInt32((IntPtr)(p + 8));
                long bits = Marshal.ReadInt64((IntPtr)(p + 16));
                double kelvin10 = BitConverter.ToDouble(BitConverter.GetBytes(bits), 0);
                if (status == 0 && kelvin10 > 2000 && kelvin10 < 4000)
                    cpuTemp = Math.Round(kelvin10 / 10.0 - 273.15, 0);
            }
            catch { }
        }

        void Animate()
        {
            if (ringPhase != 0)
            {
                // 按真实经过时间推进，避免 WinForms 定时器 15.6ms 粒度把时长带偏
                double p = (Environment.TickCount - animT0) / AnimMs;
                if (p > 1) p = 1;
                shownPct = animFrom + (animTo - animFrom) * p;
                if (p >= 1)
                {
                    shownPct = animTo;
                    if (ringPhase == 1)
                    {
                        ringPhase = 2;
                        animFrom = 0;
                        animTo = (int)Math.Round(memPct);
                        animT0 = Environment.TickCount;
                    }
                    else
                    {
                        ringPhase = 0;
                        animTimer.Interval = 125;
                    }
                }
                else if (animTimer.Interval != 15) animTimer.Interval = 15;
            }
            else
            {
                int target = (int)Math.Round(memPct);
                int cur = (int)Math.Round(shownPct);
                if (cur != target)
                {
                    shownPct = cur + Math.Sign(target - cur);
                    if (animTimer.Interval != 33) animTimer.Interval = 33;
                }
                else if (animTimer.Interval != 125) animTimer.Interval = 125;
            }
            Invalidate();
        }

        static Color Lerp(Color a, Color b, double t)
        {
            if (t < 0) t = 0; if (t > 1) t = 1;
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        Color PctColor(double v)
        {
            if (v <= 49) return RingGreen;
            if (v <= 51) return Lerp(RingGreen, RingYellow, (v - 49) / 2.0);
            if (v <= 79) return RingYellow;
            if (v <= 81) return Lerp(RingYellow, RingRed, (v - 79) / 2.0);
            return RingRed;
        }

        Color TempColor(double v)
        {
            if (v <= 59) return RingGreen;
            if (v <= 61) return Lerp(RingGreen, RingYellow, (v - 59) / 2.0);
            if (v <= 79) return RingYellow;
            if (v <= 81) return Lerp(RingYellow, RingRed, (v - 79) / 2.0);
            return RingRed;
        }

        Color MemColor(double v)
        {
            // 1.5.48：≤55 绿 / 55~65 绿到黄 / 66~75 黄 / 76~85 黄到红 / ≥85 红
            if (v <= 55) return RingGreen;
            if (v <= 65) return Lerp(RingGreen, RingYellow, (v - 55) / 10.0);
            if (v <= 75) return RingYellow;
            if (v <= 85) return Lerp(RingYellow, RingRed, (v - 75) / 10.0);
            return RingRed;
        }

        void DrawRingCached(Graphics g, int shownInt, float cx, float cy, float r)
        {
            if (ringBmp == null || ringBmpPct != shownInt)
            {
                if (ringBmp != null) ringBmp.Dispose();
                int d = (int)Math.Ceiling(r * 2 + 8);
                ringBmp = new Bitmap(d, d, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (Graphics b = Graphics.FromImage(ringBmp))
                {
                    b.SmoothingMode = SmoothingMode.AntiAlias;
                    float mx = d / 2f, my = d / 2f;

                    using (Pen basePen = new Pen(RingTrack, 3f))
                        b.DrawEllipse(basePen, mx - r, my - r, r * 2, r * 2);
                    using (Pen troughShadow = new Pen(Color.FromArgb(85, 0, 0, 0), 1f))
                        b.DrawArc(troughShadow, mx - r - 1.2f, my - r - 1.2f, r * 2 + 2.4f, r * 2 + 2.4f, 18, 144);
                    using (Pen troughLight = new Pen(Color.FromArgb(40, 255, 255, 255), 0.8f))
                        b.DrawArc(troughLight, mx - r + 1.2f, my - r + 1.2f, r * 2 - 2.4f, r * 2 - 2.4f, 198, 144);

                    float sweep = Math.Min(100, Math.Max(0, shownInt)) * 3.6f;
                    if (sweep > 0.6f)
                    {
                        float step = 2.5f;
                        int segs = (int)Math.Ceiling(sweep / step);
                        float each = sweep / segs;

                        for (int i = 0; i < segs; i++)
                        {
                            double posPct = each * (i + 0.5) / 3.6;
                            Color dark = Lerp(MemColor(posPct), Color.Black, 0.55);
                            using (Pen pen = new Pen(Color.FromArgb(150, dark.R, dark.G, dark.B), 3f))
                                b.DrawArc(pen, mx - r + 0.7f, my - r + 0.9f, r * 2, r * 2, -90 + each * i, each + 0.8f);
                        }
                        for (int i = 0; i < segs; i++)
                        {
                            double posPct = each * (i + 0.5) / 3.6;
                            using (Pen pen = new Pen(Lerp(MemColor(posPct), Color.White, 0.06), 2.6f))
                                b.DrawArc(pen, mx - r - 0.15f, my - r - 0.25f, r * 2, r * 2, -90 + each * i, each + 0.8f);
                        }
                        for (int i = 0; i < segs; i++)
                        {
                            double posPct = each * (i + 0.5) / 3.6;
                            Color hi = Lerp(MemColor(posPct), Color.White, 0.55);
                            float rr = r - 1.15f;
                            using (Pen pen = new Pen(Color.FromArgb(120, hi.R, hi.G, hi.B), 0.8f))
                                b.DrawArc(pen, mx - rr, my - rr - 0.2f, rr * 2, rr * 2, -90 + each * i, each + 0.8f);
                        }
                    }
                }
                ringBmpPct = shownInt;
            }
            g.DrawImageUnscaled(ringBmp, (int)(cx - ringBmp.Width / 2f), (int)(cy - ringBmp.Height / 2f));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int hh = ClientSize.Height;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (SolidBrush bg = new SolidBrush(BackColor)) g.FillRectangle(bg, ClientRectangle);
            if (hovering)
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(12, 255, 255, 255)))
                    g.FillRectangle(hb, ClientRectangle);

            // ① 内存圆环
            float cx = 20, cy = hh / 2f, r = 13.5f;
            int shownInt = (int)Math.Round(shownPct);
            DrawRingCached(g, shownInt, cx, cy, r);
            DrawText(g, shownInt.ToString(), FontBold(8f), FgMain, cx - 16, cy - 8, 32, 16, ContentAlignment.MiddleCenter);

            // ② 网速：上=暖橙，下=青绿（纯三角，无杆）
            float ax = 40;
            DrawArrow(g, ax, 12, true, UpColor);
            DrawText(g, Speed(txRate), FontBold(7.5f), FgMain, ax + 12, 4, 52, 16, ContentAlignment.MiddleLeft);
            DrawArrow(g, ax, 27, false, DownColor);
            DrawText(g, Speed(rxRate), FontBold(7.5f), FgMain, ax + 12, 19, 52, 16, ContentAlignment.MiddleLeft);

            using (Pen sep = new Pen(Separator, 1f))
            {
                g.DrawLine(sep, 104, 9, 104, hh - 9);
                g.DrawLine(sep, 160, 9, 160, hh - 9);
            }

            // ③ CPU
            StackLetters(g, 108, "CPU", hh);
            DrawText(g, TempTextC(cpuTemp), FontBold(9f), cpuTemp < 0 ? FgSub : TempColor(cpuTemp), 122, 4, 34, 16, ContentAlignment.MiddleLeft);
            DrawText(g, PctText(cpuPct), FontBold(7.5f), PctColor(cpuPct), 122, 19, 34, 16, ContentAlignment.MiddleLeft);

            // ④ GPU
            StackLetters(g, 164, "GPU", hh);
            DrawText(g, TempTextC(gpuTemp), FontBold(9f), gpuTemp < 0 ? FgSub : TempColor(gpuTemp), 178, 4, 32, 16, ContentAlignment.MiddleLeft);
            DrawText(g, PctText(gpuUtil), FontBold(7.5f), PctColor(gpuUtil), 178, 19, 32, 16, ContentAlignment.MiddleLeft);
        }

        void StackLetters(Graphics g, float x, string letters, int hh)
        {
            int n = letters.Length;
            float cell = (hh - 6f) / n;
            for (int i = 0; i < n; i++)
                DrawText(g, letters.Substring(i, 1), FontBold(7.3f), Color.FromArgb(228, 208, 178), x - 1, 3 + i * cell, 12, cell, ContentAlignment.MiddleCenter);
        }

        void DrawArrow(Graphics g, float x, float y, bool up, Color c)
        {
            using (SolidBrush b = new SolidBrush(c))
            {
                float m = x + 4.5f, h = 3.8f;
                if (up) g.FillPolygon(b, new PointF[] { new PointF(m, y - h), new PointF(m + h, y + h), new PointF(m - h, y + h) });
                else g.FillPolygon(b, new PointF[] { new PointF(m - h, y - h), new PointF(m + h, y - h), new PointF(m, y + h) });
            }
        }

        string PctText(double pct) { return pct < 0 ? "--" : ((int)Math.Round(pct)).ToString() + "%"; }
        string TempTextC(double temp) { return temp < 0 ? "--" : ((int)Math.Round(temp)).ToString() + "℃"; }

        string Speed(double bps)
        {
            if (bps >= 1048576) return (bps / 1048576.0).ToString("0.0") + " M/s";
            if (bps >= 1024)
            {
                double kb = bps / 1024.0;
                return (kb >= 10 ? ((int)Math.Round(kb)).ToString() : kb.ToString("0.0")) + " K/s";
            }
            return ((int)bps).ToString() + " B/s";
        }

        // ---------- 交互：双击圆环 / 右键菜单 ----------
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0201)   // WM_LBUTTONDOWN：自己判定双击
            {
                long lp = m.LParam.ToInt64();
                HandleLeftDown((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                base.WndProc(ref m);
                return;
            }
            if (m.Msg == 0x0203)   // WM_LBUTTONDBLCLK
            {
                long lp = m.LParam.ToInt64();
                lastDown = DateTime.MinValue;
                TriggerClean((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                return;
            }
            if (m.Msg == 0x0312)   // WM_HOTKEY：全局截图
            {
                if ((int)m.WParam == Shot.HKID)
                {
                    try { BeginInvoke((MethodInvoker)delegate { Shot.Capture(this); }); } catch { }
                }
                return;
            }
            if (m.Msg == 0x007B)   // WM_CONTEXTMENU
            {
                ShowWidgetMenu(Cursor.Position);
                return;
            }
            base.WndProc(ref m);
        }

        void HandleLeftDown(int x, int y)
        {
            DateTime now = DateTime.Now;
            if ((now - lastDown).TotalMilliseconds < 700 && Math.Abs(x - lastDownPt.X) < 12 && Math.Abs(y - lastDownPt.Y) < 12)
            {
                lastDown = DateTime.MinValue;
                TriggerClean(x, y);
            }
            else { lastDown = now; lastDownPt = new Point(x, y); }
        }

        void TriggerClean(int x, int y)
        {
            if (!InRing(x, y)) return;
            if ((DateTime.Now - lastClean).TotalMilliseconds < 900) return;
            BeginClean();
        }

        bool InRing(int x, int y)
        {
            double dx = x - 20, dy = y - ClientSize.Height / 2.0;
            return Math.Sqrt(dx * dx + dy * dy) <= 18;
        }

        void StartRingAnim()
        {
            // 双击/菜单清理：0.8 秒倒数到 0，再用 0.8 秒回到真实占用。
            ringPhase = 1;
            animFrom = shownPct;
            animTo = 0;
            animT0 = Environment.TickCount;
            animTimer.Interval = 15;
            if (!animTimer.Enabled) animTimer.Start();
            Invalidate();
        }

        // 双击圆环、右键“清理内存”都走这里：先动画，再后台清理
        void BeginClean()
        {
            if ((DateTime.Now - lastClean).TotalMilliseconds < 500) return;
            lastClean = DateTime.Now;
            StartRingAnim();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { CleanMemory(); });
        }

        protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering = false; Invalidate(); base.OnMouseLeave(e); }

        // ---------- 右键菜单（1.5.48 原版 PopMenu） ----------
        void ShowWidgetMenu(Point screenPt)
        {
            try
            {
                List<PopMenu.MItem> items = new List<PopMenu.MItem>();

                PopMenu.MItem auto = new PopMenu.MItem("开机自启", 0, delegate { ToggleStartup(); });
                auto.Toggle = true;
                auto.Checked = StartupOn();
                items.Add(auto);

                items.Add(new PopMenu.MItem("打开 WinTune", 5, delegate { OpenWinTune(); }));
                items.Add(new PopMenu.MItem("清理内存", 1, delegate { BeginClean(); }));

                PopMenu.MItem shot = new PopMenu.MItem("截图设置", 2, null);
                shot.Children = new PopMenu.MItem[]
                {
                    new PopMenu.MItem("快捷键　" + Shot.HotkeyName, -1, delegate { EditHotkey(); }),
                    new PopMenu.MItem("存储位置　" + ShortDir(Shot.EffectiveSaveDir), -1, delegate { PickSaveDir(); })
                };
                items.Add(shot);
                items.Add(new PopMenu.MItem("版本　1.6.21", -1, null));
                items.Add(new PopMenu.MItem("退出", 4, delegate { RequestExit(); }));

                PopMenu pm = new PopMenu(items);
                pm.ShowAt(screenPt);
            }
            catch { }
        }

        void EditHotkey()
        {
            using (HotkeyDialog dlg = new HotkeyDialog())
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                bool ok = Shot.Apply(Handle, dlg.Mod, dlg.Vk);
                if (!ok) MessageBox.Show("该组合已被其他程序占用，换一个试试。", "截图快捷键");
            }
        }

        void PickSaveDir()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择截图保存的文件夹";
                dlg.ShowNewFolderButton = true;
                dlg.SelectedPath = Shot.EffectiveSaveDir;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                Shot.SaveDir = dlg.SelectedPath;
                Shot.SaveSettings();
            }
        }

        static string ShortDir(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            string t = p.TrimEnd('\\', '/');
            if (t.Length <= 18) return t;
            int i = t.LastIndexOfAny(new char[] { '\\', '/' });
            if (i <= 0) return t;
            string leaf = t.Substring(i + 1);
            if (leaf.Length == 0) return t;
            return "…\\" + leaf;
        }

        // DeskBand 在 explorer.exe 内不能 Application.Exit；
        // 给宿主落一个退出标记，由宿主 HideDeskBand 后退出，同时停掉温度代理任务。
        void RequestExit()
        {
            try { Shot.L("deskband exit requested"); } catch { }
            try
            {
                string flag = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMonitorDeskBandHost.exit");
                File.WriteAllText(flag, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch { }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", "/end /tn MiniMonitorWidget");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch { }
        }

        bool StartupOn()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunName) != null;
            }
            catch { return false; }
        }

        void ToggleStartup()
        {
            try
            {
                // 控件运行在 explorer.exe 进程里，AppDomain.BaseDirectory 是 Explorer 目录；
                // 必须用本 DLL 自己的 Location 定位宿主，否则会写错启动路径。
                string dllDir = Path.GetDirectoryName(typeof(MiniMonitorStatusControl).Assembly.Location);
                string host = Path.Combine(dllDir, "MiniMonitorDeskBandHost.exe");
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    bool on = k.GetValue(RunName) != null;
                    if (on) k.DeleteValue(RunName, false);
                    else k.SetValue(RunName, "\"" + host + "\"", RegistryValueKind.String);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("写入开机自启失败：" + ex.Message, "MiniMonitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void OpenWinTune()
        {
            try
            {
                string bandDir = Path.GetDirectoryName(typeof(MiniMonitorStatusControl).Assembly.Location);
                string winTuneRoot = Path.GetFullPath(Path.Combine(bandDir, ".."));
                string[] candidates = new string[]
                {
                    Path.Combine(winTuneRoot, "WinTune.exe"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinTune", "WinTune.exe"),
                    Path.Combine(@"E:\Program Files\WinTune", "WinTune.exe")
                };
                foreach (string p in candidates)
                {
                    if (File.Exists(p)) { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); return; }
                }
                MessageBox.Show("未找到 WinTune 主程序。", "MiniMonitor", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开 WinTune 失败：" + ex.Message, "MiniMonitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------- 内存清理 ----------
        void CleanMemory()
        {
            MMMemoryStatusEx before = new MMMemoryStatusEx();
            before.dwLength = (uint)Marshal.SizeOf(typeof(MMMemoryStatusEx));
            GlobalMemoryStatusEx(ref before);

            int trimmed = 0;
            int selfId = 0;
            try { selfId = Process.GetCurrentProcess().Id; } catch { }
            string[] shellSkip = { "explorer", "ShellExperienceHost", "StartMenuExperienceHost",
                                   "SearchHost", "TextInputHost", "dwm", "csrss", "winlogon",
                                   "MiniMonitor", "MiniMonitorDeskBandHost" };
            Process[] ps = null;
            try { ps = Process.GetProcesses(); } catch { }
            if (ps != null)
            {
                foreach (Process pr in ps)
                {
                    bool skip = false;
                    try { skip = pr.Id == selfId; } catch { }
                    if (!skip)
                    {
                        try
                        {
                            string pn = pr.ProcessName;
                            for (int i = 0; i < shellSkip.Length; i++)
                                if (string.Equals(pn, shellSkip[i], StringComparison.OrdinalIgnoreCase)) { skip = true; break; }
                        }
                        catch { }
                    }
                    if (skip) { try { pr.Dispose(); } catch { } continue; }
                    IntPtr h = IntPtr.Zero;
                    try
                    {
                        // PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA
                        h = OpenProcess(0x0400 | 0x0100, false, pr.Id);
                        if (h != IntPtr.Zero && EmptyWorkingSet(h)) trimmed++;
                    }
                    catch { }
                    finally
                    {
                        if (h != IntPtr.Zero) CloseHandle(h);
                        try { pr.Dispose(); } catch { }
                    }
                }
            }

            try
            {
                int cmd = 4; // MemoryPurgeStandbyList
                NtSetSystemInformation(0x50, ref cmd, 4);
            }
            catch { }

            MMMemoryStatusEx after = new MMMemoryStatusEx();
            after.dwLength = (uint)Marshal.SizeOf(typeof(MMMemoryStatusEx));
            GlobalMemoryStatusEx(ref after);

            long freed = 0;
            if (after.ullAvailPhys > before.ullAvailPhys) freed = (long)(after.ullAvailPhys - before.ullAvailPhys);

            memPct = after.dwMemoryLoad;
            memAvail = after.ullAvailPhys;

            try { BeginInvoke((MethodInvoker)delegate { Sample(); Invalidate(); }); }
            catch { }

            try
            {
                string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MiniMonitor");
                Directory.CreateDirectory(cfg);
                File.AppendAllText(Path.Combine(cfg, "clean.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  进程=" + trimmed + "  释放=" + (freed / 1048576) + "MB  清理后可用=" + (memAvail / 1048576) + "MB\r\n");
            }
            catch { }
        }

        // ---------- 字体 ----------
        static readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();
        static readonly StringFormat sfLeft, sfCenter;
        static MiniMonitorStatusControl()
        {
            sfLeft = new StringFormat();
            sfLeft.LineAlignment = StringAlignment.Center;
            sfLeft.Alignment = StringAlignment.Near;
            sfLeft.FormatFlags = StringFormatFlags.NoWrap;
            sfCenter = new StringFormat();
            sfCenter.LineAlignment = StringAlignment.Center;
            sfCenter.Alignment = StringAlignment.Center;
            sfCenter.FormatFlags = StringFormatFlags.NoWrap;
        }
        Font GetFont(float size, FontStyle style)
        {
            string key = size.ToString() + "_" + (int)style;
            Font f;
            if (!fontCache.TryGetValue(key, out f))
            {
                try { f = new Font("Microsoft YaHei UI", size, style); }
                catch { f = new Font("Segoe UI", size, style); }
                fontCache[key] = f;
            }
            return f;
        }
        Font FontBold(float size) { return GetFont(size, FontStyle.Bold); }
        void DrawText(Graphics g, string s, Font f, Color c, float x, float y, float w, float h, ContentAlignment align)
        {
            using (SolidBrush b = new SolidBrush(c))
                g.DrawString(s, f, b, new RectangleF(x, y, w, h), align == ContentAlignment.MiddleLeft ? sfLeft : sfCenter);
        }
    }

    internal sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Color.FromArgb(20, 20, 22); } }
        public override Color ImageMarginGradientBegin { get { return Color.FromArgb(20, 20, 22); } }
        public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(20, 20, 22); } }
        public override Color ImageMarginGradientEnd { get { return Color.FromArgb(20, 20, 22); } }
        public override Color MenuBorder { get { return Color.FromArgb(70, 70, 74); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(80, 80, 84); } }
        public override Color MenuItemSelected { get { return Color.FromArgb(48, 48, 52); } }
        public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(48, 48, 52); } }
        public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(48, 48, 52); } }
        public override Color SeparatorDark { get { return Color.FromArgb(52, 52, 56); } }
        public override Color SeparatorLight { get { return Color.FromArgb(30, 30, 32); } }
    }
}
