using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

/// <summary>
/// WinTune 1.5.48 / MiniMonitor 1.6.14 原版右键菜单。
/// 深色圆角卡片、金色图标、右侧绿色开关、低层鼠标钩子点外关闭。
/// </summary>
class PopMenu : Form
{
    public class MItem
    {
        public string Text;
        public int Icon;                        // 0 电源 1 闪电 2 相机 3 芯片 4 关闭 -1 无
        public bool Checked;
        public bool Toggle;                     // 右侧画开关
        public MItem[] Children;
        public Action Click;
        public MItem(string text, int icon, Action click) { Text = text; Icon = icon; Click = click; }
    }

    const int RowH = 36, PadY = 8, W = 216, SubW = 176, Gap = 6, Rad = 10;
    const float TxtX = 40f;

    static readonly Color CBg = Color.FromArgb(255, 22, 23, 28);
    static readonly Color CLine = Color.FromArgb(255, 42, 43, 51);
    static readonly Color CHi = Color.FromArgb(255, 42, 36, 24);
    static readonly Color CGold = Color.FromArgb(255, 244, 183, 64);
    static readonly Color CTxt = Color.FromArgb(255, 243, 236, 224);
    static readonly Color CTxt2 = Color.FromArgb(255, 176, 155, 128);
    static readonly Color CSwitchOn = Color.FromArgb(255, 35, 92, 73);
    static readonly Color CSwitchKnob = Color.FromArgb(255, 55, 224, 160);
    static readonly Color CSwitchOff = Color.FromArgb(255, 58, 61, 70);
    static readonly Color CSwitchKnobOff = Color.FromArgb(255, 138, 143, 153);

    readonly List<MItem> items;
    readonly int mainH;
    int hover = -1, openSub = -1, subHover = -1;
    bool closing;

    public PopMenu(List<MItem> items)
    {
        this.items = items;
        mainH = PadY * 2 + RowH * items.Count;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = CBg;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Bounds = new Rectangle(0, 0, W, mainH);
        Region = new Region(Round(0, 0, W, mainH, Rad * 2));
    }

    static GraphicsPath Round(int x, int y, int w, int h, int d)
    {
        d = Math.Max(2, Math.Min(d, Math.Min(w, h)));
        GraphicsPath p = new GraphicsPath();
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    bool HasSub(int i) { return items[i].Children != null && items[i].Children.Length > 0; }
    int SubTop { get { return PadY + openSub * RowH; } }
    int SubH { get { return openSub >= 0 ? PadY * 2 + RowH * items[openSub].Children.Length : 0; } }
    Rectangle SubRect { get { return new Rectangle(W + Gap, SubTop, SubW, SubH); } }

    public void ShowAt(Point pt)
    {
        PopMenu old = cur;
        if (old != null && !old.closing) { try { old.HideAndDispose(); } catch { } }

        Rectangle wa = Screen.FromPoint(pt).WorkingArea;
        int x = Math.Max(wa.Left, Math.Min(pt.X, wa.Right - W));
        int y = Math.Max(wa.Top, Math.Min(pt.Y, wa.Bottom - mainH));
        Location = new Point(x, y);
        Show();
        Activate();
        cur = this;
        InstallHook();
    }

    // ── 全局鼠标钩子：点菜单外面自动收起
    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public POINT pt; public uint mouseData; public uint flags; public uint time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X; public int Y; }

