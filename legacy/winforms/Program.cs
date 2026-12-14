using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Web.Script.Serialization;

// DPI 感知：声明 Per-Monitor V2，避免被系统按位图拉伸导致发虚；同时给出缩放系数供布局等比放大。
static class Dpi
{
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

    [DllImport("shcore.dll")]
    static extern int SetProcessDpiAwareness(int awareness);

    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hwnd);

    public static string AwarenessResult = "未调用";

    public static void Enable()
    {
        // -4 = DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) { AwarenessResult = "permonitor-v2"; return; } } catch (Exception ex) { AwarenessResult = "v2异常:" + ex.Message; }
        try { if (SetProcessDpiAwareness(2) == 0) { AwarenessResult = "permonitor"; return; } } catch (Exception ex) { AwarenessResult += " | shcore异常:" + ex.Message; }
        try { SetProcessDPIAware(); AwarenessResult += " | system"; } catch { }
    }

    public static float PrimaryScale()
    {
        try
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) { if (g.DpiX >= 96f) return g.DpiX / 96f; }
        }
        catch { }
        return 1f;
    }

    public static float ScaleFor(Control c)
    {
        try
        {
            using (var g = c.CreateGraphics()) { if (g.DpiX >= 96f) return g.DpiX / 96f; }
        }
        catch { }
        try
        {
            uint dpi = GetDpiForWindow(c.Handle);
            if (dpi >= 96) return dpi / 96f;
        }
        catch { }
        return 1f;
    }

    public static float ScaleFor(IntPtr hwnd)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi >= 96) return dpi / 96f;
        }
        catch { }
        return 1f;
    }
}

// 让标题栏跟随深色主题，否则深色窗体顶着一条纯白标题栏，视觉上非常割裂。
static class Dwm
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Dark(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        int on = 1;
        try { DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); } catch { }   // Win10 20H1+ 沉浸式深色
        try { DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int)); } catch { }   // 更早版本的兼容序号
    }
}

// 按比例缩放控件树（只缩放位置与尺寸）。
// 注意：Font.Size 是「点」（1/72 英寸），DPI 感知的进程里 GDI 会自己按显示器 DPI 换算成像素，
// 所以这里绝不能再乘一次缩放系数，否则字会比框大 25%~100%，直接撑破控件被遮住。
static class Ui
{
    public static float S = 1f;   // 当前 UI 缩放系数，自绘控件按它算圆角/内边距

    public static void ScaleControl(Control c, float s)
    {
        var b = c.Bounds;
        c.Bounds = new Rectangle(
            (int)Math.Round(b.X * s),
            (int)Math.Round(b.Y * s),
            (int)Math.Round(b.Width * s),
            (int)Math.Round(b.Height * s));
        foreach (Control child in c.Controls) ScaleControl(child, s);
    }
}

// 深色主题
static class Theme
{
    public static readonly Color Bg = Color.FromArgb(17, 19, 24);
    public static readonly Color Surface = Color.FromArgb(27, 31, 38);
    public static readonly Color SurfaceAlt = Color.FromArgb(24, 28, 34);
    public static readonly Color Border = Color.FromArgb(40, 46, 56);
    public static readonly Color Text = Color.FromArgb(230, 233, 239);
    public static readonly Color Muted = Color.FromArgb(138, 146, 162);
    public static readonly Color Accent = Color.FromArgb(78, 201, 130);
    public static readonly Color Primary = Color.FromArgb(44, 122, 88);
    public static readonly Color PrimaryHover = Color.FromArgb(54, 148, 106);
    public static readonly Color ActiveRow = Color.FromArgb(27, 38, 32);
    public static readonly Color Warn = Color.FromArgb(226, 179, 104);
    public static readonly Color Orange = Color.FromArgb(224, 141, 90);
    public static readonly Color Danger = Color.FromArgb(222, 134, 134);
    public static readonly Color Link = Color.FromArgb(118, 172, 205);

    public static GraphicsPath Path(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 2 || r.Height <= 2) { p.AddRectangle(r); return p; }
        int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Rounded(Graphics g, Rectangle r, int radius, Color fill, Color border)
    {
        using (var path = Path(r, radius))
        {
            if (fill.A != 0) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (border.A != 0) using (var pen = new Pen(border)) g.DrawPath(pen, path);
        }
    }

    public static void Setup(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
    }
}

// 圆角按钮（自绘，带 hover / press）
class UiButton : Button
{
    bool hover, press;
    public bool Primary;

