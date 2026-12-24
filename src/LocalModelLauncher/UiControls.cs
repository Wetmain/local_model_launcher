using System.ComponentModel;
using System.Drawing.Drawing2D;

#pragma warning disable WFO1000, CS8765

namespace LocalModelLauncher;

/// <summary>A panel that paints a rounded, optionally bordered surface behind its children.</summary>
public class RoundedPanel : Panel
{
    private Color _fillColor = Color.White;
    private Color _borderColor = Theme.Border;
    private float _borderWidth = 1f;
    private int _cornerRadius = 16;

    public RoundedPanel()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
    }

    [DefaultValue(typeof(Color), "White")]
    public Color FillColor
    {
        get => _fillColor;
        set { _fillColor = value; Invalidate(); }
    }

    public Color BorderColor
    {
        get => _borderColor;
        set { _borderColor = value; Invalidate(); }
    }

    public float BorderWidth
    {
        get => _borderWidth;
        set { _borderWidth = value; Invalidate(); }
    }

    public int CornerRadius
    {
        get => _cornerRadius;
        set { _cornerRadius = value; Invalidate(); }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(GetParentBackground());
    }

    private Color GetParentBackground()
    {
        var color = Parent?.BackColor ?? Theme.WindowBg;
        if (color.A < 255 && Parent?.Parent is not null)
            color = Parent.Parent.BackColor;
        return color.A < 255 ? Theme.WindowBg : color;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var scale = DeviceDpi / 96f;
        var borderWidth = _borderWidth * scale;
        var inset = borderWidth > 0 ? borderWidth / 2f : 0f;
        var rect = new RectangleF(inset, inset, Math.Max(0, Width - inset * 2f), Math.Max(0, Height - inset * 2f));
        if (rect.Width > 0 && rect.Height > 0)
        {
            using var path = Theme.RoundedRect(rect, _cornerRadius * scale);
            using var brush = new SolidBrush(_fillColor);
            g.FillPath(brush, path);
            if (borderWidth > 0)
            {
                using var pen = new Pen(_borderColor, borderWidth);
                g.DrawPath(pen, path);
            }
        }
        base.OnPaint(e);
    }
}

public enum ButtonKind
{
    Primary,
    Secondary,
    Soft,
    Danger,
}

/// <summary>A rounded, owner-painted push button that still behaves like a normal Button.</summary>
public sealed class ModernButton : Button
{
    private ButtonKind _kind = ButtonKind.Secondary;
    private bool _hovered;
    private bool _pressed;
    private bool _applyingRegion;

    public ModernButton()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        // All buttons live on white surfaces. A solid background avoids ButtonBase
        // leaving black wedges in the unused corners of its native window region.
        BackColor = Color.White;
        Font = Theme.Font(9.5f, FontStyle.Bold);
        Height = 40;
        CornerRadius = 10;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    [DefaultValue(ButtonKind.Secondary)]
    public ButtonKind Kind
    {
        get => _kind;
        set { _kind = value; Invalidate(); }
    }

    public int CornerRadius { get; set; }

