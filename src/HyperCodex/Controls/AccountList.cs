using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HyperCodex.Core;

namespace HyperCodex.Controls;

// 自绘账号表格：与 WinForms 版同几何、同配色、同交互（hover/选中/滚轮）
public class AccountList : Control
{
    public class Row
    {
        public string Slot, Email, Plan, P5, P7, R5, R7, State;
        public bool Active, Bold;
        public double U5 = -1, U7 = -1;
        public Color Color = UiTheme.Text;
        public Color Color5 = UiTheme.Text;
        public Color Color7 = UiTheme.Text;
        public Color StateColor = UiTheme.Text;
        public string SubDate = "—";
        public string SubNote = "";
        public Color SubNoteColor = UiTheme.Muted;
        public string CardsText = "—";
        public string CardsNote = "";
        public Color CardsNoteColor = UiTheme.Muted;
    }

    static readonly string[] Heads = { "账号", "5h 剩余", "5h 重置", "7d 剩余", "7d 重置", "会员到期", "重置卡", "状态" };
    static readonly double[] Widths = { 240, 96, 112, 96, 112, 148, 96, 120 };
    static readonly int[] Aligns = { 0, 1, 1, 1, 1, 1, 1, 0 };

    public List<Row> Rows = new();
    public string ActiveSlot;
    public int SelectedIndex = -1;

    int scroll;
    int hover = -1;

    const double HeadH = 34;
    const double RowH = 40;

    public AccountList()
    {
        Focusable = false;
        ClipToBounds = true;
    }

    public Row SelectedRow => SelectedIndex >= 0 && SelectedIndex < Rows.Count ? Rows[SelectedIndex] : null;

    static Typeface Tf(double size, bool bold) =>
        new(UiTheme.Font, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal);