    public UiButton(string text, bool primary)
    {
        Text = text;
        Primary = primary;
        TabStop = false;
        Cursor = Cursors.Hand;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        ForeColor = Theme.Text;
        Font = new Font("Microsoft YaHei UI", 9.5f, primary ? FontStyle.Bold : FontStyle.Regular);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; press = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { press = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { press = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        int radius = (int)Math.Round(7 * Ui.S);

        Color fill, border, fg;
        if (!Enabled)
        {
            fill = Theme.SurfaceAlt; border = Theme.Border; fg = Theme.Muted;
        }
        else if (Primary)
        {
            fill = press ? Color.FromArgb(36, 104, 74) : (hover ? Theme.PrimaryHover : Theme.Primary);
            border = Color.Empty;
            fg = Color.FromArgb(240, 246, 242);
        }
        else
        {
            fill = press ? Color.FromArgb(30, 35, 43) : (hover ? Color.FromArgb(41, 48, 58) : Color.FromArgb(33, 38, 46));
            border = hover ? Color.FromArgb(62, 72, 86) : Theme.Border;
            fg = hover ? Color.White : Theme.Text;
        }

        Theme.Rounded(g, new Rectangle(0, 0, Width - 1, Height - 1), radius, fill, border);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}

// 圆角卡片容器
class CardPanel : Panel
{
    public CardPanel()
    {
        BackColor = Theme.Bg;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        try
        {
            int radius = (int)Math.Round(10 * Ui.S);
            using (var p = Theme.Path(new Rectangle(0, 0, Width, Height), radius))
                Region = new Region(p);
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        var r = ClientRectangle;
        r.Width -= 1;
        r.Height -= 1;
        Theme.Rounded(g, r, (int)Math.Round(10 * Ui.S), Theme.Surface, Theme.Border);
    }
}

// 圆角胶囊标签（用于「当前使用」）
class PillLabel : Control
{
    public bool Ok = true;

    public PillLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);
        var fill = Ok ? Color.FromArgb(24, 38, 30) : Color.FromArgb(38, 26, 30);
        var border = Ok ? Color.FromArgb(46, 78, 58) : Color.FromArgb(76, 46, 50);
        Theme.Rounded(g, new Rectangle(0, 0, Width - 1, Height - 1), (int)Math.Round(9 * Ui.S), fill, border);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), Ok ? Theme.Accent : Theme.Danger,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

// 自绘账号表格（不用 ListView：表头高度、滚动条、选中行底色在 125% 下不受控，会露出白边）
class AccountList : Control
{
    public class Row
    {
        public string Slot, Email, Plan, P5, P7, R5, R7, State;
        public bool Active, Bold;
        public double U5 = -1, U7 = -1;        // 数值化用量（画进度条用），-1 = 无数据
        public Color Color = Theme.Text;       // 账号列（固定白）
        public Color Color5 = Theme.Text;      // 5h 档位色（进度条）
        public Color Color7 = Theme.Text;      // 7d 档位色（进度条）
        public Color StateColor = Theme.Text;  // 状态徽章色
        public string SubDate = "—";           // 会员到期（主行）
        public string SubNote = "";            // 自动续费/到期不续（副行）
        public Color SubNoteColor = Theme.Muted;
        public string CardsText = "—";         // 重置卡（主行）
        public string CardsNote = "";          // 可用 N（副行）
        public Color CardsNoteColor = Theme.Muted;
    }

    static readonly string[] Heads = { "账号", "5h 剩余", "5h 重置", "7d 剩余", "7d 重置", "会员到期", "重置卡", "状态" };
    static readonly int[] Widths = { 240, 96, 112, 96, 112, 148, 96, 120 };
    static readonly int[] Aligns = { 0, 1, 1, 1, 1, 1, 1, 0 };   // 0=左对齐 1=居中，数值列居中更像表格

    public List<Row> Rows = new List<Row>();
    public string ActiveSlot;
    public int SelectedIndex = -1;

    int scroll;
    int hover = -1;

    public AccountList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        TabStop = false;
    }

    public Row SelectedRow
    {
        get { return (SelectedIndex >= 0 && SelectedIndex < Rows.Count) ? Rows[SelectedIndex] : null; }
    }

    int Px(double v) { return (int)Math.Round(v * (Ui.S <= 0f ? 1f : Ui.S)); }
    int HeadH { get { return Px(34); } }
    int RowH { get { return Px(40); } }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Clamp();
    }

    int IndexAt(int y)
    {
        if (y < HeadH) return -1;
        int i = (y - HeadH + scroll) / Math.Max(1, RowH);
        return (i >= 0 && i < Rows.Count) ? i : -1;
    }

    void Clamp()
    {
        int max = Math.Max(0, Rows.Count * RowH - (ClientSize.Height - HeadH));
        if (scroll > max) scroll = max;
        if (scroll < 0) scroll = 0;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.Setup(g);

        using (var b = new SolidBrush(Theme.Surface)) g.FillRectangle(b, ClientRectangle);

        // 表头
        using (var b = new SolidBrush(Theme.SurfaceAlt)) g.FillRectangle(b, new Rectangle(0, 0, ClientSize.Width, HeadH));
        using (var pen = new Pen(Theme.Border)) g.DrawLine(pen, 0, HeadH - 1, ClientSize.Width, HeadH - 1);
        using (var headFont = new Font(Font.FontFamily, Font.Size * 0.93f, FontStyle.Bold))
        {
            int hx = 0;
            for (int i = 0; i < Heads.Length; i++)
            {
                TextRenderer.DrawText(g, Heads[i], headFont,
                    new Rectangle(hx + Px(14), 0, Px(Widths[i]) - Px(20), HeadH), Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    (Aligns[i] == 1 ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
                hx += Px(Widths[i]);
            }
        }

        // 行
        var rowFont = Font;
        Font boldFont = null;
        Font emailFont = null;
        for (int idx = 0; idx < Rows.Count; idx++)
        {
            var r = Rows[idx];
            int y = HeadH + idx * RowH - scroll;
            if (y + RowH <= HeadH || y >= ClientSize.Height) continue;

            bool active = r.Slot != null && ActiveSlot != null && r.Slot == ActiveSlot;
            Color back = (idx % 2 == 1) ? Theme.SurfaceAlt : Theme.Surface;
            if (active) back = Theme.ActiveRow;
            if (idx == SelectedIndex) back = Color.FromArgb(42, 50, 63);
            else if (idx == hover) back = Color.FromArgb(32, 38, 47);

            using (var b = new SolidBrush(back)) g.FillRectangle(b, new Rectangle(0, y, ClientSize.Width, RowH));

            if (active)
            {
                using (var b = new SolidBrush(Theme.Accent))
                    g.FillRectangle(b, Px(4), y + Px(9), Math.Max(2, Px(3)), RowH - Px(18));
            }

            using (var pen = new Pen(Color.FromArgb(32, 37, 45)))
                g.DrawLine(pen, Px(12), y + RowH - 1, ClientSize.Width - Px(12), y + RowH - 1);

            if (r.Bold && boldFont == null)
                boldFont = new Font(Font.FontFamily, Font.Size, FontStyle.Bold);
            if (emailFont == null)
                emailFont = new Font(Font.FontFamily, Font.Size + 0.5f, FontStyle.Regular);
            var font = r.Bold ? boldFont : rowFont;

            // 方案A：文字保持中性（邮箱/百分比白、重置灰），颜色只出现在细进度条和状态徽章上。
            int cx = 0;
            // 账号列：略大字号、恒白、垂直居中
            TextRenderer.DrawText(g, r.Email ?? "", r.Bold ? boldFont : emailFont,
                new Rectangle(cx + Px(14), y, Px(Widths[0]) - Px(20), RowH), r.Color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
            cx += Px(Widths[0]);
            // 5h 已用：白色数字居上 + 下方细进度条按档位上色
            DrawPct(g, r.P5, r.U5, r.Color5, font, cx, y, Px(Widths[1])); cx += Px(Widths[1]);
            // 5h 重置：次级灰、居中
            TextRenderer.DrawText(g, r.R5 ?? "", font,
                new Rectangle(cx, y, Px(Widths[2]), RowH), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
            cx += Px(Widths[2]);
            // 7d 已用
            DrawPct(g, r.P7, r.U7, r.Color7, font, cx, y, Px(Widths[3])); cx += Px(Widths[3]);
            // 7d 重置
            TextRenderer.DrawText(g, r.R7 ?? "", font,
                new Rectangle(cx, y, Px(Widths[4]), RowH), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
            cx += Px(Widths[4]);
            // 会员到期：日期主行 + 续费状态副行
            DrawTwoLine(g, r.SubDate, Theme.Text, r.SubNote, r.SubNoteColor, font, cx, y, Px(Widths[5]));
            cx += Px(Widths[5]);
            // 重置卡：总数主行 + 可用数副行
            DrawTwoLine(g, r.CardsText, Theme.Text, r.CardsNote, r.CardsNoteColor, font, cx, y, Px(Widths[6]));
            cx += Px(Widths[6]);
            // 状态：小圆角徽章（淡色底 + 同色字）
            DrawBadge(g, r.State, r.StateColor, font, cx, y, Px(Widths[7]));
        }

        if (boldFont != null) boldFont.Dispose();
        if (emailFont != null) emailFont.Dispose();
    }

    // 百分比：白色数字居上，下方一条 3px 细进度条按档位上色（颜色只占一条线，不刷整格）。
    void DrawPct(Graphics g, string text, double u, Color band, Font f, int cx, int y, int cw)
    {
        TextRenderer.DrawText(g, text ?? "", f,
            new Rectangle(cx, y + Px(3), cw, Px(20)), Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
        int tw = Px(64), th = Math.Max(2, Px(3));
        int tx = cx + (cw - tw) / 2, ty = y + Px(28);
        using (var b = new SolidBrush(Theme.Border)) g.FillRectangle(b, tx, ty, tw, th);
        if (u >= 0)
        {
            int fw = (int)Math.Round(tw * Math.Min(100.0, Math.Max(0.0, u)) / 100.0);
            if (u > 0 && fw < Px(2)) fw = Px(2);
            if (fw > 0) using (var b = new SolidBrush(band)) g.FillRectangle(b, tx, ty, fw, th);
        }
    }

    // 两行式单元格：主行白字、副行小字着色（会员到期/重置卡用），与 DrawPct 同节奏。
    void DrawTwoLine(Graphics g, string main, Color mainColor, string note, Color noteColor, Font f, int cx, int y, int cw)
    {
        TextRenderer.DrawText(g, main ?? "", f,
            new Rectangle(cx, y + Px(3), cw, Px(20)), mainColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
        if (!string.IsNullOrEmpty(note))
        {
            using (var nf = new Font(f.FontFamily, f.Size * 0.82f))
                TextRenderer.DrawText(g, note, nf,
                    new Rectangle(cx, y + Px(22), cw, Px(15)), noteColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
        }
    }

    // 状态徽章：淡色底 + 同色描边 + 同色字的小圆角胶囊，整行唯一的色块。
    void DrawBadge(Graphics g, string state, Color c, Font f, int cx, int y, int cw)
    {
        string s = state ?? "";
        if (s.StartsWith("● ")) s = s.Substring(2);   // 徽章本身已带颜色，去掉圆点前缀
        if (s.Length == 0) return;
        int h = Px(22);
        Size ts = TextRenderer.MeasureText(g, s, f);
        int w = Math.Min(cw - Px(20), ts.Width + Px(20));
        var rect = new Rectangle(cx + Px(14), y + (RowH - h) / 2, w, h);
        Theme.Rounded(g, rect, h / 2, Color.FromArgb(34, c), Color.FromArgb(70, c));
        TextRenderer.DrawText(g, s, f, rect, c,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int idx = IndexAt(e.Y);
        if (idx != hover) { hover = idx; Invalidate(); }
        Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        int idx = IndexAt(e.Y);
        if (idx >= 0 && idx != SelectedIndex) { SelectedIndex = idx; Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        scroll -= (e.Delta > 0 ? Px(40) : -Px(40));
        Clamp();
        Invalidate();
        base.OnMouseWheel(e);
    }
}


public class AuthSlot
{
    public string Slot;
    public string Email;
    public string Plan;
    public string AccountId;
    public string AuthPath;
    public Dictionary<string, object> Auth;
}

public static class Json
{
    public static object Parse(string s)
    {
        var ser = new JavaScriptSerializer();
        ser.MaxJsonLength = int.MaxValue;
        return ser.DeserializeObject(s);
    }

    public static string Write(object o)
    {
        var ser = new JavaScriptSerializer();
        ser.MaxJsonLength = int.MaxValue;
        return ser.Serialize(o);
    }

    public static Dictionary<string, object> Map(object o)
    {
        return o as Dictionary<string, object>;
    }

    public static string Str(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.ContainsKey(key) || d[key] == null) return null;
        return Convert.ToString(d[key]);
    }

    public static long Long(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.ContainsKey(key) || d[key] == null) return 0;
        try { return Convert.ToInt64(d[key]); } catch { return 0; }
    }

    public static decimal Dec(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.ContainsKey(key) || d[key] == null) return 0;
        try { return Convert.ToDecimal(d[key]); } catch { return 0; }
    }

    public static bool Bool(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.ContainsKey(key) || d[key] == null) return false;
        try { return Convert.ToBoolean(d[key]); } catch { return false; }
    }
}

public class Manager
{
    public const string ClientId = "app_EMoamEEZ73f0CkXaXp7hrann";
    public const string UsageUrl = "https://chatgpt.com/backend-api/wham/usage";
    public const string AccountsUrl = "https://chatgpt.com/backend-api/accounts/check/v4-2023-04-27";
    public const string CardCreditsUrl = "https://chatgpt.com/backend-api/wham/rate-limit-reset-credits";
    public const string TokenUrl = "https://auth.openai.com/oauth/token";
    public const string AppId = "OpenAI.Codex_2p2nqsd0c76g0!App";

    public string Root;
    public string AccDir { get { return Path.Combine(Root, "accounts"); } }
    public string IndexPath { get { return Path.Combine(Root, "accounts.json"); } }
    public string SettingsPath { get { return Path.Combine(Root, "settings.json"); } }
    public string CodexHome;
    public string LiveAuth { get { return Path.Combine(CodexHome, "auth.json"); } }

    public Manager(string root)
    {
        Root = root;
        CodexHome = ResolveCodexHome();
    }

    // 自动探测 Codex 数据目录：settings.json 手动指定 > 环境变量 CODEX_HOME > %USERPROFILE%\.codex
    public string ResolveCodexHome()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var st = Json.Map(Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8)));
                var manual = Json.Str(st, "codex_home");
                if (!string.IsNullOrEmpty(manual) && Directory.Exists(manual)) return manual;
            }
        }
        catch { }

        var env = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;

        var def = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        if (Directory.Exists(def)) return def;

        // 兜底：找一找常见位置
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "codex");
        if (Directory.Exists(local)) return local;

        return def;
    }

    public void SetCodexHome(string path)
    {
        Dictionary<string, object> st = new Dictionary<string, object>();
        if (File.Exists(SettingsPath))
        {
            try { st = Json.Map(Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8))) ?? st; } catch { }
        }
        st["codex_home"] = path;
        WriteAuth(SettingsPath, st);
        CodexHome = path;
    }

    // ---------- 基础读写 ----------
    public Dictionary<string, object> ReadAuth(string path)
    {
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path, Encoding.UTF8);
        return Json.Map(Json.Parse(text));
    }

    public void WriteAuth(string path, object obj)
    {
        var text = Json.Write(obj);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
    }

    public List<AuthSlot> LoadIndex()
    {
        var list = new List<AuthSlot>();
        if (!File.Exists(IndexPath)) return list;
        var raw = Json.Parse(File.ReadAllText(IndexPath, Encoding.UTF8));
        var arr = raw as object[];
        if (arr == null)
        {
            var single = Json.Map(raw);
            if (single == null) return list;
            arr = new object[] { single };
        }
        foreach (var o in arr)
        {
            var d = Json.Map(o);
            if (d == null) continue;
            var slot = new AuthSlot
            {
                Slot = Json.Str(d, "slot"),
                Email = Json.Str(d, "email"),
                Plan = Json.Str(d, "plan"),
                AccountId = Json.Str(d, "account_id"),
                AuthPath = Json.Str(d, "auth_path")
            };
            // 索引里的 auth_path 可能指向旧的程序目录（换盘/换目录/换机器后失效）。
            // 规则：存的原路径还在就用它；否则按槽名到本程序的 accounts\ 里找，实现目录迁移自愈。
            var localPath = string.IsNullOrEmpty(slot.Slot) ? null : Path.Combine(AccDir, slot.Slot + ".json");
            if (!string.IsNullOrEmpty(localPath) && File.Exists(localPath))
            {
                slot.AuthPath = localPath;
            }
            list.Add(slot);
        }
        return list;
    }

    public void SaveIndex(List<AuthSlot> list)
    {
        var arr = new List<object>();
        foreach (var a in list)
        {
            var d = new Dictionary<string, object>();
            d["slot"] = a.Slot;
            d["email"] = a.Email;
            d["plan"] = a.Plan;
            d["account_id"] = a.AccountId;
            d["source"] = "manual";
            d["auth_path"] = a.AuthPath;
            arr.Add(d);
        }
        WriteAuth(IndexPath, arr);
    }

    // ---------- 令牌 ----------
    public static Dictionary<string, object> Claims(string jwt)
    {
        try
        {
            if (string.IsNullOrEmpty(jwt)) return null;
            var parts = jwt.Split('.');
            if (parts.Length < 2) return null;
            var p = parts[1].Replace('-', '+').Replace('_', '/');
            while (p.Length % 4 != 0) p += "=";
            var bytes = Convert.FromBase64String(p);
            return Json.Map(Json.Parse(Encoding.UTF8.GetString(bytes)));
        }
        catch { return null; }
    }

    public static string EmailOf(Dictionary<string, object> auth)
    {
        var c = Claims(Tokens(auth, "id_token"));
        return c == null ? null : Json.Str(c, "email");
    }

    public static string AccountIdOf(Dictionary<string, object> auth)
    {
        var t = Json.Map(TokensMap(auth));
        return t == null ? null : Json.Str(t, "account_id");
    }

    public static string PlanOf(Dictionary<string, object> auth)
    {
        var c = Claims(Tokens(auth, "id_token"));
        if (c == null) return "";
        var auth2 = Json.Map(Json.Parse("{}"));
        object v;
        if (c.TryGetValue("https://api.openai.com/auth", out v))
        {
            var sub = Json.Map(v);
            if (sub != null && sub.ContainsKey("chatgpt_plan_type")) return Convert.ToString(sub["chatgpt_plan_type"]);
        }
        return "";
    }

    static object TokensMap(Dictionary<string, object> auth)
    {
        if (auth == null || !auth.ContainsKey("tokens")) return null;
        return auth["tokens"];
    }

    public static string Tokens(Dictionary<string, object> auth, string key)
    {
        var t = Json.Map(TokensMap(auth));
        return t == null ? null : Json.Str(t, key);
    }

    public static void SetTokens(Dictionary<string, object> auth, string key, string value)
    {
        var t = Json.Map(TokensMap(auth));
        if (t != null) t[key] = value;
    }

    public long AccessExp(Dictionary<string, object> auth)
    {
        var c = Claims(Tokens(auth, "access_token"));
        return c == null ? 0 : Json.Long(c, "exp");
    }

    // ---------- 通用连接协商（不特化任何机器）----------
    // 候选路径按优先级：settings.proxy 手动指定 > 系统代理(IE/WinINET) > 环境变量代理 >
    // 本地监听的常见代理端口 > 直连。逐条尝试，网络/TLS 失败自动换下一条；
    // HTTP 4xx/5xx 属服务器应答（鉴权/限流），不换路径。选中者缓存并在状态栏输出。
    // 无代理的机器（如家人电脑）只会命中"直连"，行为与原来一致。
    public class Conn { public string Label; public IWebProxy Proxy; }
    List<Conn> connCache; DateTime connCacheAt; Conn preferred;
    public string LastConnLabel = "";
    static readonly int[] ProbePorts = { 7897, 7890, 7891, 7893, 10809, 10808, 1080, 8080, 8118, 2080, 1087, 33210 };

    static bool PortOpen(int port)
    {
        try
        {
            using (var c = new System.Net.Sockets.TcpClient())
            {
                var ar = c.BeginConnect("127.0.0.1", port, null, null);
                bool ok = ar.AsyncWaitHandle.WaitOne(200);
                if (ok && c.Connected) { c.EndConnect(ar); return true; }
            }
        }
        catch { }
        return false;
    }

    List<Conn> DiscoverConns()
    {
        if (connCache != null && (DateTime.UtcNow - connCacheAt).TotalSeconds < 60) return connCache;
        var list = new List<Conn>();
        var seen = new HashSet<string>();
        try
        {
            if (File.Exists(SettingsPath))
            {
                var st = Json.Map(Json.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8)));
                if (st != null && st.ContainsKey("proxy"))
                {
                    var pu = Json.Str(st, "proxy");
                    if (!string.IsNullOrEmpty(pu)) { list.Add(new Conn { Label = "手动代理", Proxy = new WebProxy(pu, true) }); seen.Add(pu); }
                }
            }
        }
        catch { }
        try
        {
            var sp = WebRequest.GetSystemWebProxy();
            var target = new Uri(UsageUrl);
            var via = sp.GetProxy(target);
            if (via != null && via != target && !seen.Contains(via.ToString()))
            { list.Add(new Conn { Label = "系统代理", Proxy = new WebProxy(via, true) }); seen.Add(via.ToString()); }
        }
        catch { }
        string[] evs = { "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY" };
        for (int i = 0; i < evs.Length; i++)
        {
            var v = Environment.GetEnvironmentVariable(evs[i]);
            if (!string.IsNullOrEmpty(v) && !seen.Contains(v))
            {
                if (!v.Contains("://")) v = "http://" + v;
                list.Add(new Conn { Label = "环境变量代理", Proxy = new WebProxy(v, true) }); seen.Add(v);
            }
        }
        for (int i = 0; i < ProbePorts.Length; i++)
        {
            if (PortOpen(ProbePorts[i]))
            {
                var addr = "http://127.0.0.1:" + ProbePorts[i];
                if (!seen.Contains(addr)) { list.Add(new Conn { Label = "本地代理 :" + ProbePorts[i], Proxy = new WebProxy(addr, true) }); seen.Add(addr); }
            }
        }
        list.Add(new Conn { Label = "直连", Proxy = null });
        connCache = list; connCacheAt = DateTime.UtcNow;
        return list;
    }

    // 发送并自动 failover；build 按候选路径构造请求（含写 body）。
    HttpWebResponse SendWithFailover(Func<Conn, HttpWebRequest> build)
    {
        var list = DiscoverConns();
        var ordered = new List<Conn>();
        if (preferred != null) ordered.Add(preferred);
        for (int i = 0; i < list.Count; i++) if (list[i] != preferred) ordered.Add(list[i]);
        WebException last = null;
        for (int i = 0; i < ordered.Count; i++)
        {
            var c = ordered[i];
            try
            {
                var req = build(c);
                var resp = (HttpWebResponse)req.GetResponse();
                preferred = c; LastConnLabel = c.Label;
                return resp;
            }
            catch (WebException ex)
            {
                if (ex.Response != null) throw;   // 服务器应答：路径没问题，不切换
                last = ex;
                LogConnFail(c.Label, ex);
            }
        }
        connCacheAt = DateTime.MinValue;   // 全失败：下次重新探测
        if (last != null) throw last;
        throw new WebException("无可用连接路径");
    }

    void LogConnFail(string label, Exception ex)
    {
        try
        {
            File.AppendAllText(Path.Combine(Root, "refresh-log.txt"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + label + " | " + ex.Message + Environment.NewLine,
                Encoding.UTF8);
        }
        catch { }
    }

    // 续期拿到了新 token 后：若该账号就是 Codex 当前登录的账号，必须同步写回 auth.json。
    // 否则槽里是新链、Codex 手里是旧链，谁先续期谁把对方顶掉（refresh_token_reused 互踢），
    // 表现就是"收录过一段时间又变成需重新登录"。
    void SyncLiveIfSame(Dictionary<string, object> auth)
    {
        try
        {
            if (auth == null) return;
            var id = AccountIdOf(auth);
            if (string.IsNullOrEmpty(id)) return;
            var live = ReadAuth(LiveAuth);
            if (live == null) return;
            if (!string.Equals(id, AccountIdOf(live), StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(LiveAuth))
                File.Copy(LiveAuth, Path.Combine(Root, "auth.json.prev"), true);
            WriteAuth(LiveAuth, auth);
        }
        catch { }
    }

    public bool Refresh(AuthSlot slot)
    {
        var auth = slot.Auth ?? ReadAuth(slot.AuthPath);
        if (auth == null) return false;
        var rt = Tokens(auth, "refresh_token");
        if (string.IsNullOrEmpty(rt)) return false;
        try
        {
            var body = "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(rt) +
                       "&client_id=" + Uri.EscapeDataString(ClientId) +
                       "&scope=" + Uri.EscapeDataString("openid profile email");
            var data = Encoding.UTF8.GetBytes(body);
            string respText;
            using (var resp = SendWithFailover(delegate(Conn c)
            {
                var req = (HttpWebRequest)WebRequest.Create(TokenUrl);
                req.Proxy = c.Proxy;
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;   // 不设的话读响应默认能挂 5 分钟，自动刷新会一直占着 busy
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                return req;
            }))
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                respText = sr.ReadToEnd();
            var d = Json.Map(Json.Parse(respText));
            if (d == null || !d.ContainsKey("access_token")) return false;
            SetTokens(auth, "access_token", Json.Str(d, "access_token"));
            if (d.ContainsKey("refresh_token") && d["refresh_token"] != null)
                SetTokens(auth, "refresh_token", Json.Str(d, "refresh_token"));
            if (d.ContainsKey("id_token") && d["id_token"] != null)
                SetTokens(auth, "id_token", Json.Str(d, "id_token"));
            auth["last_refresh"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            WriteAuth(slot.AuthPath, auth);
            slot.Auth = auth;
            SyncLiveIfSame(auth);   // 如果这正是 Codex 当前登录的账号，同步回 auth.json，避免两边 token 链互顶
            return true;
        }
        catch (Exception ex)
        {
            LastRefreshError = ex.Message;
            LastRefreshAuthFail = IsAuthFail(ex);
            var wex = ex as WebException;
            if (wex != null)
            {
                var hr = wex.Response as HttpWebResponse;
                if (hr != null)
                {
                    try
                    {
                        using (var sr2 = new StreamReader(hr.GetResponseStream(), Encoding.UTF8))
                        {
                            var txt = sr2.ReadToEnd();
                            if (txt.IndexOf("refresh_token_reused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                txt.IndexOf("invalid_grant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                txt.IndexOf("token_expired", StringComparison.OrdinalIgnoreCase) >= 0)
                                LastRefreshAuthFail = true;
                        }
                    }
                    catch { }
                }
            }
            return false;
        }
    }

    // ---------- 订阅信息（会员到期 / 重置卡）----------
    public class SubInfo
    {
        public DateTime Expires = DateTime.MinValue;
        public bool WillRenew;
        public bool Active;
        public int Cards = -1;        // 重置卡总数
        public int CardsUsable = -1;  // 当前可用重置卡
        public DateTime CardNextExpiry = DateTime.MinValue;   // 最近一张可用卡的到期时间
        public DateTime Fetched = DateTime.MinValue;
    }
    Dictionary<string, SubInfo> subCache = new Dictionary<string, SubInfo>();

    public SubInfo GetSubInfo(string slot)
    {
        SubInfo si;
        if (subCache.TryGetValue(slot, out si)) return si;
        return null;
    }

    // 订阅变化慢，10 分钟拉一次就够；失败保留旧值不清空。
    public void RefreshSub(AuthSlot slot, Dictionary<string, object> usage)
    {
        SubInfo si;
        if (!subCache.TryGetValue(slot.Slot, out si)) { si = new SubInfo(); subCache[slot.Slot] = si; }

        // 重置卡随用量接口一起来，每次刷新都更新
        if (usage != null && usage.ContainsKey("rate_limit_reset_credits"))
        {
            var rc = Json.Map(usage["rate_limit_reset_credits"]);
            if (rc != null)
            {
                si.Cards = (int)Json.Long(rc, "available_count");
                si.CardsUsable = (int)Json.Long(rc, "applicable_available_count");
            }
        }

        if (si.Expires != DateTime.MinValue && (DateTime.UtcNow - si.Fetched).TotalMinutes < 10) return;
        try
        {
            Dictionary<string, object> acc = null;
            using (var resp = SendWithFailover(delegate(Conn c)
            {
                var req = (HttpWebRequest)WebRequest.Create(AccountsUrl);
                req.Proxy = c.Proxy;
                req.Method = "GET";
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                req.UserAgent = "codex_cli_rs/0.48.0";
                req.Accept = "application/json";
                req.Headers["Authorization"] = "Bearer " + Tokens(slot.Auth, "access_token");
                req.Headers["chatgpt-account-id"] = Tokens(slot.Auth, "account_id");
                req.Headers["originator"] = "codex_cli_rs";
                return req;
            }))
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                acc = Json.Map(Json.Parse(sr.ReadToEnd()));

            var accounts = acc != null && acc.ContainsKey("accounts") ? Json.Map(acc["accounts"]) : null;
            if (accounts == null) return;
            var accId = Tokens(slot.Auth, "account_id");
            Dictionary<string, object> entry = null;
            if (!string.IsNullOrEmpty(accId) && accounts.ContainsKey(accId)) entry = Json.Map(accounts[accId]);
            if (entry == null)
            {
                foreach (var kv in accounts)
                {
                    var e = Json.Map(kv.Value);
                    if (e != null && e.ContainsKey("entitlement")) { entry = e; break; }
                }
            }
            var ent = entry != null && entry.ContainsKey("entitlement") ? Json.Map(entry["entitlement"]) : null;
            var las = entry != null && entry.ContainsKey("last_active_subscription") ? Json.Map(entry["last_active_subscription"]) : null;
            if (ent != null)
            {
                var exp = Json.Str(ent, "expires_at");
                DateTime dt;
                if (!string.IsNullOrEmpty(exp) && DateTime.TryParse(exp, null, System.Globalization.DateTimeStyles.RoundtripKind, out dt))
                    si.Expires = dt.ToLocalTime();
                si.Active = Json.Bool(ent, "has_active_subscription");
                si.WillRenew = las != null ? Json.Bool(las, "will_renew") : Json.Bool(ent, "will_renew");
                si.Fetched = DateTime.UtcNow;
            }
        }
        catch (Exception ex) { LogConnFail("订阅 " + slot.Slot, ex); }

        // 重置卡明细：取最近一张可用卡的到期时间（与订阅同周期，10 分钟一次）
        try
        {
            using (var resp2 = SendWithFailover(delegate(Conn c)
            {
                var req = (HttpWebRequest)WebRequest.Create(CardCreditsUrl);
                req.Proxy = c.Proxy;
                req.Method = "GET";
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                req.UserAgent = "codex_cli_rs/0.48.0";
                req.Accept = "application/json";
                req.Headers["Authorization"] = "Bearer " + Tokens(slot.Auth, "access_token");
                req.Headers["chatgpt-account-id"] = Tokens(slot.Auth, "account_id");
                req.Headers["originator"] = "codex_cli_rs";
                return req;
            }))
            using (var sr2 = new StreamReader(resp2.GetResponseStream(), Encoding.UTF8))
            {
                var cd = Json.Map(Json.Parse(sr2.ReadToEnd()));
                var arr = cd != null && cd.ContainsKey("credits") ? cd["credits"] as object[] : null;
                DateTime next = DateTime.MinValue;
                if (arr != null)
                {
                    foreach (var o in arr)
                    {
                        var m = Json.Map(o);
                        if (m == null || Json.Str(m, "status") != "available") continue;
                        var es = Json.Str(m, "expires_at");
                        DateTime dt;
                        if (!string.IsNullOrEmpty(es) && DateTime.TryParse(es, null, System.Globalization.DateTimeStyles.RoundtripKind, out dt))
                        {
                            dt = dt.ToLocalTime();
                            if (next == DateTime.MinValue || dt < next) next = dt;
                        }
                    }
                }
                si.CardNextExpiry = next;
            }
        }
        catch (Exception ex) { LogConnFail("重置卡 " + slot.Slot, ex); }
    }

    public void EnsureFresh(AuthSlot slot)
    {
        var auth = slot.Auth ?? ReadAuth(slot.AuthPath);
        if (auth == null) return;
        slot.Auth = auth;
        var exp = AccessExp(auth);
        var now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
        if (exp > 0 && exp - now < 300) Refresh(slot);
    }

    // ---------- 用量 ----------
    public Dictionary<string, object> GetUsage(Dictionary<string, object> auth)
    {
        using (var resp = SendWithFailover(delegate(Conn c)
        {
            var req = (HttpWebRequest)WebRequest.Create(UsageUrl);
            req.Proxy = c.Proxy;
            req.Method = "GET";
            req.Timeout = 25000;
            req.ReadWriteTimeout = 25000;
            req.UserAgent = "codex_cli_rs/0.48.0";
            req.Accept = "application/json";
            req.Headers["Authorization"] = "Bearer " + Tokens(auth, "access_token");
            req.Headers["chatgpt-account-id"] = Tokens(auth, "account_id");
            req.Headers["originator"] = "codex_cli_rs";
            return req;
        }))
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            return Json.Map(Json.Parse(sr.ReadToEnd()));
    }

    public static string ResetText(long seconds)
    {
        if (seconds <= 0) return "-";
        var span = TimeSpan.FromSeconds(seconds);
        if (span.TotalDays >= 1) return string.Format("{0}天{1}小时", span.Days, span.Hours);
        if (span.TotalHours >= 1) return string.Format("{0}小时{1}分", span.Hours, span.Minutes);
        return string.Format("{0}分", span.Minutes);
    }

    public class UsageRow
    {
        public string Slot;
        public string Email;
        public string Plan;
        public string P5 = "…";
        public string P7 = "…";
        public string R5 = "-";
        public string R7 = "-";
        public bool Active;
        public string Err;
        public bool Stale;   // 本次刷新失败但保留上次成功数据
        public bool NeedLogin;   // 登录态已失效（refresh_token 被别处顶掉/吊销），必须重新登录
        public SubInfo Sub;      // 会员到期 / 重置卡
    }
    Dictionary<string, UsageRow> lastGood = new Dictionary<string, UsageRow>();
    public string LastRefreshError;
    public bool LastRefreshAuthFail;

    // 判断异常是不是"鉴权失效"（而不是网络抖动）：401，或 refresh_token 已被用掉/作废。
    static bool IsAuthFail(Exception ex)
    {
        var we = ex as WebException;
        if (we != null)
        {
            var hr = we.Response as HttpWebResponse;
            if (hr != null && hr.StatusCode == HttpStatusCode.Unauthorized) return true;
            if (we.Message != null &&
                (we.Message.IndexOf("refresh_token_reused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 we.Message.IndexOf("invalid_grant", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 we.Message.IndexOf("token_expired", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
        }
        return false;
    }

    static void FillUsage(UsageRow row, Dictionary<string, object> u)
    {
        if (u == null || !u.ContainsKey("rate_limit")) return;
        var rl = Json.Map(u["rate_limit"]);
        if (rl != null && rl.ContainsKey("primary_window"))
        {
            var w = Json.Map(rl["primary_window"]);
            row.P5 = Json.Dec(w, "used_percent").ToString("0.##") + "%";
            row.R5 = ResetText(Json.Long(w, "reset_after_seconds"));
        }
        if (rl != null && rl.ContainsKey("secondary_window"))
        {
            var w2 = Json.Map(rl["secondary_window"]);
            row.P7 = Json.Dec(w2, "used_percent").ToString("0.##") + "%";
            row.R7 = ResetText(Json.Long(w2, "reset_after_seconds"));
        }
    }

    // 自愈：登录态被别处顶掉时，如果 Codex 当前登录的正好就是这个账号，
    // 直接采用它 auth.json 里的新登录态（同一账号才认，绝不串号）。
    bool TryAdoptLiveAuth(AuthSlot slot)
    {
        try
        {
            var live = ReadAuth(LiveAuth);
            if (live == null) return false;
            var liveId = AccountIdOf(live);
            if (string.IsNullOrEmpty(liveId)) return false;
            if (!string.Equals(liveId, slot.AccountId, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrEmpty(Tokens(live, "refresh_token"))) return false;
            WriteAuth(slot.AuthPath, live);
            slot.Auth = live;
            return true;
        }
        catch { return false; }
    }

    public List<UsageRow> RefreshUsage()
    {
        var liveId = AccountIdOf(ReadAuth(LiveAuth));
        var rows = new List<UsageRow>();
        foreach (var slot in LoadIndex())
        {
            var auth = ReadAuth(slot.AuthPath);
            if (auth == null) continue;
            var row = new UsageRow
            {
                Slot = slot.Slot,
                Email = EmailOf(auth),
                Plan = PlanOf(auth),
                Active = AccountIdOf(auth) == liveId
            };
            bool needLogin = false;
            try
            {
                slot.Auth = auth;
                LastRefreshAuthFail = false;
                EnsureFresh(slot);
                if (LastRefreshAuthFail) needLogin = true;   // refresh_token 已被别处用掉/作废

                Dictionary<string, object> u = null;
                if (!needLogin)
                {
                    try { u = GetUsage(slot.Auth ?? auth); }
                    catch (Exception exu)
                    {
                        if (!IsAuthFail(exu)) throw;   // 网络抖动交给外层保留旧数据
                        // 服务端已吊销 access_token（就算本地 exp 还没到也会 401 token_expired）：强制换一次再试
                        LastRefreshAuthFail = false;
                        if (!Refresh(slot))
                        {
                            if (LastRefreshAuthFail) needLogin = true;
                            else throw;
                        }
                        else
                        {
                            LastRefreshAuthFail = false;
                            u = GetUsage(slot.Auth ?? auth);
                        }
                    }
                }

                if (!needLogin)
                {
                    FillUsage(row, u);
                    if (row.P5 != "…")
                    {
                        lastGood[row.Slot] = row;   // 记住这次成功，供下次失败时保留
                        RefreshSub(slot, u);        // 重置卡每次都更新；会员到期 10 分钟拉一次
                    }
                }
            }
            catch (Exception ex)
            {
                if (IsAuthFail(ex) || LastRefreshAuthFail) needLogin = true;
                else
                {
                    UsageRow prev;
                    if (lastGood.TryGetValue(row.Slot, out prev))
                    {
                        // 网络抖动：保留上次成功的数字/进度条，只标"暂不可刷新"，不清空
                        row.P5 = prev.P5; row.P7 = prev.P7; row.R5 = prev.R5; row.R7 = prev.R7;
                        row.Stale = true;
                    }
                    else
                    {
                        row.P5 = "—"; row.P7 = "—"; row.Err = ex.Message;
                    }
                }
                LogConnFail("账号 " + row.Slot, ex);
            }

            if (needLogin && TryAdoptLiveAuth(slot))
            {
                // Codex 现在登录的就是这个账号 → 用它的新登录态重试一次，不需要人工收录
                needLogin = false;
                LastRefreshAuthFail = false;
                try
                {
                    LastRefreshAuthFail = false;
                    EnsureFresh(slot);   // 新链也要按需续期
                    var u2 = GetUsage(slot.Auth);
                    row.P5 = "…"; row.P7 = "…"; row.R5 = "-"; row.R7 = "-"; row.Err = null;
                    FillUsage(row, u2);
                    if (row.P5 == "…") needLogin = true;
                    else { lastGood[row.Slot] = row; RefreshSub(slot, u2); }
                }
                catch (Exception ex2)
                {
                    if (IsAuthFail(ex2) || LastRefreshAuthFail) needLogin = true;
                    else
                    {
                        UsageRow prev2;
                        if (lastGood.TryGetValue(row.Slot, out prev2))
                        {
                            row.P5 = prev2.P5; row.P7 = prev2.P7; row.R5 = prev2.R5; row.R7 = prev2.R7;
                            row.Stale = true;
                        }
                        else { row.P5 = "—"; row.P7 = "—"; row.Err = ex2.Message; }
                    }
                    LogConnFail("账号 " + row.Slot + "(自愈重试)", ex2);
                }
            }
            if (needLogin)
            {
                // 登录态失效时不能"保留上次数字"——那会显示成满额度，误导。清空并明确提示重新登录。
                row.P5 = "—"; row.P7 = "—"; row.R5 = "-"; row.R7 = "-";
                row.Stale = false;
                row.NeedLogin = true;
                row.Err = string.IsNullOrEmpty(LastRefreshError) ? "登录态已失效" : LastRefreshError;
                lastGood.Remove(row.Slot);
            }
            rows.Add(row);
            row.Sub = GetSubInfo(row.Slot);
        }
        return rows;
    }

    // ---------- 动作 ----------
    public static void StopCodex()
    {
        foreach (var name in new[] { "ChatGPT", "codex", "codex-code-mode-host", "codex-computer-use-swift" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }
        System.Threading.Thread.Sleep(1500);
    }

    public static void StartCodex()
    {
        try { Process.Start("shell:AppsFolder\\" + AppId); } catch { }
    }

    // ---------- 项目/会话归属跨账号携带 ----------
    // Codex 把「项目列表 + 会话归属」按账号分桶存在 .codex-global-state.json：
    // 当前账号写顶层，其他账号塞在 electron-account-renderer-state-v1.inactive.<hash>.globals。
    // 切号后新账号的桶是空的，侧边栏就会看不到项目与会话，因此这里把各桶并回顶层。
    static Dictionary<string, object> MapOf(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.ContainsKey(key)) return null;
        return d[key] as Dictionary<string, object>;
    }

    static List<object> ListOf(Dictionary<string, object> d, string key)
    {
        if (d == null || !d.ContainsKey(key)) return null;
        var arr = d[key] as object[];
        if (arr == null) return null;
        return new List<object>(arr);
    }

    static void MergeInto(Dictionary<string, object> target, Dictionary<string, object> source)
    {
        if (target == null || source == null) return;
        foreach (var kv in source)
        {
            if (!target.ContainsKey(kv.Key)) target[kv.Key] = kv.Value;
        }
    }

    public void CarryOverProjectState(Action<string> status)
    {
        var statePath = Path.Combine(CodexHome, ".codex-global-state.json");
        if (!File.Exists(statePath)) return;

        Dictionary<string, object> root;
        try { root = Json.Map(Json.Parse(File.ReadAllText(statePath, Encoding.UTF8))); }
        catch { return; }
        if (root == null) return;

        var projects = MapOf(root, "local-projects");
        if (projects == null) projects = new Dictionary<string, object>();
        var assigns = MapOf(root, "thread-project-assignments");
        if (assigns == null) assigns = new Dictionary<string, object>();
        var orderList = ListOf(root, "project-order");
        if (orderList == null) orderList = new List<object>();
        var selected = root.ContainsKey("selected-project") ? root["selected-project"] : null;

        int buckets = 0;
        var ars = MapOf(root, "electron-account-renderer-state-v1");
        var inactive = MapOf(ars, "inactive");
        if (inactive != null)
        {
            foreach (var entry in inactive)
            {
                var bucket = entry.Value as Dictionary<string, object>;
                if (bucket == null) continue;
                var globals = MapOf(bucket, "globals");
                if (globals == null) continue;
                buckets++;

                MergeInto(projects, MapOf(globals, "local-projects"));
                MergeInto(assigns, MapOf(globals, "thread-project-assignments"));

                var srcOrder = ListOf(globals, "project-order");
                if (srcOrder != null)
                {
                    foreach (var o in srcOrder)
                    {
                        if (!orderList.Contains(o)) orderList.Add(o);
                    }
                }
                if (selected == null && globals.ContainsKey("selected-project")) selected = globals["selected-project"];
            }
        }

        if (buckets == 0 && projects.Count == 0) return;

        root["local-projects"] = projects;
        root["thread-project-assignments"] = assigns;
        if (orderList.Count > 0) root["project-order"] = orderList.ToArray();
        if (selected != null) root["selected-project"] = selected;

        try
        {
            var bak = Path.Combine(Root, "global-state.prev.json");
            File.Copy(statePath, bak, true);
            var text = Json.Write(root);
            var tmp = statePath + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(statePath)) File.Delete(statePath);
            File.Move(tmp, statePath);
            if (status != null) status(string.Format("已携带 {0} 个项目、{1} 条会话归属", projects.Count, assigns.Count));
        }
        catch { }
    }

    public string Switch(string slotName, Action<string> status)
    {
        var index = LoadIndex();
        var target = index.FirstOrDefault(x => x.Slot == slotName);
        if (target == null) throw new Exception("找不到账号 " + slotName);

        if (status != null) status("正在关闭 Codex…");
        StopCodex();

        var cur = ReadAuth(LiveAuth);
        var curId = AccountIdOf(cur);
        if (!string.IsNullOrEmpty(curId))
        {
            var owner = index.FirstOrDefault(x => x.AccountId == curId);
            if (owner != null)
            {
                // 一律回写：不管是切到别的号还是切回自己，session 里刷新过的新 token 必须先落到槽里，
                // 否则下一步 WriteAuth(LiveAuth, 旧副本) 会把新 refresh_token 顶掉，下次续期就 401。
                WriteAuth(owner.AuthPath, cur);
                if (status != null) status("已回写 " + EmailOf(cur) + " 的登录态");
            }
        }

        target.Auth = ReadAuth(target.AuthPath);
        try { EnsureFresh(target); }
        catch (Exception ex)
        {
            // 续期失败不该让整个切换失败：用现有 token 启动，Codex 自己会提示重新登录
            if (status != null) status("token 续期失败，将使用现有登录态：" + ex.Message);
        }
        var email = EmailOf(target.Auth);

        if (File.Exists(LiveAuth))
            File.Copy(LiveAuth, Path.Combine(Root, "auth.json.prev"), true);

        WriteAuth(LiveAuth, target.Auth);
        CarryOverProjectState(status);
        if (status != null) status("已写入 " + email + "，正在启动 Codex…");
        StartCodex();
        return email;
    }

    public string CollectCurrent()
    {
        var live = ReadAuth(LiveAuth);
        var email = EmailOf(live);
        if (string.IsNullOrEmpty(email)) throw new Exception("读不到当前 Codex 登录态：请先在 Codex 里用要收录的账号登录");
        var accId = AccountIdOf(live);
        if (!Directory.Exists(AccDir)) Directory.CreateDirectory(AccDir);

        var index = LoadIndex();
        var existing = index.FirstOrDefault(x => x.AccountId == accId);
        if (existing != null)
        {
            WriteAuth(existing.AuthPath, live);
            return "已更新 " + email + " 的登录态（槽 " + existing.Slot + "）";
        }

        var prefix = email.Split('@')[0];
        var sb = new StringBuilder();
        foreach (var ch in prefix)
            sb.Append(char.IsLetterOrDigit(ch) || ch == '.' || ch == '_' || ch == '-' ? ch : '_');
        var baseSlot = "acc-" + sb.ToString();
        var slot = baseSlot;
        var n = 2;
        while (index.Any(x => x.Slot == slot)) { slot = baseSlot + "-" + n; n++; }

        var path = Path.Combine(AccDir, slot + ".json");
        WriteAuth(path, live);
        index.Add(new AuthSlot
        {
            Slot = slot,
            Email = email,
            Plan = PlanOf(live),
            AccountId = accId,
            AuthPath = path
        });
        SaveIndex(index);
        return "已收录 " + email + "（槽 " + slot + "）";
    }

    // 添加账号第一步：把当前登录态存好、清空登录态、让 Codex 进入登录界面
    public void StartLoginMode(Action<string> status)
    {
        if (status != null) status("正在关闭 Codex…");
        StopCodex();

        var cur = ReadAuth(LiveAuth);
        var curId = AccountIdOf(cur);
        if (!string.IsNullOrEmpty(curId))
        {
            var owner = LoadIndex().FirstOrDefault(x => x.AccountId == curId);
            if (owner != null)
            {
                WriteAuth(owner.AuthPath, cur);
                if (status != null) status("已回写 " + EmailOf(cur) + " 的登录态");
            }
        }

        if (File.Exists(LiveAuth))
        {
            var bak = Path.Combine(Root, "auth-before-add-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
            File.Copy(LiveAuth, bak, true);
            File.Delete(LiveAuth);
        }

        StartCodex();
        if (status != null) status("登录态已清空，Codex 正在启动，请用要添加的账号登录");
    }
}

public class App
{
    static Manager mgr;

    [STAThread]
    public static int Main(string[] args)
    {
        Dpi.Enable();
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var root = Path.GetDirectoryName(Application.ExecutablePath);
        mgr = new Manager(root);

        var nogui = args.Any(a => a.Equals("--nogui", StringComparison.OrdinalIgnoreCase));
        var collect = args.Any(a => a.Equals("--collect", StringComparison.OrdinalIgnoreCase));
        var debug = args.Any(a => a.Equals("--debug", StringComparison.OrdinalIgnoreCase));
        string switchTo = args.Length >= 2 && args[0].Equals("--switch", StringComparison.OrdinalIgnoreCase) ? args[1] : null;

        if (nogui || collect || debug || switchTo != null || Environment.UserInteractive == false)
        {
            if (switchTo != null)
            {
                try
                {
                    var mail = mgr.Switch(switchTo, s => Console.WriteLine(s));
                    Console.WriteLine("已切换: " + mail);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.WriteLine("切换失败: " + ex.Message);
                    return 1;
                }
            }

            if (debug)
            {
                Console.WriteLine("Root=" + root);
                Console.WriteLine("LiveAuth=" + mgr.LiveAuth + " exists=" + File.Exists(mgr.LiveAuth));
                foreach (var s in mgr.LoadIndex())
                {
                    Console.WriteLine("slot=" + s.Slot + " email=" + s.Email + " path=" + s.AuthPath
                        + " exists=" + File.Exists(s.AuthPath));
                    var a = mgr.ReadAuth(s.AuthPath);
                    Console.WriteLine("   auth读取=" + (a == null ? "null" : "ok, keys=" + a.Count)
                        + " emailFromToken=" + Manager.EmailOf(a) + " accId=" + Manager.AccountIdOf(a));
                }
                return 0;
            }

            if (collect)
            {
                try
                {
                    Console.WriteLine(mgr.CollectCurrent());
                }
                catch (Exception ex)
                {
                    Console.WriteLine("收录失败: " + ex.Message);
                    return 1;
                }
            }
            foreach (var r in mgr.RefreshUsage())
            {
                string subText = "会员到期=未知";
                string cardText = "重置卡=未知";
                if (r.Sub != null)
                {
                    if (r.Sub.Expires != DateTime.MinValue)
                        subText = "会员到期=" + r.Sub.Expires.ToString("yyyy-MM-dd HH:mm") + (r.Sub.WillRenew ? "(自动续费)" : "(到期不续)");
                    if (r.Sub.Cards >= 0)
                    {
                        cardText = "重置卡=" + r.Sub.Cards + "张(可用" + Math.Max(0, r.Sub.CardsUsable) + ")";
                        if (r.Sub.CardNextExpiry != DateTime.MinValue)
                            cardText += " 最近到期=" + r.Sub.CardNextExpiry.ToString("yyyy-MM-dd HH:mm");
                    }
                }
                Console.WriteLine(string.Format("{0} | {1} | 5h={2} (重置 {3}) | 7d={4} (重置 {5}) | {6} | {7} | {8}",
                    r.Email, r.Plan, r.P5, r.R5, r.P7, r.R7, subText, cardText,
                    r.Active ? "使用中" : (r.NeedLogin ? "需重新登录" : (r.Err != null ? "错误：" + r.Err : ""))));
            }
            return 0;
        }

        var snapAdd = args.Length >= 2 && args[0].Equals("--snapshot-add", StringComparison.OrdinalIgnoreCase) ? args[1] : null;
        if (snapAdd != null)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var d = new AddAccountDialog(mgr);
            d.StartPosition = FormStartPosition.Manual;
            d.Location = new Point(-4000, -4000);
            d.Show();
            Application.DoEvents();
            var b2 = new Bitmap(d.Width, d.Height);
            d.DrawToBitmap(b2, new Rectangle(0, 0, d.Width, d.Height));
            b2.Save(snapAdd, System.Drawing.Imaging.ImageFormat.Png);
            b2.Dispose();
            d.Close();
            return 0;
        }

        var snap = args.Length >= 2 && args[0].Equals("--snapshot", StringComparison.OrdinalIgnoreCase) ? args[1] : null;
        if (snap != null)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var f = new MainForm(mgr);
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-4000, -4000);
            f.Show();
            System.Threading.Thread.Sleep(1500);
            Application.DoEvents();
            var bmp = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(snap, System.Drawing.Imaging.ImageFormat.Png);
            bmp.Dispose();
            f.Close();
            return 0;
        }

        // 调试用：在屏幕上真正显示「添加账号」弹窗（用于截图核对真实渲染，不做任何登录动作）
        if (args.Length >= 1 && args[0].Equals("--dialog", StringComparison.OrdinalIgnoreCase))
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var d0 = new AddAccountDialog(mgr);
            d0.ShowDialog();
            return 0;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm(mgr));
        return 0;
    }
}

public class MainForm : Form
{
    Manager mgr;
    AccountList list;
    CardPanel headCard, listCard;
    Panel divider;
    Label statusLabel, pathLabel;
    PillLabel currentLabel;
    Button btnRefresh, btnSwitch, btnOpen, btnCollect, btnAdd;
    Timer autoTimer;
    int refreshSeconds = 60;
    volatile bool busy;      // 正在后台拉用量
    volatile bool paused;    // 切换/弹窗进行中，暂停自动刷新
    DateTime lastRefresh = DateTime.MinValue;   // 最近一次成功刷新的时间
    DateTime busySince = DateTime.MinValue;     // busy 置位时刻，用于卡死自愈
    bool uiScaled;
    float uiScale = 1f;
    // 目标「客户区」尺寸（真实像素）。只记录目标值，绝不从最小化态的窗口读回尺寸，
    // 否则会把图标化小矩形(197x46)当成期望值，造成永久自锁（V0.2.6 真正的根因）。
    Size desiredClient;
    bool layingOut;          // 正在主动改尺寸，自愈守卫此时不插手

    protected override void OnShown(EventArgs e)
    {
        // 兜底：构造期若没取到真实 DPI，窗口显示后再补一次
        if (!uiScaled) ApplyUiScale("shown", Dpi.ScaleFor(this));
        ClampToScreen();
        base.OnShown(e);
    }

    void LogDpi(string phase)
    {
        if (Environment.GetEnvironmentVariable("CODEXUI_DEBUG") != "1") return;
        try
        {
            File.AppendAllText(Path.Combine(mgr.Root, "dpi.txt"),
                phase + " client=" + ClientSize.Width + "x" + ClientSize.Height + " scale=" + uiScale.ToString("0.###") + "\r\n",
                new UTF8Encoding(false));
        }
        catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Dwm.Dark(Handle);   // 深色标题栏，避免深色窗体顶着一条白条
    }

    int SC(int v) { return (int)Math.Round(v * uiScale); }

    // 按账号数量决定表格卡片与窗口高度：2 行起步，最多显示 5 行，更多就在表格内滚动。
    void LayoutFor(int count)
    {
        if (!uiScaled) return;
        int rows = Math.Max(2, Math.Min(count, 5));
        int cardBase = 34 + rows * 40 + 6;

        listCard.Location = new Point(SC(18), SC(116));
        listCard.Size = new Size(SC(1020), SC(cardBase));
        list.Size = new Size(listCard.Width - SC(2), listCard.Height - SC(2));

        int btnY = SC(116) + listCard.Height + SC(16);
        btnRefresh.Top = btnY;
        btnAdd.Top = btnY;
        btnCollect.Top = btnY;
        btnOpen.Top = btnY;
        btnSwitch.Top = btnY;

        divider.Top = btnY + SC(54);
        statusLabel.Top = btnY + SC(66);
        pathLabel.Top = btnY + SC(66);

        var before = ClientSize.Width + "x" + ClientSize.Height;
        // 只记录目标客户区尺寸；最小化时绝不写窗口尺寸（写/读都会污染还原位置），
        // 等还原时由 Resize 守卫落地。也不再用 MinimumSize/MaximumSize/WM_GETMINMAXINFO
        // 钉死尺寸——那两套都会把被污染的期望值变成永久自锁。
        desiredClient = new Size(SC(1056), btnY + SC(104));
        if (WindowState != FormWindowState.Minimized)
        {
            layingOut = true;
            try { ClientSize = desiredClient; }
            finally { layingOut = false; }
            ClampToScreen();
        }

        if (Environment.GetEnvironmentVariable("CODEXUI_DEBUG") == "1")
        {
            try
            {
                File.AppendAllText(Path.Combine(mgr.Root, "layout.txt"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " rows=" + count + " uiScale=" + uiScale +
                    " cardH=" + listCard.Height + " btnY=" + btnY +
                    " before=" + before + " after=" + ClientSize.Width + "x" + ClientSize.Height + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // 把窗口完整夹回当前屏幕工作区内（防止分辨率/插拔显示器/RDP 后只露一条边）。
    void ClampToScreen()
    {
        if (WindowState != FormWindowState.Normal || !IsHandleCreated) return;
        try
        {
            var wa = Screen.FromHandle(Handle).WorkingArea;
            int x = Location.X, y = Location.Y;
            if (Width > wa.Width) x = wa.Left; else if (x + Width > wa.Right) x = wa.Right - Width;
            if (Height > wa.Height) y = wa.Top; else if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            if (x < wa.Left) x = wa.Left;
            if (y < wa.Top) y = wa.Top;
            if (x != Location.X || y != Location.Y) Location = new Point(x, y);
        }
        catch { }
    }

    // 重新落地目标客户区尺寸（仅在正常态）。供还原 / 显示设置变化 / 自愈守卫调用。
    void ReassertClientSize()
    {
        if (IsDisposed || WindowState != FormWindowState.Normal || desiredClient.Width <= 0) return;
        if (ClientSize == desiredClient) { ClampToScreen(); return; }
        layingOut = true;
        try { ClientSize = desiredClient; }
        finally { layingOut = false; }
        ClampToScreen();
    }

    // 按 DPI 等比放大整套布局与字号（125% / 150% / 200% 均适用）
    void ApplyUiScale(string phase, float s)
    {
        if (Environment.GetEnvironmentVariable("CODEXUI_DEBUG") == "1")
        {
            try
            {
                File.AppendAllText(Path.Combine(mgr.Root, "dpi.txt"),
                    phase + " scale=" + s.ToString("0.###") + " awareness=" + Dpi.AwarenessResult + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }
        if (uiScaled) return;
        uiScaled = true;
        uiScale = s;
        Ui.S = s;

        // 100% 缩放时不做任何拉伸，但也要走后面的按账号数量重排（否则底部会留一条空卡片）
        if (s > 1.01f)
        {
            var cs = ClientSize;
            ClientSize = new Size((int)Math.Round(cs.Width * s), (int)Math.Round(cs.Height * s));
            foreach (Control c in Controls) Ui.ScaleControl(c, s);
        }

        Invalidate(true);
    }

    public MainForm(Manager m)
    {
        mgr = m;
        Text = "HyperCodex V0.4.3";
        // 关闭 WinForms 自带的字体自动缩放：本程序自己按 DPI 等比放大，
        // 两套缩放叠加会让窗口/控件尺寸互相打架（表现为窗口异常变小）
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(1056, 400);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        DoubleBuffered = true;

        var icoPath = Path.Combine(mgr.Root, "assets", "app.ico");
        try { if (File.Exists(icoPath)) Icon = new Icon(icoPath); } catch { }

        // ── 头部卡片 ──
        headCard = new CardPanel { Location = new Point(18, 14), Size = new Size(1020, 90) };
        Controls.Add(headCard);

        var iconBox = new PictureBox
        {
            Location = new Point(24, 23),
            Size = new Size(44, 44),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Transparent
        };
        var pngPath = Path.Combine(mgr.Root, "assets", "app-72.png");
        try
        {
            if (File.Exists(pngPath)) iconBox.Image = Image.FromFile(pngPath);
        }
        catch { }
        headCard.Controls.Add(iconBox);

        var title = new Label
        {
            Text = "HyperCodex",
            Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold),
            Location = new Point(84, 18),
            Size = new Size(450, 30),
            BackColor = Color.Transparent,
            ForeColor = Theme.Text,
            TextAlign = ContentAlignment.MiddleLeft
        };
        headCard.Controls.Add(title);

        var hint = new Label
        {
            Text = "V0.4.3 · 用量定时自动刷新 · 独立登录态 · 项目归属自动携带",
            Location = new Point(86, 50),
            Size = new Size(420, 20),
            BackColor = Color.Transparent,
            ForeColor = Theme.Muted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        headCard.Controls.Add(hint);

        currentLabel = new PillLabel
        {
            Text = "当前使用：读取中…",
            Location = new Point(674, 30),
            Size = new Size(340, 32)
        };
        headCard.Controls.Add(currentLabel);

        // ── 账号列表卡片（高度由 LayoutFor 按账号数量决定，不留大片空底） ──
        listCard = new CardPanel { Location = new Point(18, 116), Size = new Size(1020, 168) };
        Controls.Add(listCard);

        list = new AccountList
        {
            Location = new Point(1, 1),
            Size = new Size(1018, 166),
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };
        listCard.Controls.Add(list);

        // ── 操作按钮 ──
        btnRefresh = MakeButton("刷新用量", 18, 300, 108, false);
        btnAdd = MakeButton("添加账号", 134, 300, 118, false);
        btnCollect = MakeButton("收录当前登录的账号", 260, 300, 190, false);
        btnOpen = MakeButton("打开 Codex", 458, 300, 118, false);
        btnSwitch = MakeButton("切换并使用选中账号", 828, 300, 210, true);

        // ── 底部 ──
        divider = new Panel
        {
            Location = new Point(18, 352),
            Size = new Size(1020, 1),
            BackColor = Theme.Border
        };
        Controls.Add(divider);

        statusLabel = new Label
        {
            Text = "就绪",
            Location = new Point(18, 364),
            Size = new Size(420, 22),
            BackColor = Color.Transparent,
            ForeColor = Theme.Muted,
            TextAlign = ContentAlignment.MiddleLeft
        };
        Controls.Add(statusLabel);

        pathLabel = new Label
        {
            Text = "Codex 目录：" + mgr.CodexHome + "  (点击更改)",
            Location = new Point(568, 364),
            Size = new Size(470, 22),
            BackColor = Color.Transparent,
            ForeColor = Theme.Link,
            TextAlign = ContentAlignment.MiddleRight,
            AutoEllipsis = true,
            Cursor = Cursors.Hand
        };
        Controls.Add(pathLabel);

        btnRefresh.Click += (s, e) => Safe(delegate { RefreshAsync(false); });
        btnAdd.Click += (s, e) =>
        {
            paused = true;   // 弹窗期间暂停自动刷新，别在登录流程里去读 auth.json
            try
            {
                using (var dlg = new AddAccountDialog(mgr))
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        RefreshAsync(false, true);
                        SetStatus(dlg.Result);
                    }
                }
            }
            finally { paused = false; }
        };
        pathLabel.Click += (s, e) =>
        {
            using (var fb = new FolderBrowserDialog())
            {
                fb.Description = "选择 Codex 数据目录（里面有 auth.json 的那个文件夹，通常是 用户目录\\.codex）";
                if (Directory.Exists(mgr.CodexHome)) fb.SelectedPath = mgr.CodexHome;
                if (fb.ShowDialog(this) == DialogResult.OK)
                {
                    var picked = fb.SelectedPath;
                    if (!File.Exists(Path.Combine(picked, "auth.json")) &&
                        !File.Exists(Path.Combine(picked, "config.toml")))
                    {
                        var r = MessageBox.Show("这个目录里没有 auth.json / config.toml，可能不是 Codex 数据目录。仍然使用它吗？",
                            "确认目录", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (r != DialogResult.Yes) return;
                    }
                    mgr.SetCodexHome(picked);
                    pathLabel.Text = "Codex 目录：" + mgr.CodexHome + "  (点击更改)";
                    SetStatus("已指定 Codex 数据目录");
                    DoRefresh();
                }
            }
        };
        btnOpen.Click += (s, e) => { try { Manager.StartCodex(); SetStatus("已请求启动 Codex"); } catch (Exception ex) { SetStatus("启动失败：" + ex.Message); } };
        btnCollect.Click += (s, e) =>
        {
            paused = true;
            try
            {
                var msg = mgr.CollectCurrent();
                SetStatus(msg);
                RefreshAsync(false, true);
            }
            catch (Exception ex)
            {
                SetStatus("收录失败：" + ex.Message);
                MessageBox.Show(ex.Message, "收录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { paused = false; }
        };
        btnSwitch.Click += (s, e) =>
        {
            var row = list.SelectedRow;
            if (row == null) { SetStatus("请先在列表里选中一个账号"); return; }
            if (busy) { SetStatus("正在刷新用量，等这次刷新完再切换"); return; }
            var slot = row.Slot;
            paused = true;            // 切换全程不许定时刷新插进来
            try
            {
                btnSwitch.Enabled = false;
                var email = mgr.Switch(slot, SetStatus);
                SetStatus("已切换到 " + email + "，Codex 正在启动");
            }
            catch (Exception ex)
            {
                SetStatus("切换失败：" + ex.Message);
                MessageBox.Show(ex.Message, "切换失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnSwitch.Enabled = true;
                paused = false;
                RefreshAsync(false, true);
            }
        };

        // 构造完成即按主屏 DPI 缩放，避免窗口先按 96dpi 显示再跳动
        ApplyUiScale("ctor", Dpi.PrimaryScale());
        SizeChanged += (s, e) =>
        {
            // 自愈：正常态下客户区一旦偏离目标值就摆回。最小化态完全不管（读/写都会污染还原位置）。
            if (!layingOut && WindowState == FormWindowState.Normal && desiredClient.Width > 0 && ClientSize != desiredClient)
            {
                try { BeginInvoke((MethodInvoker)delegate { ReassertClientSize(); }); }
                catch { }
            }
            if (Environment.GetEnvironmentVariable("CODEXUI_DEBUG") != "1") return;
            try
            {
                File.AppendAllText(Path.Combine(mgr.Root, "size.txt"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " sizechanged client=" + ClientSize.Width + "x" + ClientSize.Height
                    + " win=" + Size.Width + "x" + Size.Height + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        };
        // 先起定时器再查一次：万一查询抛异常，也不会导致整个进程没有自动刷新
        Shown += (s, e) => Safe(delegate { StartAutoTimer(); RefreshAsync(false); });

        // 打开/还原窗口时立刻补一次（不在最小化时白跑，但用户看见它就必须是新的）
        bool wasMinimized = false;
        Resize += (s, e) =>
        {
            if (WindowState == FormWindowState.Minimized) { wasMinimized = true; return; }
            if (wasMinimized)
            {
                wasMinimized = false;
                // 还原时先把尺寸落地成目标值：最小化期间若被写坏过还原位置，这里纠正。
                ReassertClientSize();
                DbgLog("auto.txt", "restored from minimized -> reassert + check refresh");
                MaybeRefreshOnOpen("restore");
            }
        };
        Activated += (s, e) => MaybeRefreshOnOpen("activated");
        // 分辨率 / 插拔显示器 / RDP 会话变化：重新落地尺寸并夹回屏幕内
        SystemEvents.DisplaySettingsChanged += (s, e) =>
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { ReassertClientSize(); });
            }
            catch { }
        };
        SystemEvents.PowerModeChanged += (s, e) =>
        {
            if (e.Mode != PowerModes.Resume) return;
            DbgLog("auto.txt", "system resume -> refresh");
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { RefreshAsync(true, true); });
            }
            catch { }   // 窗口已销毁时不要往死里抛异常，否则会挂掉整个 SystemEvents 线程
        };
        StartWatchdog();
    }

    // 窗口重新露出来时调用：数据旧了（超过 5 秒没刷过）就马上刷，避免「打开就看到几小时前的数字」
    void MaybeRefreshOnOpen(string why)
    {
        if (busy || paused) return;
        double age = lastRefresh == DateTime.MinValue ? 99999 : (DateTime.Now - lastRefresh).TotalSeconds;
        if (age < 5) return;
        DbgLog("auto.txt", "open-refresh(" + why + ") age=" + ((int)age));
        RefreshAsync(true);
    }

    // 看门狗：Timer 万一被系统/消息泵弄停，这里兜底，保证窗口可见时数据不会一直停着
    void StartWatchdog()
    {
        var th = new System.Threading.Thread(delegate()
        {
            while (true)
            {
                System.Threading.Thread.Sleep(30000);
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((MethodInvoker)delegate()
                    {
                        if (WindowState == FormWindowState.Minimized) return;   // 最小化交给打开时补刷
                        if (busy || paused) return;
                        double age = lastRefresh == DateTime.MinValue ? 0 : (DateTime.Now - lastRefresh).TotalSeconds;
                        if (age > refreshSeconds * 2 + 30)
                        {
                            DbgLog("auto.txt", "watchdog stale age=" + ((int)age) + " -> refresh");
                            RefreshAsync(true);
                        }
                    });
                }
                catch { return; }
            }
        });
        th.IsBackground = true;
        th.Start();
    }

    Button MakeButton(string text, int x, int y, int w, bool primary)
    {
        var b = new UiButton(text, primary)
        {
            Location = new Point(x, y),
            Size = new Size(w, 38)
        };
        Controls.Add(b);
        return b;
    }

    void Safe(Action act)
    {
        try { act(); }
        catch (Exception ex) { SetStatus("操作失败：" + ex.Message); }
    }

    void SetStatus(string text)
    {
        statusLabel.Text = text;
        statusLabel.Refresh();
        statusLabel.Update();   // 立刻画出来，但不走 DoEvents（那会让定时器重入）
    }

    // 用量分档：0 = 充足(<70)、1 = 偏高(70~90)、2 = 告急(90~100)、3 = 已用尽(100)、-1 = 无数据
    static int Level(double pct)
    {
        if (pct < 0) return -1;
        if (pct >= 99.5) return 3;   // 接口可能给 99.9，按 99.5 起算用尽
        if (pct >= 90) return 2;
        if (pct >= 70) return 1;
        return 0;
    }

    // 四档配色：<70 绿、70~90 黄、90~100 橙、100 红
    static Color BandColor(int level)
    {
        if (level == 3) return Theme.Danger;
        if (level == 2) return Theme.Orange;
        if (level == 1) return Theme.Warn;
        if (level == 0) return Theme.Accent;
        return Theme.Text;   // 无数据
    }

    static double Percent(string pct)
    {
        if (string.IsNullOrEmpty(pct)) return -1;
        var v = pct.TrimEnd('%');
        double d;
        if (!double.TryParse(v, out d)) return -1;
        return d;
    }

    // 余量文本（电池式）：100 - 已用；无数据显示 —
    static string RemainText(double used)
    {
        if (used < 0) return "—";
        return ((int)Math.Round(Math.Max(0, 100 - used))) + "%";
    }

    void DoRefresh()
    {
        RefreshAsync(false);
    }

    // 读 settings.json 的 refresh_seconds，默认 60 秒，夹在 15~3600 之间
    int LoadRefreshSeconds()
    {
        try
        {
            if (File.Exists(mgr.SettingsPath))
            {
                var st = Json.Map(Json.Parse(File.ReadAllText(mgr.SettingsPath, Encoding.UTF8)));
                long v = Json.Long(st, "refresh_seconds");
                if (v >= 15 && v <= 3600) return (int)v;
            }
        }
        catch { }
        return 60;
    }

    void StartAutoTimer()
    {
        refreshSeconds = LoadRefreshSeconds();
        if (autoTimer == null)
        {
            autoTimer = new Timer();
            autoTimer.Tick += (s, e) =>
            {
                DbgLog("auto.txt", "tick busy=" + busy + " paused=" + paused + " state=" + WindowState);
                if (WindowState == FormWindowState.Minimized) return;   // 最小化时不刷，省得白跑网络
                RefreshAsync(true);
            };
        }
        autoTimer.Interval = refreshSeconds * 1000;
        autoTimer.Start();
        DbgLog("auto.txt", "timer start interval=" + autoTimer.Interval + " enabled=" + autoTimer.Enabled);
    }

    // 只在 CODEXUI_DEBUG=1 时写日志，平时不落任何文件
    void DbgLog(string file, string line)
    {
        if (Environment.GetEnvironmentVariable("CODEXUI_DEBUG") != "1") return;
        try
        {
            File.AppendAllText(Path.Combine(mgr.Root, file),
                DateTime.Now.ToString("MM-dd HH:mm:ss") + " " + line + "\r\n", new UTF8Encoding(false));
        }
        catch { }
    }

    // 后台线程拉用量，完成后回 UI 线程绘制。这样定时刷新不会把窗口卡住。
    void RefreshAsync(bool isAuto)
    {
        RefreshAsync(isAuto, false);
    }

    // force=true 时忽略 paused（切换/收录/弹窗自己收尾时要用）
    void RefreshAsync(bool isAuto, bool force)
    {
        DbgLog("auto.txt", "refresh enter auto=" + isAuto + " busy=" + busy + " paused=" + paused);
        // 卡死自愈：HTTP 两段加起来最多约 60 秒，超过 300 秒还 busy 说明那次刷新已经废了
        if (busy && busySince != DateTime.MinValue && (DateTime.Now - busySince).TotalSeconds > 300)
        {
            DbgLog("auto.txt", "busy stuck -> reset");
            busy = false;
        }
        if (busy || (paused && !force)) { DbgLog("auto.txt", "refresh SKIP auto=" + isAuto); return; }
        busy = true;
        busySince = DateTime.Now;
        if (!isAuto) SetStatus("正在查询各账号用量…");
        btnRefresh.Enabled = false;

        var th = new System.Threading.Thread(delegate()
        {
            List<Manager.UsageRow> rows = null;
            string err = null;
            try { rows = mgr.RefreshUsage(); }
            catch (Exception ex) { err = ex.Message; }

            try
            {
                BeginInvoke((MethodInvoker)delegate()
                {
                    busy = false;
                    busySince = DateTime.MinValue;
                    btnRefresh.Enabled = true;
                    DbgLog("auto.txt", "refresh done auto=" + isAuto + " rows=" + (rows == null ? "null" : rows.Count.ToString()));
                    if (rows == null) { SetStatus("刷新失败：" + err); return; }
                    lastRefresh = DateTime.Now;
                    ApplyRows(rows, isAuto);
                });
            }
            catch
            {
                busy = false;
            }
        });
        th.IsBackground = true;
        th.Start();
    }

    void ApplyRows(List<Manager.UsageRow> rows, bool isAuto)
    {
        var keepSlot = list.SelectedRow == null ? null : list.SelectedRow.Slot;
        list.Rows.Clear();
        foreach (var r in rows)
        {
            var row = new AccountList.Row
            {
                Slot = r.Slot,
                Email = r.Email ?? "(未知)",
                Plan = r.Plan ?? "",
                P5 = r.P5,
                P7 = r.P7,
                R5 = r.R5,
                R7 = r.R7,
                Active = r.Active
            };
            // 分档按「已用」算（<70 绿 / 70~90 黄 / 90~100 橙 / 100 红），等价于余量 >30 / 10~30 / 0~10 / 0。
            // 但界面显示「余量」（电池式）：数字=100-已用，进度条越用越短。
            double p5 = Percent(r.P5);
            double p7 = Percent(r.P7);
            int l5 = Level(p5);
            int l7 = Level(p7);
            int worst = Math.Max(l5, l7);
            string win = (l5 >= l7) ? "5h" : "整周";   // 更吃紧的那个窗口，用来在状态列说明

            row.P5 = RemainText(p5);
            row.P7 = RemainText(p7);
            row.U5 = (p5 < 0) ? -1 : Math.Max(0, 100 - p5);   // 进度条填充=余量
            row.U7 = (p7 < 0) ? -1 : Math.Max(0, 100 - p7);

            if (r.NeedLogin) row.State = "● 需重新登录";
            else if (r.Stale) row.State = "● 暂不可刷新";
            else if (r.Err != null) row.State = "● 查询失败";
            else if (worst == 3)
            {
                if (l5 == 3 && l7 == 3) row.State = "● 额度已耗尽";
                else row.State = "● " + (l5 == 3 ? "5h" : "整周") + " 已耗尽";
            }
            else if (worst == 2) row.State = "● " + win + " 余量告急";
            else if (worst == 1) row.State = "● " + win + " 余量偏低";
            else if (worst < 0) row.State = "● 无数据";
            else if (r.Active) row.State = "● 使用中";
            else row.State = "● 余量充足";

            // 会员到期 + 重置卡（订阅信息拉不到时显示 —，不报错）
            if (r.Sub != null)
            {
                var si = r.Sub;
                if (si.Expires != DateTime.MinValue)
                {
                    double daysLeft = (si.Expires - DateTime.Now).TotalDays;
                    row.SubDate = si.Expires.ToString("MM-dd HH:mm");
                    if (daysLeft < 0) { row.SubNote = "已过期"; row.SubNoteColor = Theme.Danger; }
                    else if (!si.WillRenew) { row.SubNote = "到期不续 · 剩" + (int)Math.Ceiling(daysLeft) + "天"; row.SubNoteColor = daysLeft <= 7 ? Theme.Orange : Theme.Warn; }
                    else { row.SubNote = "自动续费"; row.SubNoteColor = Theme.Muted; }
                }
                if (si.Cards >= 0)
                {
                    row.CardsText = si.Cards + " 张";
                    if (si.CardNextExpiry != DateTime.MinValue)
                    {
                        double cd = (si.CardNextExpiry - DateTime.Now).TotalDays;
                        row.CardsNote = si.CardNextExpiry.ToString("MM-dd HH:mm") + " 到期";
                        row.CardsNoteColor = cd <= 3 ? Theme.Orange : Theme.Muted;
                    }
                    else
                    {
                        row.CardsNote = "可用 " + Math.Max(0, si.CardsUsable);
                        row.CardsNoteColor = si.CardsUsable > 0 ? Theme.Accent : Theme.Muted;
                    }
                }
            }

            row.Color = Theme.Text;                       // 邮箱恒白，不跟着用量变色
            row.Color5 = BandColor(l5);
            row.Color7 = BandColor(l7);
            row.StateColor = r.NeedLogin ? Theme.Warn : (r.Stale ? Theme.Muted : ((r.Err != null) ? Theme.Danger : BandColor(worst)));

            if (r.Active) row.Bold = true;
            list.Rows.Add(row);
        }

        list.ActiveSlot = rows.FirstOrDefault(x => x.Active) == null ? null : rows.First(x => x.Active).Slot;
        list.SelectedIndex = -1;
        if (keepSlot != null)
        {
            for (int i = 0; i < list.Rows.Count; i++)
                if (list.Rows[i].Slot == keepSlot) { list.SelectedIndex = i; break; }
        }
        LayoutFor(rows.Count);
        list.Invalidate();

        var active = rows.FirstOrDefault(x => x.Active);
        currentLabel.Ok = active != null;
        if (active != null) currentLabel.Text = "● 当前使用  " + active.Email;
        else currentLabel.Text = rows.Count == 0 ? "○ 还没有账号" : "○ 未识别当前账号";
        currentLabel.Invalidate();

        if (rows.Count == 0)
        {
            SetStatus("列表里还没有账号，点「添加账号」按引导登录一次即可收录");
            return;
        }
        string connTail = string.IsNullOrEmpty(mgr.LastConnLabel) ? "" : " · 连接:" + mgr.LastConnLabel;
        bool anyStale = false;
        string needLoginEmails = "";
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Stale) anyStale = true;
            if (rows[i].NeedLogin) needLoginEmails += (needLoginEmails.Length == 0 ? "" : "、") + rows[i].Email;
        }
        if (needLoginEmails.Length > 0)
            SetStatus("登录态已失效：" + needLoginEmails + "。请在 Codex 里重新登录该账号，再点「收录当前登录的账号」");
        else if (anyStale)
            SetStatus("部分账号暂不可刷新，已保留上次数据 · " + DateTime.Now.ToString("HH:mm:ss") + connTail);
        else
            SetStatus((isAuto ? "已自动刷新 · " : "用量已刷新 · ") + DateTime.Now.ToString("HH:mm:ss") + " · 每 " + refreshSeconds + " 秒自动刷新" + connTail);
    }
}

public class AddAccountDialog : Form
{
    Manager mgr;
    Label msg, hint;
    public string Result = "";
    bool uiScaled;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Dwm.Dark(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        if (!uiScaled) ApplyUiScale(Dpi.ScaleFor(this));
        base.OnShown(e);
    }

    void ApplyUiScale(float s)
    {
        if (uiScaled || s <= 1.01f) return;
        uiScaled = true;

        var cs = ClientSize;
        ClientSize = new Size((int)Math.Round(cs.Width * s), (int)Math.Round(cs.Height * s));
        foreach (Control c in Controls) Ui.ScaleControl(c, s);
    }

    public AddAccountDialog(Manager m)
    {
        mgr = m;
        Text = "添加账号";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(660, 356);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        DoubleBuffered = true;

        var title = new Label
        {
            Text = "添加账号",
            Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
            Location = new Point(24, 20),
            Size = new Size(320, 32),
            BackColor = Color.Transparent,
            ForeColor = Theme.Text
        };
        Controls.Add(title);

        var body = new CardPanel { Location = new Point(24, 64), Size = new Size(612, 172) };
        Controls.Add(body);

        msg = new Label
        {
            Location = new Point(18, 16),
            Size = new Size(576, 144),
            BackColor = Color.Transparent,
            ForeColor = Color.FromArgb(206, 212, 222),
            Text = "第 1 步  点「开始登录」。程序会关闭 Codex，把当前登录态备份后清空，再启动 Codex 进入登录界面。\r\n\r\n" +
                   "第 2 步  在 Codex 里用你要添加的账号完成登录（浏览器授权流程照常走完）。\r\n\r\n" +
                   "第 3 步  回到这个窗口点「我已登录，收录账号」，程序读取登录态并存入账号列表。"
        };
        body.Controls.Add(msg);

        hint = new Label
        {
            Location = new Point(24, 248),
            Size = new Size(612, 26),
            BackColor = Color.Transparent,
            ForeColor = Theme.Muted,
            Text = "登录态文件：" + mgr.LiveAuth
        };
        Controls.Add(hint);

        var btnStart = MakeButton("① 开始登录", 24, 288, 180, false);
        var btnFinish = MakeButton("② 我已登录，收录账号", 216, 288, 234, true);
        var btnCancel = MakeButton("取消", 462, 288, 110, false);

        btnStart.Click += (s, e) =>
        {
            try { mgr.StartLoginMode(t => hint.Text = t); }
            catch (Exception ex) { hint.Text = "启动失败：" + ex.Message; }
        };
        btnFinish.Click += (s, e) =>
        {
            try
            {
                Result = mgr.CollectCurrent();
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                hint.Text = "收录失败：" + ex.Message;
                MessageBox.Show(ex.Message, "收录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
        CancelButton = btnCancel;

        ApplyUiScale(Dpi.PrimaryScale());
    }

    Button MakeButton(string text, int x, int y, int w, bool primary)
    {
        var b = new UiButton(text, primary)
        {
            Location = new Point(x, y),
            Size = new Size(w, 40)
        };
        Controls.Add(b);
        return b;
    }
}