    public int LogicalHeight { get; set; } = 40;

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        if (!Enabled)
        {
            _hovered = false;
            _pressed = false;
        }
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRoundedRegion();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRoundedRegion();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyRoundedRegion();
        Invalidate();
    }

    /// <summary>
    /// Clips the native button window to the same rounded outline as the custom paint.
    /// Without this, the square window corners outside the rounded path can show stray
    /// pixels from the button's native background.
    /// </summary>
    private void ApplyRoundedRegion()
    {
        if (_applyingRegion) return;
        _applyingRegion = true;
        try
        {
            var old = Region;
            if (Width <= 0 || Height <= 0)
            {
                Region = null;
            }
            else
            {
                var scale = DeviceDpi / 96f;
                using var path = Theme.RoundedRect(new RectangleF(0, 0, Width, Height), CornerRadius * scale);
                Region = new Region(path);
            }
            old?.Dispose();
        }
        finally
        {
            _applyingRegion = false;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        pevent.Graphics.Clear(Color.White);
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var scale = DeviceDpi / 96f;

        Color fill, border, fore;
        switch (_kind)
        {
            case ButtonKind.Primary:
                fill = _pressed ? Theme.AccentPressed : _hovered ? Theme.AccentHover : Theme.Accent;
                border = fill;
                fore = Color.White;
                if (!Enabled)
                {
                    fill = Color.FromArgb(185, 200, 226);
                    border = fill;
                    fore = Color.White;
                }
                break;
            case ButtonKind.Soft:
                fill = _pressed ? Theme.AccentSoftPressed : _hovered ? Theme.AccentSoftHover : Theme.AccentSoft;
                border = Theme.AccentBorder;
                fore = Theme.Accent;
                if (!Enabled)
                {
                    fill = Theme.InputDisabledBg;
                    border = Theme.Border;
                    fore = Theme.TextFaint;
                }
                break;
            case ButtonKind.Danger:
                fill = _pressed ? Theme.DangerSoftPressed : _hovered ? Theme.DangerSoftHover : Theme.DangerSoft;
                border = Theme.DangerBorder;
                fore = Theme.DangerDark;
                if (!Enabled)
                {
                    fill = Theme.InputDisabledBg;
                    border = Theme.Border;
                    fore = Theme.TextFaint;
                }
                break;
            default:
                fill = _pressed ? Color.FromArgb(241, 245, 249) : _hovered ? Color.FromArgb(248, 250, 252) : Color.White;
                border = Theme.BorderStrong;
                fore = Theme.TextPrimary;
                if (!Enabled)
                {
                    fill = Theme.InputDisabledBg;
                    border = Theme.Border;
                    fore = Theme.TextFaint;
                }
                break;
        }

        var borderWidth = 1.2f * scale;
        var inset = borderWidth / 2f;
        var rect = new RectangleF(inset, inset, Math.Max(0, Width - borderWidth), Math.Max(0, Height - borderWidth));
        using (var path = Theme.RoundedRect(rect, CornerRadius * scale))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            using var pen = new Pen(border, borderWidth);
            g.DrawPath(pen, path);
        }

        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                    TextFormatFlags.EndEllipsis;
        var textRect = new Rectangle(6, 1, Math.Max(0, Width - 12), Math.Max(0, Height - 2));
        TextRenderer.DrawText(g, Text, Font, textRect, fore, flags);

        if (Focused && ShowFocusCues)
        {
            var margin = (int)Math.Round(4 * scale);
            var focusRect = new Rectangle(margin, margin, Math.Max(0, Width - margin * 2), Math.Max(0, Height - margin * 2));
            ControlPaint.DrawFocusRectangle(g, focusRect, fore, fill);
        }
    }
}

/// <summary>A rounded text input with placeholder support, used in place of a plain bordered TextBox.</summary>
public sealed class RoundedTextBox : UserControl
{
    private readonly TextBox _inner;
    private bool _focused;
    private Color _fillColor = Theme.InputBg;
    private bool _multiline;

