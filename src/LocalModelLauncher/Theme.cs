using System.Drawing.Drawing2D;

namespace LocalModelLauncher;

/// <summary>Colors, fonts and drawing helpers used by the hand-built UI.</summary>
public static class Theme
{
    public static readonly Color WindowBg = Color.FromArgb(244, 246, 251);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(226, 232, 240);
    public static readonly Color BorderStrong = Color.FromArgb(203, 213, 225);
    public static readonly Color BorderSoft = Color.FromArgb(238, 242, 248);

    public static readonly Color TextPrimary = Color.FromArgb(15, 23, 42);
    public static readonly Color TextSecondary = Color.FromArgb(71, 85, 105);
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);
    public static readonly Color TextFaint = Color.FromArgb(148, 163, 184);

    public static readonly Color Accent = Color.FromArgb(37, 99, 235);
    public static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
    public static readonly Color AccentPressed = Color.FromArgb(30, 64, 175);
    public static readonly Color AccentSoft = Color.FromArgb(239, 246, 255);
    public static readonly Color AccentSoftHover = Color.FromArgb(219, 234, 254);
    public static readonly Color AccentSoftPressed = Color.FromArgb(191, 219, 254);
    public static readonly Color AccentBorder = Color.FromArgb(191, 219, 254);

    public static readonly Color Success = Color.FromArgb(22, 163, 74);
    public static readonly Color SuccessDark = Color.FromArgb(21, 128, 61);
    public static readonly Color SuccessSoft = Color.FromArgb(220, 252, 231);

    public static readonly Color Danger = Color.FromArgb(220, 38, 38);
    public static readonly Color DangerDark = Color.FromArgb(185, 28, 28);
    public static readonly Color DangerSoft = Color.FromArgb(254, 242, 242);
    public static readonly Color DangerSoftHover = Color.FromArgb(254, 226, 226);
    public static readonly Color DangerSoftPressed = Color.FromArgb(254, 202, 202);
    public static readonly Color DangerBorder = Color.FromArgb(254, 202, 202);

    public static readonly Color InputBg = Color.White;
    public static readonly Color InputReadOnlyBg = Color.FromArgb(248, 250, 252);
    public static readonly Color InputDisabledBg = Color.FromArgb(248, 250, 252);
    public static readonly Color PreviewBg = Color.FromArgb(248, 250, 252);
    public static readonly Color PreviewBorder = Color.FromArgb(226, 232, 240);

    public static readonly Color InfoBg = Color.FromArgb(239, 246, 255);
    public static readonly Color InfoBorder = Color.FromArgb(191, 219, 254);
    public static readonly Color InfoText = Color.FromArgb(29, 78, 216);

    public static Font Font(float size, FontStyle style = FontStyle.Regular)
        => new("Microsoft YaHei UI", size, style, GraphicsUnit.Point);

    public static Font Mono(float size, FontStyle style = FontStyle.Regular)
        => new("Consolas", size, style, GraphicsUnit.Point);

    public static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0 || rect.Height <= 0)
            return path;
        if (radius <= 0.01f)
        {
            path.AddRectangle(rect);
            return path;
        }

        var diameter = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        var arc = new RectangleF(rect.X, rect.Y, diameter, diameter);
        path.AddArc(arc, 180f, 90f);
        arc.X = rect.Right - diameter;
        path.AddArc(arc, 270f, 90f);
        arc.Y = rect.Bottom - diameter;
        path.AddArc(arc, 0f, 90f);
        arc.X = rect.X;
        path.AddArc(arc, 90f, 90f);
        path.CloseFigure();
        return path;
    }

    public static GraphicsPath RoundedRect(Rectangle rect, int radius)
        => RoundedRect(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height), radius);
}
