using Avalonia.Media;

namespace HyperCodex.Core;

// 深色主题：与 WinForms 版完全同色值
public static class UiTheme
{
    public static readonly Color Bg = Color.FromRgb(17, 19, 24);
    public static readonly Color Surface = Color.FromRgb(27, 31, 38);
    public static readonly Color SurfaceAlt = Color.FromRgb(24, 28, 34);
    public static readonly Color Border = Color.FromRgb(40, 46, 56);
    public static readonly Color Text = Color.FromRgb(230, 233, 239);
    public static readonly Color Muted = Color.FromRgb(138, 146, 162);
    public static readonly Color Accent = Color.FromRgb(78, 201, 130);
    public static readonly Color Primary = Color.FromRgb(44, 122, 88);
    public static readonly Color PrimaryHover = Color.FromRgb(54, 148, 106);
    public static readonly Color ActiveRow = Color.FromRgb(27, 38, 32);
    public static readonly Color Warn = Color.FromRgb(226, 179, 104);
    public static readonly Color Orange = Color.FromRgb(224, 141, 90);
    public static readonly Color Danger = Color.FromRgb(222, 134, 134);
    public static readonly Color Link = Color.FromRgb(118, 172, 205);

    public static readonly Color RowSelected = Color.FromRgb(42, 50, 63);
    public static readonly Color RowHover = Color.FromRgb(32, 38, 47);
    public static readonly Color RowDivider = Color.FromRgb(32, 37, 45);
    public static readonly Color PrimaryPress = Color.FromRgb(36, 104, 74);
    public static readonly Color PrimaryFg = Color.FromRgb(240, 246, 242);
    public static readonly Color SecFill = Color.FromRgb(33, 38, 46);
    public static readonly Color SecHover = Color.FromRgb(41, 48, 58);
    public static readonly Color SecPress = Color.FromRgb(30, 35, 43);
    public static readonly Color SecBorderHover = Color.FromRgb(62, 72, 86);
    public static readonly Color PillOkFill = Color.FromRgb(24, 38, 30);
    public static readonly Color PillOkBorder = Color.FromRgb(46, 78, 58);
    public static readonly Color PillBadFill = Color.FromRgb(38, 26, 30);
    public static readonly Color PillBadBorder = Color.FromRgb(76, 46, 50);
    public static readonly Color DialogBody = Color.FromRgb(206, 212, 222);

    public static readonly IBrush BgB = new SolidColorBrush(Bg);
    public static readonly IBrush SurfaceB = new SolidColorBrush(Surface);
    public static readonly IBrush SurfaceAltB = new SolidColorBrush(SurfaceAlt);
    public static readonly IBrush BorderB = new SolidColorBrush(Border);
    public static readonly IBrush TextB = new SolidColorBrush(Text);
    public static readonly IBrush MutedB = new SolidColorBrush(Muted);
    public static readonly IBrush AccentB = new SolidColorBrush(Accent);
    public static readonly IBrush WarnB = new SolidColorBrush(Warn);
    public static readonly IBrush OrangeB = new SolidColorBrush(Orange);
    public static readonly IBrush DangerB = new SolidColorBrush(Danger);
    public static readonly IBrush LinkB = new SolidColorBrush(Link);

    public static IBrush Brush(Color c) => new SolidColorBrush(c);

    // WinForms 字号是 pt，Avalonia 是 96dpi 像素：px = pt * 96 / 72
    public const double FontBase = 9.5 * 96 / 72;      // 12.667 正文
    public const double FontEmail = 10.0 * 96 / 72;    // 13.333 邮箱
    public const double FontHead = 9.5 * 0.93 * 96 / 72; // 11.78 表头
    public const double FontTitle = 15 * 96 / 72;      // 20 头部标题
    public const double FontHint = 9 * 96 / 72;        // 12 副标题/状态栏
    public const double FontDialogTitle = 13 * 96 / 72; // 17.333 弹窗标题
    public const double FontNote = FontBase * 0.82;    // 10.39 副行小字

    public static readonly FontFamily Font = new("Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC, sans-serif");
}