    public RoundedTextBox()
    {
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        TabStop = false;
        Padding = new Padding(11, 8, 11, 8);
        Height = 40;

        _inner = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = _fillColor,
            ForeColor = Theme.TextPrimary,
            Font = Theme.Font(10f),
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            TabStop = true,
            ShortcutsEnabled = true,
        };
        _inner.TextChanged += (_, _) =>
        {
            Invalidate();
            OnTextChanged(EventArgs.Empty);
        };
        _inner.GotFocus += (_, _) =>
        {
            _focused = true;
            Invalidate();
        };
        _inner.LostFocus += (_, _) =>
        {
            _focused = false;
            Invalidate();
        };
        Controls.Add(_inner);
    }

    public TextBox InnerTextBox => _inner;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public override string Text
    {
        get => _inner.Text;
        set => _inner.Text = value ?? "";
    }

    public string PlaceholderText
    {
        get => _inner.PlaceholderText;
        set => _inner.PlaceholderText = value ?? "";
    }

    public bool ReadOnly
    {
        get => _inner.ReadOnly;
        set
        {
            _inner.ReadOnly = value;
            ApplyColors();
            Invalidate();
        }
    }

    public bool Multiline
    {
        get => _multiline;
        set
        {
            _multiline = value;
            _inner.Multiline = value;
            _inner.AcceptsReturn = false;
            _inner.WordWrap = value;
            _inner.ScrollBars = value ? ScrollBars.Vertical : ScrollBars.None;
        }
    }

    public Color FillColor
    {
        get => _fillColor;
        set
        {
            _fillColor = value;
            ApplyColors();
            Invalidate();
        }
    }

    public void FocusInput(bool selectAll = false)
    {
        _inner.Focus();
        if (selectAll)
            _inner.SelectAll();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        ApplyColors();
        Invalidate();
    }

    private void ApplyColors()
    {
        if (_inner is null) return;
        _inner.BackColor = Enabled ? _fillColor : Theme.InputDisabledBg;
        _inner.ForeColor = Enabled ? Theme.TextPrimary : Theme.TextFaint;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (Enabled)
            _inner.Focus();
        base.OnMouseDown(e);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var color = Parent?.BackColor ?? Theme.WindowBg;
        if (color.A < 255 && Parent?.Parent is not null)
            color = Parent.Parent.BackColor;
        e.Graphics.Clear(color.A < 255 ? Theme.WindowBg : color);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var scale = DeviceDpi / 96f;
        var fill = Enabled ? _fillColor : Theme.InputDisabledBg;
        var border = !Enabled
            ? Theme.Border
            : _focused
                ? Theme.Accent
                : _fillColor == Theme.PreviewBg ? Theme.PreviewBorder : Theme.BorderStrong;
        var borderWidth = (_focused && Enabled ? 1.6f : 1.1f) * scale;
        var inset = borderWidth / 2f;
        var rect = new RectangleF(inset, inset, Math.Max(0, Width - borderWidth), Math.Max(0, Height - borderWidth));
        using var path = Theme.RoundedRect(rect, 9f * scale);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        using var pen = new Pen(border, borderWidth);
        g.DrawPath(pen, path);
    }
}

public enum StatusTone
{
    Idle,
    Starting,
    Running,
}

/// <summary>A small colored capsule showing whether the selected model is running.</summary>
public sealed class StatusPill : Control
{
    private StatusTone _tone = StatusTone.Idle;
    private string _status = "未运行";