    // 在指定矩形内垂直居中画一行文字（可选水平居中/省略号）
    static void DrawText(DrawingContext ctx, string text, double size, bool bold, IBrush brush, Rect rect, bool center)
    {
        var ft = new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Tf(size, bold), size, brush)
        {
            MaxTextWidth = Math.Max(1, rect.Width),
            MaxTextHeight = Math.Max(1, rect.Height),
            TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
            Trimming = TextTrimming.CharacterEllipsis
        };
        double y = rect.Y + Math.Max(0, (rect.Height - ft.Height) / 2);
        ctx.DrawText(ft, new Point(rect.X, y));
    }

    static double MeasureWidth(string text, double size, bool bold)
    {
        var ft = new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Tf(size, bold), size, null);
        return ft.WidthIncludingTrailingWhitespace;
    }

    int IndexAt(double y)
    {
        if (y < HeadH) return -1;
        int i = (int)((y - HeadH + scroll) / RowH);
        return i >= 0 && i < Rows.Count ? i : -1;
    }

    void Clamp()
    {
        double max = Math.Max(0, Rows.Count * RowH - (Bounds.Height - HeadH));
        if (scroll > max) scroll = (int)max;
        if (scroll < 0) scroll = 0;
    }

    public override void Render(DrawingContext ctx)
    {
        Clamp();   // 行数变少/窗口变矮后，滚动位置不能停在内容之外（否则整表空白）
        double w = Bounds.Width, h = Bounds.Height;
        ctx.FillRectangle(UiTheme.SurfaceB, new Rect(0, 0, w, h));

        // 表头
        ctx.FillRectangle(UiTheme.SurfaceAltB, new Rect(0, 0, w, HeadH));
        ctx.DrawLine(new Pen(UiTheme.BorderB, 1), new Point(0, HeadH - 0.5), new Point(w, HeadH - 0.5));
        double hx = 0;
        for (int i = 0; i < Heads.Length; i++)
        {
            DrawText(ctx, Heads[i], UiTheme.FontHead, true, UiTheme.MutedB,
                new Rect(hx + 14, 0, Widths[i] - 20, HeadH), Aligns[i] == 1);
            hx += Widths[i];
        }

        // 行（裁剪到表头以下）
        using (ctx.PushClip(new Rect(0, HeadH, w, Math.Max(0, h - HeadH))))
        {
            for (int idx = 0; idx < Rows.Count; idx++)
            {
                var r = Rows[idx];
                double y = HeadH + idx * RowH - scroll;
                if (y + RowH <= HeadH || y >= h) continue;

                bool active = r.Slot != null && ActiveSlot != null && r.Slot == ActiveSlot;
                Color back = idx % 2 == 1 ? UiTheme.SurfaceAlt : UiTheme.Surface;
                if (active) back = UiTheme.ActiveRow;
                if (idx == SelectedIndex) back = UiTheme.RowSelected;
                else if (idx == hover) back = UiTheme.RowHover;

                ctx.FillRectangle(UiTheme.Brush(back), new Rect(0, y, w, RowH));

                if (active)
                    ctx.FillRectangle(UiTheme.AccentB, new Rect(4, y + 9, 3, RowH - 18));

                ctx.DrawLine(new Pen(UiTheme.Brush(UiTheme.RowDivider), 1),
                    new Point(12, y + RowH - 0.5), new Point(w - 12, y + RowH - 0.5));

                double cx = 0;
                // 账号列：略大字号、恒白、垂直居中
                DrawText(ctx, r.Email ?? "", UiTheme.FontEmail, r.Bold, UiTheme.Brush(r.Color),
                    new Rect(cx + 14, y, Widths[0] - 20, RowH), false);
                cx += Widths[0];
                DrawPct(ctx, r.P5, r.U5, r.Color5, r.Bold, cx, y, Widths[1]); cx += Widths[1];
                DrawText(ctx, r.R5 ?? "", UiTheme.FontBase, r.Bold, UiTheme.MutedB,
                    new Rect(cx, y, Widths[2], RowH), true);
                cx += Widths[2];
                DrawPct(ctx, r.P7, r.U7, r.Color7, r.Bold, cx, y, Widths[3]); cx += Widths[3];
                DrawText(ctx, r.R7 ?? "", UiTheme.FontBase, r.Bold, UiTheme.MutedB,
                    new Rect(cx, y, Widths[4], RowH), true);
                cx += Widths[4];
                DrawTwoLine(ctx, r.SubDate, UiTheme.Text, r.SubNote, r.SubNoteColor, r.Bold, cx, y, Widths[5]);
                cx += Widths[5];
                DrawTwoLine(ctx, r.CardsText, UiTheme.Text, r.CardsNote, r.CardsNoteColor, r.Bold, cx, y, Widths[6]);
                cx += Widths[6];
                DrawBadge(ctx, r.State, r.StateColor, r.Bold, cx, y, Widths[7]);
            }
        }
    }

    // 白色数字居上 + 下方 64×3 细进度条按档位上色
    void DrawPct(DrawingContext ctx, string text, double u, Color band, bool bold, double cx, double y, double cw)
    {
        DrawText(ctx, text ?? "", UiTheme.FontBase, bold, UiTheme.TextB, new Rect(cx, y + 3, cw, 20), true);
        const double tw = 64, th = 3;
        double tx = cx + (cw - tw) / 2, ty = y + 28;
        ctx.FillRectangle(UiTheme.BorderB, new Rect(tx, ty, tw, th));
        if (u >= 0)
        {
            double fw = Math.Round(tw * Math.Min(100.0, Math.Max(0.0, u)) / 100.0);
            if (u > 0 && fw < 2) fw = 2;
            if (fw > 0) ctx.FillRectangle(UiTheme.Brush(band), new Rect(tx, ty, fw, th));
        }
    }

    // 两行式单元格：主行白字 + 副行小字着色
    void DrawTwoLine(DrawingContext ctx, string main, Color mainColor, string note, Color noteColor, bool bold, double cx, double y, double cw)
    {
        DrawText(ctx, main ?? "", UiTheme.FontBase, bold, UiTheme.Brush(mainColor), new Rect(cx, y + 3, cw, 20), true);
        if (!string.IsNullOrEmpty(note))
            DrawText(ctx, note, UiTheme.FontNote, false, UiTheme.Brush(noteColor), new Rect(cx, y + 22, cw, 15), true);
    }

    // 状态徽章：淡色底 + 同色描边 + 同色字的小圆角胶囊
    void DrawBadge(DrawingContext ctx, string state, Color c, bool bold, double cx, double y, double cw)
    {
        string s = state ?? "";
        if (s.StartsWith("● ")) s = s.Substring(2);
        if (s.Length == 0) return;
        const double bh = 22;
        double tw = MeasureWidth(s, UiTheme.FontBase, bold);
        double bw = Math.Min(cw - 20, tw + 20);
        var rect = new Rect(cx + 14, y + (RowH - bh) / 2, bw, bh);
        var fill = Color.FromArgb(34, c.R, c.G, c.B);
        var border = Color.FromArgb(70, c.R, c.G, c.B);
        ctx.DrawRectangle(UiTheme.Brush(fill), new Pen(UiTheme.Brush(border), 1), new RoundedRect(rect, bh / 2));
        DrawText(ctx, s, UiTheme.FontBase, bold, UiTheme.Brush(c), rect, true);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        int idx = IndexAt(e.GetPosition(this).Y);
        if (idx != hover) { hover = idx; InvalidateVisual(); }
        Cursor = idx >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        base.OnPointerMoved(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        hover = -1;
        InvalidateVisual();
        base.OnPointerExited(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        int idx = IndexAt(e.GetPosition(this).Y);
        if (idx >= 0 && idx != SelectedIndex) { SelectedIndex = idx; InvalidateVisual(); }
        base.OnPointerPressed(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        scroll -= e.Delta.Y > 0 ? 40 : -40;
        Clamp();
        InvalidateVisual();
        base.OnPointerWheelChanged(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        Clamp();
        base.OnSizeChanged(e);
    }
}