    delegate int LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, LowLevelMouseProc cb, IntPtr hmod, uint tid);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hk, int code, IntPtr wp, IntPtr lp);

    static PopMenu cur;
    static IntPtr hook = IntPtr.Zero;
    static LowLevelMouseProc hookProc;

    static int HookCb(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            int msg = (int)wParam;
            if (nCode >= 0 && (msg == 0x0201 || msg == 0x0204 || msg == 0x0207))
            {
                PopMenu p = cur;
                if (p != null && !p.closing)
                {
                    MSLLHOOKSTRUCT ms = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    Point q = new Point(ms.pt.X, ms.pt.Y);
                    if (!p.Bounds.Contains(q))
                    {
                        try { p.BeginInvoke(new Action(() => { if (cur == p) p.HideAndDispose(); })); }
                        catch { }
                    }
                }
            }
        }
        catch { }
        return (int)CallNextHookEx(hook, nCode, wParam, lParam);
    }

    void InstallHook()
    {
        try
        {
            if (hookProc == null) hookProc = new LowLevelMouseProc(HookCb);
            if (hook == IntPtr.Zero) hook = SetWindowsHookEx(14, hookProc, IntPtr.Zero, 0);
        }
        catch { }
    }

    static void UninstallHook()
    {
        try { if (hook != IntPtr.Zero) { UnhookWindowsHookEx(hook); hook = IntPtr.Zero; } }
        catch { }
    }

    void HideAndDispose()
    {
        if (closing) return;
        closing = true;
        UninstallHook();
        try { Hide(); } catch { }
        if (cur == this) cur = null;
        try { Dispose(); } catch { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        UninstallHook();
        if (cur == this) cur = null;
        base.OnFormClosed(e);
    }

    void Relayout()
    {
        int h = mainH, w = W;
        if (openSub >= 0)
        {
            h = Math.Max(h, SubTop + SubH);
            w = W + Gap + SubW;
        }
        Rectangle wa = Screen.FromPoint(new Point(Left + 10, Top + 10)).WorkingArea;
        int nx = Left, ny = Top;
        if (nx + w > wa.Right) nx = wa.Right - w;
        if (nx < wa.Left) nx = wa.Left;
        if (ny + h > wa.Bottom) ny = wa.Bottom - h;
        if (ny < wa.Top) ny = wa.Top;
        Bounds = new Rectangle(nx, ny, w, h);

        GraphicsPath rp = Round(0, 0, W, mainH, Rad * 2);
        if (openSub >= 0) rp.AddPath(Round(W + Gap, SubTop, SubW, SubH, Rad * 2), false);
        Region old = Region;
        Region = new Region(rp);
        if (old != null) old.Dispose();
    }

    void UpdateHover()
    {
        Point cp = PointToClient(Cursor.Position);
        int oldH = hover, oldS = openSub, oldSH = subHover;
        hover = -1; subHover = -1;

        bool inSubCard = false;
        if (openSub >= 0)
        {
            Rectangle sr = SubRect;
            if (sr.Contains(cp))
            {
                inSubCard = true;
                int idx = (cp.Y - SubTop - PadY) / RowH;
                if (idx >= 0 && idx < items[openSub].Children.Length) subHover = idx;
            }
        }
        if (cp.X < W && cp.Y >= PadY && cp.Y < PadY + RowH * items.Count)
        {
            int idx = (cp.Y - PadY) / RowH;
            if (idx >= 0 && idx < items.Count) hover = idx;
        }

        if (hover >= 0 && HasSub(hover))
        {
            if (openSub != hover) { openSub = hover; Relayout(); }
        }
        else if (!inSubCard && openSub >= 0)
        {
            openSub = -1; Relayout();
        }

        if (oldH != hover || oldS != openSub || oldSH != subHover) Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) { Close(); return; }

        Point cp = e.Location;
        if (openSub >= 0 && SubRect.Contains(cp))
        {
            int idx = (cp.Y - SubTop - PadY) / RowH;
            if (idx >= 0 && idx < items[openSub].Children.Length)
            {
                Run(items[openSub].Children[idx].Click);
                return;
            }
        }
        if (cp.X < W && cp.Y >= PadY && cp.Y < PadY + RowH * items.Count)
        {
            int idx = (cp.Y - PadY) / RowH;
            if (idx >= 0 && idx < items.Count)
            {
                if (HasSub(idx)) { openSub = idx; Relayout(); Invalidate(); return; }
                Run(items[idx].Click);
            }
        }
    }

    void Run(Action a)
    {
        if (closing) return;
        closing = true;
        UninstallHook();
        if (cur == this) cur = null;
        try { Hide(); } catch { }
        try { if (a != null) a(); }
        catch { }
        finally { try { Dispose(); } catch { } }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (closing) return;
        HideAndDispose();
    }

    void DrawCard(Graphics g, int x, int y, int w, int h)
    {
        using (GraphicsPath p = Round(x, y, w, h, Rad * 2))
        {
            using (SolidBrush b = new SolidBrush(CBg)) g.FillPath(b, p);
            using (Pen pen = new Pen(CLine, 1f)) g.DrawPath(pen, p);
        }
    }

    void DrawHi(Graphics g, int x, int top, int w)
    {
        using (GraphicsPath p = Round(x + 5, top + 2, w - 10, RowH - 4, 14))
        using (SolidBrush b = new SolidBrush(CHi))
            g.FillPath(b, p);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        DrawCard(g, 0, 0, W, mainH);

        using (Font f = new Font("Microsoft YaHei", 10.5f, FontStyle.Regular))
        using (StringFormat sf = new StringFormat())
        {
            sf.LineAlignment = StringAlignment.Center;
            sf.Alignment = StringAlignment.Near;
            sf.FormatFlags = StringFormatFlags.NoWrap;

            for (int i = 0; i < items.Count; i++)
            {
                int top = PadY + i * RowH;
                // 1.5.48 原版在最后一项（退出）上方画分隔线；这里只有四项，不再画多余分隔。
                bool act = (items[i].Click != null || HasSub(i));
                bool hov = act && (hover == i || openSub == i);
                if (hov) DrawHi(g, 0, top, W);
                DrawItemIcon(g, 22, top + RowH / 2, items[i].Icon);

                Color tc = hov ? CGold : ((!act || items[i].Icon == 4) ? CTxt2 : CTxt);
                float rightPad = items[i].Toggle ? 64f : 26f;
                using (SolidBrush tb = new SolidBrush(tc))
                    g.DrawString(items[i].Text, f, tb, new RectangleF(TxtX, top, W - TxtX - rightPad, RowH), sf);

                if (items[i].Toggle)
                {
                    int sw = 36, sh = 18;
                    int sx = W - sw - 16, sy = top + (RowH - sh) / 2;
                    using (GraphicsPath sp = Round(sx, sy, sw, sh, sh))
                    using (SolidBrush sb = new SolidBrush(items[i].Checked ? CSwitchOn : CSwitchOff))
                        g.FillPath(sb, sp);
                    int kd = 12;
                    int kx = items[i].Checked ? sx + sw - kd - 3 : sx + 3;
                    using (SolidBrush kb = new SolidBrush(items[i].Checked ? CSwitchKnob : CSwitchKnobOff))
                        g.FillEllipse(kb, kx, sy + 3, kd, kd);
                }
                else if (items[i].Checked)
                    using (SolidBrush db = new SolidBrush(CGold))
                        g.FillEllipse(db, W - 26, top + RowH / 2f - 3.5f, 7, 7);

                if (HasSub(i))
                    using (Pen ap = new Pen(CTxt2, 1.2f))
                    {
                        float ax = W - 24, ay = top + RowH / 2f;
                        g.DrawLine(ap, ax, ay - 3.5f, ax + 4, ay);
                        g.DrawLine(ap, ax + 4, ay, ax, ay + 3.5f);
                    }
            }

            if (openSub >= 0)
            {
                DrawCard(g, W + Gap, SubTop, SubW, SubH);
                MItem[] ch = items[openSub].Children;
                for (int i = 0; i < ch.Length; i++)
                {
                    int top = SubTop + PadY + i * RowH;
                    if (subHover == i) DrawHi(g, W + Gap, top, SubW);
                }
                for (int i = 0; i < ch.Length; i++)
                {
                    int top = SubTop + PadY + i * RowH;
                    using (SolidBrush tb = new SolidBrush(subHover == i ? CGold : CTxt))
                        g.DrawString(ch[i].Text, f, tb, new RectangleF(W + Gap + 14, top, SubW - 20, RowH), sf);
                }
            }
        }
    }

    void DrawItemIcon(Graphics g, float cx, float cy, int kind)
    {
        Color c = (kind == 4) ? CTxt2 : CGold;
        using (Pen p = new Pen(c, 1.4f))
        {
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            switch (kind)
            {
                case 0:   // 电源
                    g.DrawArc(p, cx - 6, cy - 6, 12, 12, -60, 300);
                    g.DrawLine(p, cx, cy - 9, cx, cy - 1);
                    break;
                case 1:   // 闪电
                    g.DrawLines(p, new PointF[] {
                        new PointF(cx + 1, cy - 8), new PointF(cx - 5, cy + 1),
                        new PointF(cx - 0.5f, cy + 1), new PointF(cx - 2, cy + 8),
                        new PointF(cx + 6, cy - 2), new PointF(cx + 1, cy - 2) });
                    break;
                case 2:   // 相机
                    g.DrawRectangle(p, cx - 8, cy - 4, 16, 11);
                    g.DrawRectangle(p, cx - 3, cy - 7, 6, 4);
                    g.DrawEllipse(p, cx - 4, cy - 1.5f, 8, 8);
                    break;
                case 3:   // 芯片
                    g.DrawRectangle(p, cx - 5, cy - 5, 10, 10);
                    g.DrawRectangle(p, cx - 8, cy - 8, 16, 16);
                    break;
                case 4:   // ×
                    g.DrawLine(p, cx - 5, cy - 5, cx + 5, cy + 5);
                    g.DrawLine(p, cx + 5, cy - 5, cx - 5, cy + 5);
                    break;
                case 5:   // WinTune 的 W
                    g.DrawLines(p, new PointF[] {
                        new PointF(cx - 7, cy - 6), new PointF(cx - 3.6f, cy + 6),
                        new PointF(cx, cy - 2.5f), new PointF(cx + 3.6f, cy + 6),
                        new PointF(cx + 7, cy - 6) });
                    break;
            }
        }
    }
}