    public StatusPill()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        Font = Theme.Font(8.75f, FontStyle.Bold);
        TabStop = false;
        SetStatus("未运行", StatusTone.Idle);
    }

    [Browsable(false)]
    public StatusTone Tone => _tone;

    public void SetStatus(string text, StatusTone tone)
    {
        _status = text;
        _tone = tone;
        var scale = DeviceDpi / 96f;
        var measured = TextRenderer.MeasureText(text, Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        Width = Math.Max((int)Math.Round(64 * scale), measured.Width + (int)Math.Round(36 * scale));
        Height = Math.Max((int)Math.Round(26 * scale), measured.Height + (int)Math.Round(9 * scale));
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        var color = Parent?.BackColor ?? Theme.Surface;
        if (color.A < 255 && Parent?.Parent is not null)
            color = Parent.Parent.BackColor;
        pevent.Graphics.Clear(color.A < 255 ? Theme.Surface : color);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var scale = DeviceDpi / 96f;
        Color bg, fore, dot;
        switch (_tone)
        {
            case StatusTone.Running:
                bg = Theme.SuccessSoft;
                fore = Theme.SuccessDark;
                dot = Color.FromArgb(34, 197, 94);
                break;
            case StatusTone.Starting:
                bg = Color.FromArgb(219, 234, 254);
                fore = Theme.InfoText;
                dot = Color.FromArgb(59, 130, 246);
                break;
            default:
                bg = Color.FromArgb(241, 245, 249);
                fore = Theme.TextMuted;
                dot = Theme.TextFaint;
                break;
        }

        var rect = new RectangleF(0.5f, 0.5f, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
        using (var path = Theme.RoundedRect(rect, Height / 2f))
        using (var brush = new SolidBrush(bg))
        {
            g.FillPath(brush, path);
        }

        using (var dotBrush = new SolidBrush(dot))
        {
            var size = 7f * scale;
            g.FillEllipse(dotBrush, 10f * scale, (Height - size) / 2f, size, size);
        }

        var textRect = new Rectangle((int)Math.Round(22 * scale), 0, Math.Max(0, Width - (int)Math.Round(24 * scale)), Height);
        TextRenderer.DrawText(g, _status, Font, textRect, fore,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}

public enum NoticeKind
{
    Info,
    Error,
}

/// <summary>A rounded inline notice strip used for launch progress and errors.</summary>
public sealed class NoticeBar : RoundedPanel
{
    private readonly Label _label;
    private NoticeKind _kind = NoticeKind.Info;

    public NoticeBar()
    {
        CornerRadius = 10;
        BorderWidth = 1f;
        FillColor = Theme.InfoBg;
        BorderColor = Theme.InfoBorder;
        Height = 42;
        MinimumSize = new Size(0, 42);
        Margin = new Padding(0, 8, 0, 0);
        Padding = new Padding(12, 6, 12, 6);

        _label = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            AutoEllipsis = true,
            UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.InfoBg,
            ForeColor = Theme.InfoText,
            Font = Theme.Font(9f),
            Margin = new Padding(0),
        };
        Controls.Add(_label);
        Visible = false;
    }

    public NoticeKind Kind => _kind;

    public void ShowMessage(string message, NoticeKind kind)
    {
        _kind = kind;
        if (kind == NoticeKind.Error)
        {
            FillColor = Theme.DangerSoft;
            BorderColor = Theme.DangerBorder;
            _label.BackColor = Theme.DangerSoft;
            _label.ForeColor = Theme.DangerDark;
        }
        else
        {
            FillColor = Theme.InfoBg;
            BorderColor = Theme.InfoBorder;
            _label.BackColor = Theme.InfoBg;
            _label.ForeColor = Theme.InfoText;
        }
        _label.Text = message;
        Visible = true;
        Invalidate();
    }

    public void HideNotice()
    {
        Visible = false;
    }
}

/// <summary>The launcher's small gradient play mark, drawn with GDI+ so it stays crisp at any size.</summary>
public sealed class BrandMark : Control
{
    public BrandMark()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor,
            true);
        BackColor = Color.Transparent;
        TabStop = false;
        Size = new Size(48, 48);
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        var color = Parent?.BackColor ?? Theme.Surface;
        if (color.A < 255 && Parent?.Parent is not null)
            color = Parent.Parent.BackColor;
        pevent.Graphics.Clear(color.A < 255 ? Theme.Surface : color);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var w = Width;
        var h = Height;
        if (w <= 0 || h <= 0) return;
        var rect = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
        var radius = w * 0.28f;
        using (var path = Theme.RoundedRect(rect, radius))
        {
            using var gradient = new LinearGradientBrush(rect, Color.FromArgb(59, 130, 246), Color.FromArgb(8, 145, 178), 42f);
            g.FillPath(gradient, path);
            using var glowBrush = new SolidBrush(Color.FromArgb(24, 255, 255, 255));
            var oldClip = g.Clip;
            g.SetClip(path);
            g.FillEllipse(glowBrush, new RectangleF(-w * 0.30f, -h * 0.55f, w * 1.15f, h * 1.15f));
            g.Clip = oldClip;
        }

        var points = new[]
        {
            new PointF(w * 0.375f, h * 0.29f),
            new PointF(w * 0.375f, h * 0.71f),
            new PointF(w * 0.71f, h * 0.50f),
        };
        using (var shadow = new SolidBrush(Color.FromArgb(38, 0, 50, 80)))
        {
            var shadowPoints = points.Select(p => new PointF(p.X, p.Y + h * 0.025f)).ToArray();
            g.FillPolygon(shadow, shadowPoints);
        }
        using (var white = new SolidBrush(Color.White))
        {
            g.FillPolygon(white, points);
        }
    }
}
